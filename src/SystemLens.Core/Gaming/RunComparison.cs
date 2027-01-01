using System.Globalization;
using SystemLens.Core.Experiments;

namespace SystemLens.Core.Gaming;

/// <param name="Before">The average of the first group.</param>
/// <param name="Normal">How far the second may be from the first by chance, in the unit of the metric.</param>
public sealed record ComparedMetric(Metric Metric, double Before, double After, double Normal, int BeforeCount, int AfterCount, Verdict Verdict)
{
    public string Label => Metric.FullName;
    public string Explanation => Metric.Explanation;
    public string BeforeText => Metric.Show(Before);
    public string AfterText => Metric.Show(After);

    /// <summary>Between which values nothing special has happened.</summary>
    public string NormalText
    {
        get
        {
            string low = Metric.Show(Math.Max(0, Before - Normal));
            string high = Metric.Show(Before + Normal);
            int unit = low.IndexOf(' ', StringComparison.Ordinal);
            return (unit > 0 && high.EndsWith(low[unit..], StringComparison.Ordinal) ? low[..unit] : low) + " to " + high; // The unit is needed only once.
        }
    }

    /// <summary>Outside of what is normal. For many readings that is neither good nor bad.</summary>
    public bool IsUnusual => Math.Abs(After - Before) > Normal;

    public string VerdictText => Verdict switch
    {
        Verdict.Better => "Better",
        Verdict.Worse => "Worse",
        _ when IsUnusual => After > Before ? "Higher than normal" : "Lower than normal",
        _ => "Normal",
    };
}

/// <summary>
/// Sets one group of sessions of a game against another, or one session against a group. A difference counts only when
/// chance would rarely make one that large, judged by how much the sessions within a group differ.
/// </summary>
public sealed record RunComparison
{
    /// <summary>Two values say almost nothing about how much runs differ.</summary>
    public const int FewestRuns = GroupDifference.FewestRuns;

    /// <summary>These three decide. They are allowed to be wrong once in twenty times by chance, and all others once in a hundred, because there are so many.</summary>
    private static readonly string[] Main = ["average", "slowest1", "stutterrate"];

    /// <summary>They grow with the length of a session, so they cannot be set side by side.</summary>
    private static readonly HashSet<string> GrowWithTime = ["stutters", "longest", "stuttertime", "pauses", "pausetime"];

    /// <summary>The metrics that can be set side by side.</summary>
    public static IReadOnlyList<Metric> Comparable { get; } = [.. SessionMetrics.All.Where(m => !GrowWithTime.Contains(m.Key))];

    public required Verdict Verdict { get; init; }

    /// <summary>In words that fit after "This session" or "After the change, the game".</summary>
    public required string Result { get; init; }

    /// <summary>The three that decide.</summary>
    public required IReadOnlyList<ComparedMetric> Deciding { get; init; }
    public required IReadOnlyList<ComparedMetric> Others { get; init; }
    public IReadOnlyList<string> Cautions { get; init; } = [];

    public static bool IsUsable(GameSession session) => session is { IsPlayTimeOnly: false, LostRecords: 0, CountedSeconds: >= SessionComparison.FewestSeconds };

    public static RunComparison Of(IReadOnlyList<GameSession> before, IReadOnlyList<GameSession> after, string same = "ran as usual")
    {
        (before, after, string? unfair, int leftOut) = Fair(before, after);
        ComparedMetric[] all = [.. Comparable.Select(m => Compare(m, before, after)).OfType<ComparedMetric>()];
        unfair ??= InPairs(before) is not { } a || InPairs(after) is not { } b || a != b ? "only some of the sessions look like frame generation" : null;
        if (unfair is not null)
        {
            all = [.. all.Select(m => m with { Verdict = m.IsUnusual ? Verdict.Unknown : Verdict.NoRealDifference })];
        }

        ComparedMetric[] deciding = [.. Main.Select(key => all.FirstOrDefault(m => m.Metric.Key == key)).OfType<ComparedMetric>()];
        Verdict verdict = unfair is not null || deciding.Length == 0 ? Verdict.Unknown : SessionComparison.Overall([.. deciding.Select(d => d.Verdict)]);
        return new RunComparison
        {
            Verdict = verdict,
            Result = deciding.Length == 0 ? "cannot be judged, because the frame rate is missing"
                : unfair is not null ? "cannot be judged fairly, because " + unfair
                : Describe(deciding, verdict, same),
            Deciding = deciding,
            Others = [.. all.Except(deciding)],
            Cautions = [.. Weaknesses(before, after, leftOut)],
        };
    }

    /// <summary>Null when there are too few values on one side.</summary>
    public static ComparedMetric? Compare(Metric metric, IReadOnlyList<GameSession> before, IReadOnlyList<GameSession> after)
    {
        double[] a = [.. before.Select(metric.Value).OfType<double>()];
        double[] b = [.. after.Select(metric.Value).OfType<double>()];
        if (GroupDifference.Of(a, b, usual => Least(metric, usual), !Main.Contains(metric.Key)) is not { } found)
        {
            return null;
        }

        Verdict verdict = !found.IsReal ? Verdict.NoRealDifference
            : metric.Better == Better.Neither ? Verdict.Unknown
            : found.Change > 0 == (metric.Better == Better.Higher) ? Verdict.Better : Verdict.Worse;
        return new ComparedMetric(metric, found.Before, found.After, found.Normal, a.Length, b.Length, verdict);
    }

    /// <summary>Differences below this mean nothing, however alike the runs were.</summary>
    private static double Least(Metric metric, double usual) => metric.Unit switch
    {
        MetricUnit.PerMinute => 1,
        MetricUnit.Percent => 3,
        MetricUnit.Celsius => 3,
        MetricUnit.MegabytesPerSecond => 1 + (0.1 * usual),
        MetricUnit.KilobytesPerSecond => 20 + (0.1 * usual),
        _ => (metric.Key == "average" ? SessionComparison.LeastForAverage : SessionComparison.LeastForSlowest) * usual,
    };

    /// <summary>
    /// A session that the display or a limit held back does not show how fast the PC is, so it cannot stand beside free ones.
    /// It is left out where enough others remain.
    /// </summary>
    private static (IReadOnlyList<GameSession> Before, IReadOnlyList<GameSession> After, string? Unfair, int LeftOut) Fair(IReadOnlyList<GameSession> before, IReadOnlyList<GameSession> after)
    {
        static bool IsFree(GameSession session) => LimitReport.Of(session).HeldAt is null;
        GameSession[] a = [.. before.Where(IsFree)];
        GameSession[] b = [.. after.Where(IsFree)];
        int held = before.Count + after.Count - a.Length - b.Length;
        return held == 0 || a.Length + b.Length == 0 ? (before, after, null, 0)
            : a.Length >= FewestRuns && b.Length > 0 ? (a, b, null, held)
            : (before, after, b.Length == 0 && after.Count == 1 ? "it was held by the display or a frame rate limit, and most others were not" : "some of the sessions were held by the display or a frame rate limit and others were not", 0);
    }

    private static bool? InPairs(IReadOnlyList<GameSession> sessions) =>
        sessions.Where(s => s.Frames is not null).Select(s => s.Frames!.InPairs).Distinct().ToArray() switch { [] => false, [var one] => one, _ => null };

    private static string Describe(ComparedMetric[] deciding, Verdict verdict, string same)
    {
        if (verdict == Verdict.NoRealDifference)
        {
            return same + ". No difference is larger than runs of this game normally differ by";
        }

        string Join(Verdict wanted) => string.Join(", and ", deciding.Where(d => d.Verdict == wanted).Select(d => d.Metric.Key switch
        {
            "average" => $"the average was {Number(d.After)} frames a second instead of {Number(d.Before)}",
            "slowest1" => $"the slowest 1% came at {Number(d.After)} frames a second instead of {Number(d.Before)}",
            _ => $"there were {Number(d.After)} stutters a minute instead of {Number(d.Before)}",
        }));
        string better = Join(Verdict.Better);
        string worse = Join(Verdict.Worse);
        return better.Length > 0 && worse.Length > 0 ? $"gave a mixed picture: {better}, but {worse}"
            : better.Length > 0 ? $"ran better: {better}" : $"ran worse: {worse}";
    }

    private static IEnumerable<string> Weaknesses(IReadOnlyList<GameSession> before, IReadOnlyList<GameSession> after, int leftOut)
    {
        if (leftOut > 0)
        {
            yield return $"{Formatting.Format.Plural(leftOut, "session is", "sessions are")} left out, because the display or a frame rate limit held the game back there.";
        }
        else if (before.Concat(after).All(s => LimitReport.Of(s).HeldAt is not null))
        {
            yield return "All sessions were held by the display or a frame rate limit, so a faster PC could not show in the average.";
        }

        if (before.Count < 5)
        {
            yield return $"With only {before.Count} sessions to go by, just a large difference can be told from chance.";
        }

        yield return "SystemLens does not know what you did in the game. Another map or scene can make as much difference as another driver.";
    }

    private static string Number(double value) => value.ToString(value < 100 ? "0.0" : "0", CultureInfo.CurrentCulture);
}
