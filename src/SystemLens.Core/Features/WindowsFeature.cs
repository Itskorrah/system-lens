using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using SystemLens.Core.Actions;

namespace SystemLens.Core.Features;

/// <summary>How one part of a feature is. "After restart" means that Windows has it noted and finishes it then.</summary>
public enum PartState { Unknown, Missing, Off, On, OffAfterRestart, OnAfterRestart }

public enum FeatureStatus { Unknown, NotHere, Off, On, Partly, OffAfterRestart, OnAfterRestart }

/// <summary>Turns the optional parts of Windows on and off.</summary>
public interface IWindowsFeatures
{
    bool HasAdminRights { get; }

    /// <summary>Null when Windows does not say. Without administrator rights, a change that waits for a restart cannot be seen.</summary>
    IReadOnlyDictionary<string, PartState>? Read(IReadOnlyCollection<string> parts);

    /// <summary>Turns one part on or off and never restarts Windows. Returns whether a restart has to finish it.</summary>
    bool Switch(string part, bool on, IProgress<string> activity);
}

/// <summary>One feature as people know it. Windows splits some of them into parts.</summary>
public sealed record WindowsFeature
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string What { get; init; }
    public required string Downside { get; init; }

    /// <summary>What stops working when it is turned off.</summary>
    public required string Off { get; init; }

    /// <summary>Which editions of Windows have it, when not all do.</summary>
    public string? Editions { get; init; }

    /// <summary>It always needs a restart. The others may.</summary>
    public bool Restart { get; init; }

    /// <summary>How Windows comes.</summary>
    public bool UsuallyOn { get; init; }

    /// <summary>Windows gets the files from Windows Update.</summary>
    public bool Downloads { get; init; }

    /// <summary>The names that Windows uses, in the order in which they are turned on. Without the first one, this Windows does not have the feature.</summary>
    public required IReadOnlyList<string> Parts { get; init; }
    public required string More { get; init; }
}

public sealed record FeatureState(WindowsFeature Feature, FeatureStatus Status, IReadOnlyDictionary<string, PartState> Parts)
{
    public static FeatureState Of(WindowsFeature feature, IReadOnlyDictionary<string, PartState>? read)
    {
        var parts = feature.Parts.ToDictionary(p => p, p => read?.GetValueOrDefault(p, PartState.Missing) ?? PartState.Unknown, StringComparer.Ordinal);
        PartState[] here = [.. parts.Values.Where(p => p != PartState.Missing)];
        FeatureStatus status = parts[feature.Parts[0]] == PartState.Missing ? FeatureStatus.NotHere
            : here.Contains(PartState.Unknown) ? FeatureStatus.Unknown
            : here.All(p => p == PartState.On) ? FeatureStatus.On
            : here.All(p => p == PartState.Off) ? FeatureStatus.Off
            : here.All(IsOn) ? FeatureStatus.OnAfterRestart
            : here.All(p => !IsOn(p)) ? FeatureStatus.OffAfterRestart
            : FeatureStatus.Partly;
        return new FeatureState(feature, status, parts);
    }

    public static bool IsOn(PartState state) => state is PartState.On or PartState.OnAfterRestart;

    public string Text => Status switch
    {
        FeatureStatus.NotHere => "Not in this Windows",
        FeatureStatus.Off => "Off",
        FeatureStatus.On => "On",
        FeatureStatus.Partly => "Partly on",
        FeatureStatus.OffAfterRestart => "Off after a restart",
        FeatureStatus.OnAfterRestart => "On after a restart",
        _ => "Not known",
    };

    /// <summary>Why it cannot be turned on or off, or null.</summary>
    public string? Reason => Status switch
    {
        FeatureStatus.NotHere => "This Windows does not have it. " + (Feature.Editions ?? "Windows may have dropped it."),
        FeatureStatus.Unknown => "Windows does not say whether it is on.",
        _ => null,
    };
}

public sealed class FeatureCatalog(IReadOnlyList<WindowsFeature> features)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public IReadOnlyList<WindowsFeature> Features { get; } = features;

    public WindowsFeature? Find(string id) => Features.FirstOrDefault(f => f.Id == id);

    /// <summary>The state of every feature, asked once.</summary>
    public IReadOnlyList<FeatureState> Look(IWindowsFeatures windows)
    {
        IReadOnlyDictionary<string, PartState>? read = windows.Read([.. Features.SelectMany(f => f.Parts)]);
        return [.. Features.Select(f => FeatureState.Of(f, read))];
    }

    public static FeatureCatalog Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("features.json") ?? throw new InvalidOperationException("The list of Windows features is missing from the build.");
        return new FeatureCatalog(JsonSerializer.Deserialize<File>(stream, Options)?.Features ?? throw new InvalidOperationException("The list of Windows features is empty."));
    }

    private sealed record File(int Version, IReadOnlyList<WindowsFeature> Features);
}

/// <summary>Turns one feature on or off. It names an entry of the list that comes with SystemLens, never a part of Windows itself.</summary>
public sealed record FeatureStep(string FeatureId, string Name, bool TurnOn, string Effect) : PlanStep
{
    public override string Title => TurnOn ? "Turn on" : "Turn off";
    public override string Target => Name;
    public override string ProposedState => TurnOn ? "On" : "Off";
    public override string RestoredText => "Put back as it was. If a restart was needed for the change, it is needed for this as well.";
}

public sealed class FeatureStepHandler(IWindowsFeatures windows, FeatureCatalog catalog) : IStepHandler
{
    public const string NeedsRights = "Windows features can be changed only with administrator rights.";
    private const string Unlisted = "This version of SystemLens does not know the feature.";

    public Type StepType => typeof(FeatureStep);

    public StepState Observe(PlanStep step) => Find(step) is { } feature ? State(Look(feature)) : new StepState("unlisted", "Not known");

    public static StepState State(FeatureState state) => new(Write(state.Parts), state.Text);

    public bool IsSatisfied(PlanStep step, StepState state) =>
        Find(step) is { } feature && Read(feature, state.Token) is { } parts && parts.Values.Where(p => p != PartState.Missing).All(p => p != PartState.Unknown && FeatureState.IsOn(p) == ((FeatureStep)step).TurnOn);

    public string? Refuse(PlanStep step) => Find(step) is not { } feature ? Unlisted : Look(feature).Reason ?? (windows.HasAdminRights ? null : NeedsRights);

    public string? Prepare(PlanStep step) => step.Before.Token;

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var change = (FeatureStep)step;
        WindowsFeature feature = Find(step) ?? throw new InvalidOperationException(Unlisted);
        string[] parts = [.. Look(feature).Parts.Where(p => p.Value != PartState.Missing && FeatureState.IsOn(p.Value) != change.TurnOn).Select(p => p.Key)];
        bool restart = Switch(change.TurnOn ? [] : parts, change.TurnOn ? parts : [], feature, activity, cancellation);
        return new StepOutcome(step.Before.Token, restart ? "Restart Windows to finish. SystemLens does not restart it." : null);
    }

    /// <summary>Only what is still as this step left it goes back, part by part.</summary>
    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        bool turnedOn = ((FeatureStep)step).TurnOn;
        WindowsFeature feature = Find(step) ?? throw new InvalidOperationException(Unlisted);
        Dictionary<string, PartState> earlier = Read(feature, restoreData) ?? throw new InvalidOperationException("The record of this change is damaged, so SystemLens cannot undo it.");
        if (!windows.HasAdminRights)
        {
            throw new UnauthorizedAccessException(NeedsRights);
        }

        string[] ours = [.. Look(feature).Parts.Where(p => p.Value != PartState.Missing && FeatureState.IsOn(p.Value) == turnedOn && FeatureState.IsOn(earlier[p.Key]) != turnedOn).Select(p => p.Key)];
        _ = Switch(turnedOn ? ours : [], turnedOn ? [] : ours, feature, activity, cancellation);
    }

    /// <summary>What builds on another part goes first when turning off, and last when turning on.</summary>
    private bool Switch(string[] off, string[] on, WindowsFeature feature, IProgress<string> activity, CancellationToken cancellation)
    {
        bool restart = false;
        int done = 0;
        foreach ((string part, bool turnOn) in off.Reverse().Select(p => (p, false)).Concat(on.Select(p => (p, true))))
        {
            try
            {
                cancellation.ThrowIfCancellationRequested();
                if (FeatureState.IsOn(Look(feature).Parts[part]) != turnOn) // Windows often takes related parts along.
                {
                    restart |= windows.Switch(part, turnOn, activity);
                }

                done++;
            }
            catch (Exception ex) when (done > 0 && ex is not (OutOfMemoryException or StackOverflowException))
            {
                throw new StoppedHalfwayException($"{feature.Name} is only partly {(turnOn ? "on" : "off")}. " + (ex is OperationCanceledException ? "You stopped it." : ex.Message), ex);
            }
        }

        return restart;
    }

    private FeatureState Look(WindowsFeature feature) => FeatureState.Of(feature, windows.Read(feature.Parts));

    private WindowsFeature? Find(PlanStep step) => catalog.Find(((FeatureStep)step).FeatureId);

    private static string Write(IReadOnlyDictionary<string, PartState> parts) => string.Join('|', parts.Select(p => p.Key + "=" + p.Value));

    private static Dictionary<string, PartState>? Read(WindowsFeature feature, string token)
    {
        var parts = new Dictionary<string, PartState>(StringComparer.Ordinal);
        foreach (string[] pair in token.Split('|').Select(p => p.Split('=')))
        {
            if (pair.Length != 2 || !feature.Parts.Contains(pair[0]) || !Enum.TryParse(pair[1], out PartState state) || !Enum.IsDefined(state))
            {
                return null;
            }

            parts[pair[0]] = state;
        }

        return parts.Count == feature.Parts.Count ? parts : null;
    }
}
