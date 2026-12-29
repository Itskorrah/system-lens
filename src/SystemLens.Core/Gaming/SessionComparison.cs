using System.Globalization;
using SystemLens.Core.Changes;
using SystemLens.Core.Formatting;

namespace SystemLens.Core.Gaming;

public enum Verdict { Unknown, NoRealDifference, Better, Worse }

/// <param name="Change">The difference as a share of the first session, or null when it cannot be given as one.</param>
/// <param name="Normal">How much two runs of the same thing may differ, in the same unit.</param>
public sealed record ComparedMeasure(string Name, string Topic, string Before, string After, string Difference, string Normal, Verdict Verdict);

public sealed record NumberPair(string Label, string First, string Second, string Explanation);

/// <summary>
/// Sets two sessions of one app side by side. No two runs of a game are the same, so a difference counts only when it is
/// larger than what runs normally differ by.
/// </summary>
public sealed record SessionComparison
{
    /// <summary>Without better evidence, differences below these are not trusted.</summary>
    public const double LeastForAverage = 0.03;
    public const double LeastForSlowest = 0.08;
    public const double FewestSeconds = 30;

    /// <summary>Why the two cannot be compared, or null.</summary>
    public string? Refusal { get; init; }
    public required string Headline { get; init; }
    public required Verdict Verdict { get; init; }
    public IReadOnlyList<ComparedMeasure> Measures { get; init; } = [];

    /// <summary>Where "normal" comes from.</summary>
    public string Basis { get; init; } = "";

    /// <summary>Every number that both sessions have, without a judgement.</summary>
    public IReadOnlyList<NumberPair> Numbers { get; init; } = [];

    /// <summary>What makes the comparison weaker than it looks.</summary>
    public IReadOnlyList<string> Cautions { get; init; } = [];

    public static SessionComparison Of(GameSession before, GameSession after, IReadOnlyList<GameSession> all)
    {
        if (Refuse(before, after) is { } refusal)
        {
            return new SessionComparison { Refusal = refusal, Headline = refusal, Verdict = Verdict.Unknown };
        }

        if (!IsSameGame(before, after))
        {
            return new SessionComparison
            {
                Headline = "These are different games, so neither session is better or worse. This only shows them side by side.",
                Verdict = Verdict.Unknown,
                Numbers = [.. SideBySide(before, after)],
            };
        }

        FrameSummary a = before.Frames!;
        FrameSummary b = after.Frames!;
        GameSession[][] repeats = Repeats(before, after, all);
        double? averageRepeat = Repeated(repeats, s => s.Frames!.AverageRate);
        double averageNormal = Normal(LeastForAverage, a.AverageError, b.AverageError, averageRepeat);
        double slowestNormal = Normal(LeastForSlowest, a.SlowestError, b.SlowestError, Repeated(repeats, s => s.Frames!.SlowestRate));
        bool oneInPairs = a.InPairs != b.InPairs;

        ComparedMeasure average = Rates("Average frame rate", "frame-rate", a.AverageRate, b.AverageRate, averageNormal, oneInPairs);
        ComparedMeasure slowest = Rates("Slowest 1% of frames", "slowest-frames", a.SlowestRate, b.SlowestRate, slowestNormal, oneInPairs);
        ComparedMeasure stutter = Stutters(before, after, repeats);
        Verdict verdict = oneInPairs ? Verdict.Unknown : Overall(average.Verdict, slowest.Verdict, stutter.Verdict);
        return new SessionComparison
        {
            Headline = oneInPairs ? "The frame rates cannot be compared fairly, because only one session looks like frame generation." : Describe(average, slowest, stutter, verdict, a, b),
            Verdict = verdict,
            Measures = [average, slowest, stutter],
            Basis = averageRepeat is not null
                ? "“Normal” comes from your runs with the same name and from how much each session varied within itself. The largest of these counts."
                : $"“Normal” is at least {Percent(LeastForAverage)} for the average and {Percent(LeastForSlowest)} for the slowest frames, or more if a session varied a lot within itself. SystemLens would know it better from repeated runs: record each setup two or three times and give the runs the same name.",
            Cautions = [.. Weaknesses(before, after, LimitReport.Of(before), LimitReport.Of(after))],
            Numbers = [.. SideBySide(before, after)],
        };
    }

    /// <summary>
    /// The newest session since a moment and the newest one of the same app that ended before it. Null when there is no such
    /// pair, or when one of the two has no frame rate to compare.
    /// </summary>
    public static (GameSession Before, GameSession After)? Around(IReadOnlyList<GameSession> sessions, DateTimeOffset moment)
    {
        foreach (GameSession after in sessions.Where(s => s.Frames is not null && s.StartedAt >= moment).OrderByDescending(s => s.StartedAt))
        {
            if (sessions.Where(s => s.Frames is not null && s.App.Equals(after.App, StringComparison.OrdinalIgnoreCase) && s.StartedAt.AddSeconds(s.Seconds) <= moment).MaxBy(s => s.StartedAt) is { } before)
            {
                return (before, after);
            }
        }

        return null;
    }

    /// <summary>
    /// Changes between two sessions that could matter for a game: drivers, Windows updates, settings, the game itself and
    /// what SystemLens changed. They happened between them, which does not make them the reason.
    /// </summary>
    public static (IReadOnlyList<Change> Shown, int Others) Between(GameSession before, GameSession after, Timeline timeline)
    {
        (GameSession first, GameSession second) = before.StartedAt <= after.StartedAt ? (before, after) : (after, before);
        Change[] between = [.. timeline.Changes.Where(c => !c.IsRoutine && c.When.To >= first.StartedAt && c.When.From <= second.StartedAt)];
        Change[] shown = [.. between.Where(c => c.Kind is ChangeKind.Driver or ChangeKind.WindowsUpdate or ChangeKind.Setting or ChangeKind.BySystemLens || c.Apps.Append(c.Title).Any(name => ChangeNames.IsProgramOf(before.App, name)))];
        return (shown, between.Length - shown.Length);
    }

    /// <summary>Sessions of one game can run under two program names, for example with another graphics interface.</summary>
    public static bool IsSameGame(GameSession one, GameSession other) =>
        one.App.Equals(other.App, StringComparison.OrdinalIgnoreCase) || (one.Game is { } game && game.Equals(other.Game, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<NumberPair> SideBySide(GameSession one, GameSession other) =>
        from metric in SessionMetrics.All
        let first = metric.Text(one)
        let second = metric.Text(other)
        where first is not null && second is not null
        select new NumberPair(metric.FullName, first, second, metric.Explanation);

    private static string? Refuse(GameSession before, GameSession after) =>
        before.Id == after.Id ? "Choose two different sessions."
        : before.Frames is null || after.Frames is null ? "At least one of these sessions has no frame rate, so they cannot be compared."
        : before.LostRecords > 0 || after.LostRecords > 0 ? "Some records went missing in at least one of these sessions, so its numbers are not reliable enough to compare."
        : before.CountedSeconds < FewestSeconds || after.CountedSeconds < FewestSeconds ? $"At least one of these sessions counts less than {FewestSeconds:0} seconds, which is too short to compare."
        : null;

    private static GameSession[][] Repeats(GameSession before, GameSession after, IReadOnlyList<GameSession> all)
    {
        GameSession[] Runs(string name) => name.Length == 0 ? [] :
            [.. all.Where(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && s.App.Equals(before.App, StringComparison.OrdinalIgnoreCase) && s is { Frames: not null, LostRecords: 0, CountedSeconds: >= FewestSeconds })];
        GameSession[][] groups = before.Name.Equals(after.Name, StringComparison.OrdinalIgnoreCase) ? [Runs(before.Name)] : [Runs(before.Name), Runs(after.Name)];
        return [.. groups.Where(g => g.Length >= 2)];
    }

    /// <summary>
    /// How far two single runs may be apart, from runs of the same setup: twice the standard deviation of a difference.
    /// For two runs that is twice what they differ by.
    /// </summary>
    private static double? Repeated(GameSession[][] groups, Func<GameSession, double?> measure)
    {
        double squares = 0;
        int free = 0;
        foreach (GameSession[] group in groups)
        {
            double[] values = [.. group.Select(measure).OfType<double>()];
            if (values.Length >= 2)
            {
                double mean = values.Average();
                squares += values.Sum(v => (v - mean) * (v - mean) / (mean * mean));
                free += values.Length - 1;
            }
        }

        return free == 0 ? null : 2 * Math.Sqrt(2 * squares / free);
    }

    private static double Normal(double least, double? errorBefore, double? errorAfter, double? repeated)
    {
        double within = 2 * Math.Sqrt(((errorBefore ?? 0) * (errorBefore ?? 0)) + ((errorAfter ?? 0) * (errorAfter ?? 0)));
        return Math.Max(least, Math.Max(within, repeated ?? 0));
    }

    private static ComparedMeasure Rates(string name, string topic, double? before, double? after, double normal, bool isUnfair)
    {
        if (before is not { } a || after is not { } b)
        {
            return new ComparedMeasure(name, topic, Rate(before), Rate(after), "Missing", "", Verdict.Unknown);
        }

        double change = (b - a) / a;
        Verdict verdict = isUnfair ? Verdict.Unknown : Math.Abs(change) <= normal ? Verdict.NoRealDifference : change > 0 ? Verdict.Better : Verdict.Worse;
        return new ComparedMeasure(name, topic, Rate(a), Rate(b), Signed(change), "± " + Percent(normal), verdict);
    }

    /// <summary>Stutters are counted events, so chance alone moves them by about the square root of their number.</summary>
    private static ComparedMeasure Stutters(GameSession before, GameSession after, GameSession[][] repeats)
    {
        double a = before.StuttersPerMinute!.Value;
        double b = after.StuttersPerMinute!.Value;
        static double Error(GameSession s) => Math.Sqrt(Math.Max(1, s.Frames!.Stutters)) * 60 / s.CountedSeconds;
        double normal = Math.Max(1, 2 * Math.Sqrt((Error(before) * Error(before)) + (Error(after) * Error(after))));
        foreach (GameSession[] group in repeats)
        {
            normal = Math.Max(normal, group.Max(s => s.StuttersPerMinute!.Value) - group.Min(s => s.StuttersPerMinute!.Value));
        }

        double change = b - a;
        string difference = (change > 0 ? "+" : "") + change.ToString("0.0", CultureInfo.CurrentCulture);
        return new ComparedMeasure("Stutters a minute", "stutter", a.ToString("0.0", CultureInfo.CurrentCulture), b.ToString("0.0", CultureInfo.CurrentCulture), difference,
            "± " + normal.ToString("0.0", CultureInfo.CurrentCulture), Math.Abs(change) <= normal ? Verdict.NoRealDifference : change < 0 ? Verdict.Better : Verdict.Worse);
    }

    internal static Verdict Overall(params Verdict[] verdicts) =>
        verdicts.Contains(Verdict.Better) && verdicts.Contains(Verdict.Worse) ? Verdict.Unknown
        : verdicts.Contains(Verdict.Better) ? Verdict.Better
        : verdicts.Contains(Verdict.Worse) ? Verdict.Worse
        : verdicts[0] == Verdict.Unknown ? Verdict.Unknown
        : Verdict.NoRealDifference;

    private static string Describe(ComparedMeasure average, ComparedMeasure slowest, ComparedMeasure stutter, Verdict verdict, FrameSummary before, FrameSummary after)
    {
        if (verdict == Verdict.NoRealDifference)
        {
            return $"No real difference. The average changed by {average.Difference}, and runs of the same thing normally differ by up to {average.Normal[2..]}.";
        }

        var better = new List<string>();
        var worse = new List<string>();
        foreach ((ComparedMeasure measure, string good, string bad) in new[]
        {
            (average, $"the average rose from {Rate(before.AverageRate)} to {Rate(after.AverageRate)} frames a second", $"the average fell from {Rate(before.AverageRate)} to {Rate(after.AverageRate)} frames a second"),
            (slowest, $"the slowest frames came faster, at {slowest.After} instead of {slowest.Before} a second", $"the slowest frames came slower, at {slowest.After} instead of {slowest.Before} a second"),
            (stutter, $"there was less stutter, {stutter.After} instead of {stutter.Before} a minute", $"there was more stutter, {stutter.After} instead of {stutter.Before} a minute"),
        })
        {
            if (measure.Verdict is Verdict.Better or Verdict.Worse)
            {
                (measure.Verdict == Verdict.Better ? better : worse).Add(measure.Verdict == Verdict.Better ? good : bad);
            }
        }

        string Join(List<string> parts) => string.Join(", and ", parts);
        return better.Count > 0 && worse.Count > 0 ? $"Mixed. In the second session {Join(better)}, but {Join(worse)}."
            : better.Count > 0 ? $"The second session ran better: {Join(better)}. That is more than the normal difference between runs."
            : $"The second session ran worse: {Join(worse)}. That is more than the normal difference between runs.";
    }

    private static IEnumerable<string> Weaknesses(GameSession before, GameSession after, LimitReport limitBefore, LimitReport limitAfter)
    {
        if (before.Frames!.InPairs || after.Frames!.InPairs)
        {
            yield return "Frames came in pairs, as with frame generation. Generated frames look smoother but do not make the game react faster. Use the same frame generation setting in both sessions.";
        }

        if (limitBefore.HeldAt is { } a && limitAfter.HeldAt is { } b)
        {
            yield return Math.Abs(a - b) < 2
                ? $"Both sessions were held at about {Rate(a)} frames a second. An improvement could not show in the average."
                : "Both sessions were held by a limit, so they show the limits and not how fast the PC is.";
        }
        else if ((limitBefore.HeldAt ?? limitAfter.HeldAt) is { } held)
        {
            yield return $"The {(limitBefore.HeldAt is null ? "second" : "first")} session was held at about {Rate(held)} frames a second, so the PC could have been faster there.";
        }

        if (before.RefreshHertz is { } hertz && after.RefreshHertz is { } other && hertz != other)
        {
            yield return $"The display ran at {hertz} Hz in the first session and at {other} Hz in the second.";
        }

        if (Math.Max(before.CountedSeconds, after.CountedSeconds) > 3 * Math.Min(before.CountedSeconds, after.CountedSeconds))
        {
            yield return "One session is much longer than the other, so they probably do not show the same scene.";
        }

        if (before.Frames!.Source != after.Frames!.Source)
        {
            yield return "The frames were counted in different ways, for example because the game used another graphics interface.";
        }

        foreach (SetupDifference difference in GameHistory.Differences([before], [after]).Where(d => d.Label.EndsWith("in your notes", StringComparison.Ordinal)))
        {
            yield return $"{difference.Label}: “{difference.Usual}” in the first session and “{difference.Now}” in the second.";
        }

        yield return "SystemLens cannot see which scene, resolution or graphics settings you used. The comparison is fair only if they were the same.";
    }

    private static string Signed(double change) => (change > 0 ? "+" : "") + Percent(change);

    private static string Percent(double share) => (share * 100).ToString(Math.Abs(share) < 0.0995 ? "0.#" : "0", CultureInfo.CurrentCulture) + "%";

    private static string Rate(double? rate) => rate is { } r ? r.ToString(r < 100 ? "0.0" : "0", CultureInfo.CurrentCulture) : "Missing";
}
