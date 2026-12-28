using SystemLens.Core.Devices;
using SystemLens.Core.History;
using SystemLens.Core.Machine;
using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Diagnostics;

public enum FindingLevel
{
    /// <summary>Acting soon avoids a real problem.</summary>
    Attention,
    /// <summary>An improvement that is there if the user wants it.</summary>
    Opportunity,
    /// <summary>Worth knowing. No action is implied.</summary>
    Notice,
}

public enum Confidence
{
    /// <summary>Windows reported the fact directly.</summary>
    Measured,
    /// <summary>A conclusion drawn from measurements. Other explanations are possible.</summary>
    Inferred,
}

/// <summary>Where the user can go next. Destination is a page id or an ms-settings address.</summary>
public sealed record FindingAction(string Label, string Destination);

public sealed record Finding
{
    public required string RuleId { get; init; }
    public required FindingLevel Level { get; init; }
    public required Confidence Confidence { get; init; }
    public required string Title { get; init; }
    /// <summary>Tells apart findings of one rule, so that hiding one leaves the others.</summary>
    public string Subject { get; init; } = "";
    /// <summary>When the newest thing behind the finding happened, for findings that rest on events.</summary>
    public DateTimeOffset? LatestEvent { get; init; }
    /// <summary>Set where that time is worked out rather than recorded, so it can differ a little from one reading to the next.</summary>
    public bool TimeIsEstimated { get; init; }
    public required string Meaning { get; init; }
    /// <summary>The observations behind the finding, as shown to the user.</summary>
    public required IReadOnlyList<string> Evidence { get; init; }
    public required string Limits { get; init; }
    public required string HowToCheck { get; init; }
    public string? TopicId { get; init; }
    public IReadOnlyList<FindingAction> Actions { get; init; } = [];
}

/// <summary>Everything rules may look at. Rules never read the system themselves, so any case can be tested.</summary>
public sealed record SystemFacts
{
    public required DateTimeOffset Now { get; init; }
    public required MachineProfile Machine { get; init; }
    /// <summary>Live samples from this session, oldest first.</summary>
    public IReadOnlyList<SystemSample> Recent { get; init; } = [];
    /// <summary>Null when the event log could not be read, which is different from "no events".</summary>
    public IReadOnlyList<StabilityEvent>? Stability { get; init; }
    public IReadOnlyList<StartupEntry> Startup { get; init; } = [];
    public IReadOnlyList<VolumeRecord> SystemVolumeHistory { get; init; } = [];
    public bool RestartPending { get; init; }
    /// <summary>Null when Windows did not give the list, which is different from "no devices".</summary>
    public IReadOnlyList<DeviceInfo>? Devices { get; init; }
}

public interface IDiagnosticRule
{
    string Id { get; }

    /// <summary>Names what Windows did not report, when the rule could not look at anything. Silence must not read as good news.</summary>
    string? Missing(SystemFacts facts) => null;

    IEnumerable<Finding> Evaluate(SystemFacts facts);
}

public sealed class DiagnosticEngine(IEnumerable<IDiagnosticRule> rules)
{
    private readonly IDiagnosticRule[] _rules = [.. rules];

    public static DiagnosticEngine CreateDefault() => new(
    [
        new Rules.LowDiskSpaceRule(),
        new Rules.DriveHealthRule(),
        new Rules.UnexpectedShutdownRule(),
        new Rules.RepeatedAppFailureRule(),
        new Rules.MemoryPressureRule(),
        new Rules.RefreshRateRule(),
        new Rules.MemorySpeedRule(),
        new Rules.StorageTrendRule(),
        new Rules.RestartPendingRule(),
        new Rules.MissingStartupTargetRule(),
        new Rules.BatteryWearRule(),
        new Rules.DeviceProblemRule(),
    ]);

    public IReadOnlyList<string> RuleIds => [.. _rules.Select(r => r.Id)];

    /// <summary>What could not be checked, and how many rules did have something to look at.</summary>
    public (int Checked, IReadOnlyList<string> Missing) Coverage(SystemFacts facts)
    {
        string[] missing = [.. _rules.Select(r => r.Missing(facts)).OfType<string>()];
        return (_rules.Length - missing.Length, [.. missing.Distinct()]);
    }

    public IReadOnlyList<Finding> Evaluate(SystemFacts facts) =>
        [.. _rules.SelectMany(r => r.Evaluate(facts)).OrderBy(f => f.Level)];
}
