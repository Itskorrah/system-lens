using SystemLens.Core.Experiments;
using SystemLens.Core.Gaming;
using SystemLens.Core.History;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Tests;

public class ExperimentTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly TrialConditions Calm = new(false, "Balanced", 4, TimeSpan.FromHours(3));

    private static Experiment With(double[] before, double[] after, TrialConditions? then = null, string key = "start", TrialKind kind = TrialKind.AppStart)
    {
        Experiment e = Experiment.Start(Now, kind, "Editor.exe", 3, new TriedChange(ChangeKind.Own, "New version"));
        foreach (double value in before)
        {
            e = e.Add(new Trial(Now, new Dictionary<string, double> { [key] = value }, Calm));
        }

        e = e with { ChangedAt = Now };
        foreach (double value in after)
        {
            e = e.Add(new Trial(Now, new Dictionary<string, double> { [key] = value }, then ?? Calm));
        }

        return e;
    }

    [Fact]
    public void A_clear_gain_is_called_better() => Assert.Equal(Verdict.Better, ExperimentResult.Of(With([4.0, 4.1, 3.9], [2.0, 2.1, 1.9]))!.Verdict);

    [Fact]
    public void A_gain_within_the_spread_of_the_runs_is_no_gain() => Assert.Equal(Verdict.NoRealDifference, ExperimentResult.Of(With([4.0, 5.5, 2.9], [3.2, 4.6, 2.5]))!.Verdict);

    [Fact]
    public void Identical_runs_do_not_turn_a_tiny_difference_into_a_result() => Assert.Equal(Verdict.NoRealDifference, ExperimentResult.Of(With([4, 4, 4], [3.95, 3.95, 3.95]))!.Verdict);

    [Fact]
    public void Runs_on_battery_against_runs_with_the_charger_are_not_judged()
    {
        ExperimentResult result = ExperimentResult.Of(With([4.0, 4.1, 3.9], [2.0, 2.1, 1.9], Calm with { OnBattery = true }))!;
        Assert.Equal(Verdict.Unknown, result.Verdict);
        Assert.Contains("battery", result.Meaning, StringComparison.Ordinal);
    }

    [Fact]
    public void One_side_measured_right_after_a_start_gets_a_caution() =>
        Assert.Contains(ExperimentResult.Of(With([4.0, 4.1, 3.9], [2.0, 2.1, 1.9], Calm with { SinceStart = TimeSpan.FromMinutes(2) }))!.Cautions, c => c.Contains("shortly after Windows started", StringComparison.Ordinal));

    [Fact]
    public void Gains_and_losses_together_are_a_mixed_picture()
    {
        Experiment e = With([], [], kind: TrialKind.Processor);
        Trial Run(double one, double all) => new(Now, new Dictionary<string, double> { ["one"] = one, ["all"] = all }, Calm);
        e = e with { Before = [Run(100, 900), Run(101, 905), Run(99, 895)], After = [Run(120, 700), Run(121, 705), Run(119, 695)] };
        ExperimentResult result = ExperimentResult.Of(e)!;
        Assert.Equal(Verdict.Unknown, result.Verdict);
        Assert.Equal("A mixed picture", result.Headline);
    }

    [Fact]
    public void There_is_no_result_before_both_sides_are_complete() => Assert.Null(ExperimentResult.Of(With([4, 4.1, 3.9], [2, 2.1])));

    [Fact]
    public void A_value_that_is_missing_or_not_a_number_does_not_count()
    {
        Experiment e = With([4.0, 4.1, double.NaN], [2.0, 2.1, 1.9]);
        Assert.Equal("Nothing to compare", ExperimentResult.Of(e)!.Headline);
    }

    [Fact]
    public void A_run_with_another_power_source_is_refused_before_it_starts()
    {
        Experiment e = With([4.0], []) with { ChangedAt = null };
        Assert.Null(e.Refuse(Calm));
        Assert.Contains("Plug the PC in", e.Refuse(Calm with { OnBattery = true }), StringComparison.Ordinal);
    }

    [Fact]
    public void The_steps_follow_each_other_and_the_last_run_can_be_taken_back()
    {
        Experiment e = With([1, 2], []) with { ChangedAt = null };
        Assert.Equal(ExperimentStep.Before, e.Step);
        e = e.Add(e.Before[0]);
        Assert.Equal(ExperimentStep.Change, e.Step);
        Assert.Equal(ExperimentStep.Before, e.WithoutLast().Step);
        e = e with { ChangedAt = Now };
        Assert.Equal(ExperimentStep.After, e.Step);
        Assert.Equal(3, e.WithoutLast().Before.Count); // The runs from before a change cannot be repeated.
    }

    [Fact]
    public void It_survives_the_way_through_the_history_and_a_broken_row_is_left_out()
    {
        string folder = Directory.CreateTempSubdirectory("systemlens-experiment").FullName;
        using var store = new HistoryStore(Path.Combine(folder, "h.db"));
        Experiment saved = store.SaveExperiment(With([4.0, 4.1, 3.9], [2.0]));
        saved = store.SaveExperiment(saved.Add(saved.After[0]));
        Experiment read = Assert.Single(store.Experiments());
        Assert.Equal(saved.Id, read.Id);
        Assert.Equal(2, read.After.Count);
        Assert.Equal(4.1, read.Before[1].Values["start"]);
        Assert.Null(Experiment.Read("{\"Kind\":99}"));
        Assert.Null(Experiment.Read("not json"));
    }

    [Fact]
    public void Every_plan_names_settings_that_exist_and_has_something_that_decides()
    {
        SettingsCatalog catalog = SettingsCatalog.Load();
        Assert.All(TrialPlan.All, plan =>
        {
            Assert.All(plan.Settings, id => Assert.NotNull(catalog.Find(id)));
            Assert.Contains(plan.Measures, m => m.Decides);
        });
        Assert.Equal(Enum.GetValues<TrialKind>().Order(), TrialPlan.All.Select(p => p.Kind).Order());
    }
}
