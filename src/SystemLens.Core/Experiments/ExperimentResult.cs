using SystemLens.Core.Formatting;
using SystemLens.Core.Gaming;

namespace SystemLens.Core.Experiments;

/// <summary>One measure of both sides. The single runs stay visible, because they show how much chance there is.</summary>
public sealed record MeasuredChange(Measure Measure, GroupDifference Difference, IReadOnlyList<double> Before, IReadOnlyList<double> After, Verdict Verdict)
{
    public string BeforeText => Measure.Show(Difference.Before);
    public string AfterText => Measure.Show(Difference.After);
    public string NormalText => "Up to " + Measure.Show(Difference.Normal) + " by chance";

    public string VerdictText => Verdict switch
    {
        Verdict.Better => "Better",
        Verdict.Worse => "Worse",
        Verdict.NoRealDifference => "No real difference",
        _ => "Cannot say",
    };

    public override string ToString() => $"{Measure.Name}, {BeforeText} before, {AfterText} after, {VerdictText}";
}

/// <summary>What an experiment says, and how far that can be trusted.</summary>
public sealed record ExperimentResult(Verdict Verdict, string Headline, string Meaning, IReadOnlyList<MeasuredChange> Changes, IReadOnlyList<string> Cautions)
{
    /// <summary>Just after a start Windows still works in the background.</summary>
    public static readonly TimeSpan Settling = TimeSpan.FromMinutes(10);

    /// <summary>A run is called disturbed when something used this much more of the processor just before it than before the others.</summary>
    private const double Disturbed = 15;

    /// <summary>Null until both sides are complete.</summary>
    public static ExperimentResult? Of(Experiment experiment)
    {
        if (experiment.Before.Count < Experiment.FewestRuns || experiment.After.Count < Experiment.FewestRuns)
        {
            return null;
        }

        string? unfair = Unfair(experiment);
        MeasuredChange[] changes = [.. experiment.How.Measures.Select(m => Compare(m, experiment, unfair is not null)).OfType<MeasuredChange>()];
        MeasuredChange[] deciding = [.. changes.Where(c => c.Measure.Decides)];
        MeasuredChange[] better = [.. deciding.Where(c => c.Verdict == Verdict.Better)], worse = [.. deciding.Where(c => c.Verdict == Verdict.Worse)];
        Verdict verdict = unfair is not null || deciding.Length == 0 || (better.Length > 0 && worse.Length > 0) ? Verdict.Unknown
            : better.Length > 0 ? Verdict.Better : worse.Length > 0 ? Verdict.Worse : Verdict.NoRealDifference;
        (string headline, string meaning) = verdict switch
        {
            Verdict.Better => ("It got better", $"{Sentence(better)} That is more than runs on this PC differ by chance."),
            Verdict.Worse => ("It got worse", $"{Sentence(worse)} That is more than runs on this PC differ by chance."),
            Verdict.NoRealDifference => ("No real difference", "Any difference is no larger than the runs differ by themselves. A small effect could still hide in that. More runs would show it."),
            _ when unfair is not null => ("This cannot be judged fairly", unfair),
            _ when deciding.Length == 0 => ("Nothing to compare", "The runs did not give the values that decide this."),
            _ => ("A mixed picture", $"{Sentence(better)} But {Lower(Sentence(worse))}"),
        };
        return new ExperimentResult(verdict, headline, meaning, changes, [.. Doubts(experiment)]);
    }

    private static MeasuredChange? Compare(Measure measure, Experiment experiment, bool isUnfair)
    {
        double[] before = Values(experiment.Before, measure.Key), after = Values(experiment.After, measure.Key);
        if (GroupDifference.Of(before, after, measure.Floor, !measure.Decides) is not { } found)
        {
            return null;
        }

        Verdict verdict = !found.IsReal ? Verdict.NoRealDifference
            : isUnfair || measure.Better == Better.Neither ? Verdict.Unknown
            : found.Change > 0 == (measure.Better == Better.Higher) ? Verdict.Better : Verdict.Worse;
        return new MeasuredChange(measure, found, before, after, verdict);
    }

    private static double[] Values(IReadOnlyList<Trial> trials, string key) =>
        [.. trials.Where(t => t.Values.ContainsKey(key)).Select(t => t.Values[key]).Where(double.IsFinite)];

    private static string Sentence(IReadOnlyList<MeasuredChange> changes) =>
        string.Join(" ", changes.Select(c => $"{c.Measure.Name} went from {c.BeforeText} to {c.AfterText}."));

    private static string Lower(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    /// <summary>A difference that would explain the result by itself. Null when there is none.</summary>
    private static string? Unfair(Experiment e)
    {
        bool?[] before = [.. e.Before.Select(t => t.Conditions.OnBattery).Distinct()], after = [.. e.After.Select(t => t.Conditions.OnBattery).Distinct()];
        string?[] modes = [.. e.Before.Concat(e.After).Select(t => t.Conditions.PowerMode).OfType<string>().Distinct()];
        bool modeIsTheChange = e.Change is { Kind: ChangeKind.Own } or { Id: "power-mode" };
        return before.Concat(after).OfType<bool>().Distinct().Count() > 1 ? "Some runs were made on battery and some with the charger. That alone changes how fast the PC works."
            : modes.Length > 1 && !modeIsTheChange ? "The power mode of Windows was not the same in all runs."
            : null;
    }

    private static IEnumerable<string> Doubts(Experiment e)
    {
        Trial[] all = [.. e.Before, .. e.After];
        double?[] busy = [.. all.Select(t => t.Conditions.BusyPercent)];
        if (busy.OfType<double>().Order().ToArray() is { Length: > 2 } known)
        {
            double usual = known[known.Length / 2];
            int disturbed = known.Count(b => b > usual + Disturbed);
            if (disturbed > 0)
            {
                yield return $"Before {Format.Plural(disturbed, "run", "runs")} something else kept the processor busy. Repeat the experiment when the PC is quiet.";
            }
        }

        bool IsEarly(Trial t) => t.Conditions.SinceStart < Settling;
        if (e.Before.Count(IsEarly) * e.After.Count != e.After.Count(IsEarly) * e.Before.Count)
        {
            yield return "Some runs were made shortly after Windows started, when it is still busy. That was not the same on both sides.";
        }

        if (e.Before[^1].At.Date != e.After[0].At.Date)
        {
            yield return "The two sides were measured on different days. Updates and other programs can have changed something as well.";
        }

        if (e.Before.Count < 5 || e.After.Count < 5)
        {
            yield return $"With {e.Before.Count} and {Format.Plural(e.After.Count, "run", "runs")}, only a large difference can be told from chance.";
        }

        yield return "All runs before the change came first. If the PC got warmer, or something else changed meanwhile, that is part of the result.";
    }
}
