using SystemLens.Core.Diagnostics;

namespace SystemLens.Core.Changes;

public enum ChangeKind { App, WindowsUpdate, Driver, Startup, Setting, BySystemLens, Clock }

/// <summary>Where an entry comes from. Each one is listed for the user with how far back it reaches.</summary>
public enum ChangeSource { WindowsUpdate, Installer, AppRecords, DriverRecords, ClockEvents, Memory, SystemLens, AppFailures, Shutdowns, Activity }

/// <summary>Something that became different on this PC.</summary>
public sealed record Change
{
    public required ChangeKind Kind { get; init; }
    public required ChangeTime When { get; init; }
    public required string Title { get; init; }

    /// <summary>The single changes, when several at the same time are shown as one.</summary>
    public IReadOnlyList<string> Parts { get; init; } = [];

    /// <summary>Names of the apps involved, to recognise an app that crashes.</summary>
    public IReadOnlyList<string> Apps { get; init; } = [];

    public required IReadOnlyList<ChangeSource> Sources { get; init; }

    /// <summary>Happens every day on every PC, such as new virus definitions.</summary>
    public bool IsRoutine { get; init; }

    /// <summary>Where it can be looked at or undone.</summary>
    public FindingAction? Action { get; init; }
}

public enum ProblemKind { UnexpectedShutdown, SystemCrash, AppCrash, AppHang, Slow }

/// <summary>The same problem, once or several times, without a quiet week in between.</summary>
public sealed record Problem
{
    public required ProblemKind Kind { get; init; }

    /// <summary>What happened, such as "PhotoStudio.exe crashed".</summary>
    public required string Title { get; init; }
    public string? App { get; init; }

    /// <summary>The installed app in whose folder the program is, when it is known.</summary>
    public string? BelongsTo { get; init; }

    /// <summary>Oldest first.</summary>
    public required IReadOnlyList<Occurrence> Occurrences { get; init; }
    public required ChangeSource Source { get; init; }

    /// <summary>The same problem was recorded before, followed by at least a quiet week.</summary>
    public DateTimeOffset? EarlierAt { get; init; }

    /// <summary>From here on the problem would have been recorded.</summary>
    public required DateTimeOffset RecordedSince { get; init; }

    public DateTimeOffset First => Occurrences[0].At;
    public DateTimeOffset Last => Occurrences[^1].At;
}

public sealed record Occurrence(DateTimeOffset At, string? Detail);

public enum SourceState { Read, Missing, Off }

/// <summary>What the user is told about one source.</summary>
/// <param name="Shows">Which entries come from it.</param>
/// <param name="Place">Where on this PC it is kept.</param>
/// <param name="Since">The oldest moment it covers. Null when <paramref name="Reach"/> says it in words.</param>
/// <param name="Exactness">How exact its times are.</param>
/// <param name="Limits">What it cannot show.</param>
/// <param name="Note">Why it is missing, or how much there is.</param>
public sealed record SourceReport(ChangeSource Source, string Name, string Shows, string Place, SourceState State, DateTimeOffset? Since, string Reach, string Exactness, string Limits, string Note);

/// <summary>What changed on this PC beside the problems it had, in the last 30 days.</summary>
public sealed record Timeline
{
    public required DateTimeOffset From { get; init; }
    public required DateTimeOffset Now { get; init; }

    /// <summary>Newest first.</summary>
    public required IReadOnlyList<Change> Changes { get; init; }

    /// <summary>Newest first.</summary>
    public required IReadOnlyList<Problem> Problems { get; init; }
    public required IReadOnlyList<SourceReport> Sources { get; init; }

    public IEnumerable<SourceReport> Missing => Sources.Where(s => s.State != SourceState.Read);
}
