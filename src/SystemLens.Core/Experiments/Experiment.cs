using System.Text.Json;
using System.Text.Json.Serialization;

namespace SystemLens.Core.Experiments;

/// <summary>What the PC was like when a run was made. Null where Windows did not say.</summary>
/// <param name="BusyPercent">Processor use just before the run.</param>
/// <param name="SinceStart">How long Windows had been running.</param>
/// <param name="PowerMode">The name of the power mode.</param>
public sealed record TrialConditions(bool? OnBattery, string? PowerMode, double? BusyPercent, TimeSpan? SinceStart);

/// <param name="Values">By the key of the measure.</param>
public sealed record Trial(DateTimeOffset At, IReadOnlyDictionary<string, double> Values, TrialConditions Conditions);

public enum ChangeKind { Setting, StartupApp, Own }

/// <summary>The one thing that differs between the two groups of runs.</summary>
/// <param name="Id">The id of the setting or of the startup entry. Null for something the user does.</param>
/// <param name="Value">The value the setting gets.</param>
public sealed record TriedChange(ChangeKind Kind, string Name, string? Id = null, int? Value = null);

public enum ExperimentStep { Before, Change, After, Done }

public enum Decision { None, Kept, Undone }

/// <summary>
/// Some runs, one change, and the same number of runs again. It is stored after each step, because a change may need a restart.
/// </summary>
/// <param name="Target">The program, the drive, or what the user times.</param>
/// <param name="Runs">How many runs each side gets.</param>
/// <param name="Plan">The reviewed change in the history of SystemLens, so that it can be undone from here.</param>
public sealed record Experiment(
    long Id,
    DateTimeOffset Started,
    TrialKind Kind,
    string? Target,
    int Runs,
    TriedChange? Change,
    IReadOnlyList<Trial> Before,
    IReadOnlyList<Trial> After,
    DateTimeOffset? ChangedAt = null,
    Guid? Plan = null,
    Decision Decision = Decision.None,
    DateTimeOffset? Ended = null)
{
    public const int FewestRuns = GroupDifference.FewestRuns;
    public const int MostRuns = 10;

    [JsonIgnore]
    public ExperimentStep Step => Ended is not null ? ExperimentStep.Done
        : Before.Count < Runs ? ExperimentStep.Before
        : ChangedAt is null ? ExperimentStep.Change
        : After.Count < Runs ? ExperimentStep.After : ExperimentStep.Done;

    /// <summary>The number of the run that comes next, from 1.</summary>
    [JsonIgnore]
    public int Next => (Step == ExperimentStep.Before ? Before.Count : After.Count) + 1;

    /// <summary>Ended before both sides were complete. It then has no result.</summary>
    [JsonIgnore]
    public bool IsAbandoned => Ended is not null && After.Count < Runs;

    [JsonIgnore]
    public TrialPlan How => TrialPlan.Of(Kind);

    public static Experiment Start(DateTimeOffset now, TrialKind kind, string? target, int runs, TriedChange? change) =>
        new(0, now, kind, target, Math.Clamp(runs, FewestRuns, MostRuns), change, [], []);

    /// <summary>Why a run cannot start now, or null. It is asked before the run, so that nobody waits for nothing.</summary>
    public string? Refuse(TrialConditions now)
    {
        bool? battery = Before.Concat(After).Select(t => t.Conditions.OnBattery).FirstOrDefault(b => b is not null);
        return Step is not (ExperimentStep.Before or ExperimentStep.After) ? "No run is expected now."
            : battery is { } was && now.OnBattery is { } on && was != on ? was ? "The earlier runs were made on battery. Unplug the PC first." : "The earlier runs were made with the charger. Plug the PC in first."
            : Kind == TrialKind.Battery && now.OnBattery == false ? "The PC has to run on battery. Unplug it first."
            : null;
    }

    public Experiment Add(Trial trial) => Step switch
    {
        ExperimentStep.Before => this with { Before = [.. Before, trial] },
        ExperimentStep.After => this with { After = [.. After, trial] },
        _ => this,
    };

    /// <summary>Takes back the last run, such as one where something else got in the way. The change stays.</summary>
    public Experiment WithoutLast() => Ended is not null ? this
        : After.Count > 0 ? this with { After = [.. After.SkipLast(1)] }
        : ChangedAt is null && Before.Count > 0 ? this with { Before = [.. Before.SkipLast(1)] } : this;

    /// <summary>More runs on both sides tell smaller differences from chance. Only the second side can still grow after the change.</summary>
    public bool CanAddRuns => Ended is null && Step is ExperimentStep.Change && Runs < MostRuns;

    public string Write() => JsonSerializer.Serialize(this);

    public static Experiment? Read(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<Experiment>(text) is { Before: not null, After: not null } found
                && Enum.IsDefined(found.Kind) && found.Before.Concat(found.After).All(t => t is { Values: not null, Conditions: not null }) ? found : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
