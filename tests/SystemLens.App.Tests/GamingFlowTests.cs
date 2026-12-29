using SystemLens.App.Demo;
using SystemLens.App.Services;
using SystemLens.App.ViewModels;
using SystemLens.Core.Gaming;
using SystemLens.Core.Gaming.Automatic;

namespace SystemLens.App.Tests;

public class GamingFlowTests
{
    [Fact]
    public Task A_recording_becomes_a_named_session_and_can_be_erased() => WithPage(async (shell, services, page) =>
    {
        int before = page.Rows.Count;
        page.SelectedApp = page.Apps.Single(a => a.Name == "StarCourier.exe");
        await page.StartAsync();
        Assert.True(page.IsRecording);
        Assert.False(page.StartCommand.CanExecute(null));
        await Task.Delay(1300);
        await page.StopAsync();
        Assert.False(page.IsRecording);
        Assert.Equal(before + 1, page.Rows.Count);
        SessionRow row = page.Rows[0];
        Assert.Same(row, page.Current);
        Assert.True(row.Session.Frames!.AverageRate > 60);

        page.CurrentName = "  Quiet room ";
        page.SaveName();
        Assert.Equal("Quiet room", row.Name);
        Assert.Equal("Quiet room", services.History.Sessions()[0].Name);
        await page.EraseAsync();
        Assert.Equal(before + 1, services.History.Sessions().Count); // It asks first.
        page.AskErase();
        await page.EraseAsync();
        Assert.Equal(before, services.History.Sessions().Count);
        Assert.Equal(before, page.Rows.Count);

        await page.StartAsync();
        page.Discard();
        Assert.False(page.IsRecording);
        Assert.Equal(before, services.History.Sessions().Count);

        shell.Settings.EraseSessions();
        Assert.NotEmpty(services.History.Sessions());
        shell.Settings.AskEraseSessions();
        shell.Settings.EraseSessions();
        Assert.Empty(services.History.Sessions());
        await Ui.Until(() => page.Rows.Count == 0 && page.EmptyNote is not null);
        Assert.Null(page.Current);
    });

    [Fact]
    public Task Closing_keeps_what_was_recorded_also_while_it_is_being_saved() => WithPage(async (_, services, page) =>
    {
        int before = services.History.Sessions().Count;
        await page.StartAsync();
        await Task.Delay(1300);
        Task stop = page.StopAsync();
        page.FinishBeforeExit();
        Assert.Equal(before + 1, services.History.Sessions().Count);
        await stop;

        await page.StartAsync();
        await Task.Delay(1300);
        page.FinishBeforeExit();
        Assert.Equal(before + 2, services.History.Sessions().Count);
    });

    [Fact]
    public Task Without_the_right_a_session_still_shows_the_load_and_says_what_is_missing() => WithPage(async (shell, services, page) =>
    {
        ((DemoGameRecorder)services.GameRecorder).Access = new FrameAccess(false, "Not allowed.");
        shell.SelectedPage = shell.Settings;
        shell.SelectedPage = page;
        Assert.Equal("Not allowed.", page.AccessProblem);
        await page.StartAsync();
        Assert.DoesNotContain("frame", page.RecordingDetail, StringComparison.Ordinal);
        await Task.Delay(1300);
        await page.StopAsync();
        Assert.Equal("Missing", page.Rows[0].Average);
        Assert.Null(page.FrameTimes);
        Assert.Contains(Group(page, MetricGroup.Graphics).Charts, c => c.Label == "How busy");
        Assert.All(new[] { MetricGroup.Frames, MetricGroup.Stutters, MetricGroup.Screen }, g => Assert.Equal((0, "Unknown. Not allowed."), (Group(page, g).Lines.Count, Group(page, g).Unknown)));
        Assert.All(page.Readings.Take(3), r => Assert.Equal(("Missing", ""), (r.Value, r.Unit)));
        Assert.Contains(page.Detail.SelectMany(p => p.Items), i => i.Text.Contains("Not allowed.", StringComparison.Ordinal));
    });

    [Fact]
    public Task A_comparison_points_at_the_driver_between_two_sessions_but_not_as_the_reason() => WithPage(async (shell, _, page) =>
    {
        await shell.Changes.RefreshAsync();
        page.Current = page.Rows.Last(r => r.Name == "New driver");
        page.ShowComparison();
        Assert.Equal(("Old driver", "New driver"), (page.First!.Name, page.Second!.Name));
        Assert.StartsWith("The second session ran better", page.ComparisonHeadline, StringComparison.Ordinal);
        DetailPart between = page.ComparisonDetail.Single(d => d.Label == "Between them");
        Assert.Contains(between.Items, i => i.Text.Contains("Example Graphics", StringComparison.Ordinal));
        Assert.Contains(between.Items, i => i.Text.Contains("does not make it the reason", StringComparison.Ordinal));

        page.First = page.Rows.First(r => r.Name == "New driver");
        page.Second = page.Rows.Single(r => r.Name == "Fine textures");
        Assert.StartsWith("No real difference", page.ComparisonHeadline, StringComparison.Ordinal);
        Assert.DoesNotContain(page.Measures, m => m.Verdict == Verdict.Better);

        page.Second = page.Rows.Single(r => r.App == "OldQuest");
        Assert.Empty(page.Measures);
        Assert.StartsWith("These are different games", page.ComparisonHeadline, StringComparison.Ordinal);
        Assert.NotEmpty(page.Numbers);
    });

    [Fact]
    public Task The_demo_games_show_each_kind_of_limit() => WithPage((_, _, page) =>
    {
        Assert.Equal("Graphics card", page.Rows.First(r => r.Name == "New driver").LimitedBy);
        Assert.Equal("Display", page.Rows.Single(r => r.Name == "Vertical sync on").LimitedBy);
        Assert.Equal("Processor", page.Rows.Single(r => r.App == "OldQuest").LimitedBy);
        page.Current = page.Rows.Single(r => r.Name == "Vertical sync on");
        Assert.Equal("ms-settings:display-advanced", page.Action!.Destination);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Every_reading_is_in_a_group_that_stays_open_and_the_own_frame_rate_is_kept() => WithPage(async (_, services, page) =>
    {
        page.Current = page.Rows.First(r => r.Name == "New driver");
        Assert.Equal(Enum.GetValues<MetricGroup>(), page.Groups.Select(g => g.Kind));
        Assert.All(page.Groups, g => Assert.NotEqual("unknown", g.Summary));
        SessionGroup frames = Group(page, MetricGroup.Frames);
        frames.IsOpen = true;
        Assert.NotNull(frames.Bars);
        Assert.Contains(frames.Lines, l => l.Label == "Time under 120");
        int listed = Group(page, MetricGroup.Stutters).Stutters.Count;
        Assert.NotEqual(0, listed);
        page.TargetText = "85";
        page.SaveTarget();
        Assert.Equal(listed, Group(page, MetricGroup.Stutters).Stutters.Count);
        Assert.Contains(frames.Lines, l => l.Label == "Time under 85");
        foreach (string wrong in new[] { "", "0", "fast", "5000" })
        {
            page.TargetText = wrong;
            page.SaveTarget();
            Assert.Equal("85", page.TargetText);
        }

        Assert.Equal("85", services.History.GetSetting("gaming.target"));
        page.Current = page.Rows.Single(r => r.App == "OldQuest");
        Assert.True(frames.IsOpen);
        SessionGroup stutters = Group(page, MetricGroup.Stutters);
        Assert.Equal(SessionGroup.FirstStutters, stutters.Stutters.Count);
        stutters.ShowAllStutters();
        GameSession whole = services.History.Session(page.Current!.Id)!; // The list holds only summaries.
        Assert.Equal((whole.Stutters!.Count + whole.Pauses!.Count, null), (stutters.Stutters.Count, stutters.MoreStutters));
        Assert.Contains("game version", Group(page, MetricGroup.Setup).Unknown!, StringComparison.Ordinal);
        await Task.CompletedTask;
    });

    [Fact]
    public Task The_introduction_is_open_until_there_is_a_session() => WithPage(async (shell, _, page) =>
    {
        Assert.False(page.IsIntroOpen);
        page.ToggleIntro();
        Assert.True(page.IsIntroOpen);
        page.ToggleIntro();
        shell.Settings.AskEraseSessions();
        shell.Settings.EraseSessions();
        await Ui.Until(() => page.Rows.Count == 0 && page.IsIntroOpen);
    });

    [Fact]
    public Task Automatic_recording_is_switched_on_and_off_after_a_review() => WithPage(async (shell, services, page) =>
    {
        Assert.False(page.Auto.IsOn);
        page.Auto.Toggle();
        var review = (PlanDialogViewModel)shell.Dialog!;
        Assert.Contains(review.Steps, s => s.Detail?.Contains("--background", StringComparison.Ordinal) == true);
        review.Cancel();
        Assert.False(page.Auto.IsOn);

        await Change(shell, page);
        Assert.True(page.Auto.IsOn);
        Assert.True(services.Auto.Background.IsRunning);
        Assert.StartsWith("Waiting for a game", shell.Settings.Auto.Text, StringComparison.Ordinal);
        page.Auto.Act();
        Assert.True(services.Auto.IsPaused);
        Assert.Equal("Go on recording", page.Auto.ActionLabel);
        page.Auto.Act();
        Assert.False(services.Auto.IsPaused);

        await Change(shell, page);
        Assert.False(page.Auto.IsOn);
        Assert.False(services.Auto.Background.IsRunning);
        Assert.Null(page.Auto.ActionLabel);
        Assert.Equal(2, services.History.Recent(5).Count);
    });

    [Fact]
    public Task Games_are_listed_with_their_play_time_and_what_is_recorded_can_be_chosen() => WithPage(async (_, services, page) =>
    {
        page.AnswerNo(Assert.Single(page.Questions));
        Assert.Empty(page.Questions);
        page.Tab = GamingTab.Games;
        await Ui.Until(() => page.Games.Any(g => g.Name == "PuzzleBox"));
        Assert.Equal(RecordMode.Nothing, page.Games.Single(g => g.Name == "PuzzleBox").Mode);
        GameRow rivals = page.Games.Single(g => g.Name == "Arena Rivals");
        Assert.Equal((RecordMode.PlayTime, "5 h 10 min", 3), (rivals.Mode, rivals.PlayTime, rivals.Count));
        page.CurrentGame = rivals;
        Assert.Contains("could cost you your account", page.GameModeNote, StringComparison.Ordinal);
        page.ChooseMode(RecordMode.Everything);
        await Ui.Until(() => page.CurrentGame is { Name: "Arena Rivals", Mode: RecordMode.Everything });
        Assert.Contains("nobody has tried it", page.GameModeNote, StringComparison.Ordinal);
        page.ForgetChoice();
        await Ui.Until(() => page.CurrentGame is { Name: "Arena Rivals", Mode: RecordMode.PlayTime, IsDecided: false });

        page.AddGame();
        await Ui.Until(() => page.Games.Any(g => g.Name == "TinyRacer" && g.Mode == RecordMode.Everything));

        page.ShowSessionsOfGame();
        Assert.Equal((GamingTab.Sessions, 3), (page.Tab, page.Rows.Count));
        page.TimeFilter = page.TimeFilters.Single(f => f.Days == 7);
        SessionRow row = Assert.Single(page.Rows);
        Assert.Equal((row, "Time only"), (page.Current, row.Average));
        Assert.Equal(["Played", "Open"], page.Readings.Select(r => r.Label));
        Assert.Null(page.Action);
        page.GameFilter = page.GameFilters[0];
        page.TimeFilter = page.TimeFilters[0];
        Assert.Equal(services.History.Sessions().Count, page.Rows.Count);
    });

    [Fact]
    public Task An_old_session_shows_its_results_and_a_marked_one_keeps_everything() => WithPage((_, services, page) =>
    {
        page.Current = page.Rows.Single(r => !r.Session.HasSeconds && !r.Session.IsPlayTimeOnly);
        Assert.Null(page.FrameTimes);
        Assert.Contains(page.Detail.SelectMany(d => d.Items), i => i.Text.Contains("older than 30 days", StringComparison.Ordinal));
        Assert.Contains(page.Readings, r => r.Label == "Average" && r.Value != "Missing");
        page.Current = page.Rows.First(r => r.Name == "New driver");
        page.ToggleKeep();
        services.History.ReduceSessions(DateTimeOffset.UtcNow.AddYears(1));
        Assert.Equal([page.Current!.Id], services.History.Sessions().Where(s => s.HasSeconds).Select(s => s.Id));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_game_is_followed_over_time_and_around_a_change() => WithPage(async (shell, _, page) =>
    {
        await shell.Changes.RefreshAsync();
        page.Current = page.Rows.Where(r => r.Game == "Star Courier").OrderBy(r => r.SortedAt).First(r => r.Session.Context!.GameBuild == "1039871" && r.AverageValue > 90);
        Assert.StartsWith("This session ran better", page.UsualHeadline, StringComparison.Ordinal);
        Assert.Contains(page.UsualDetail.Single(d => d.Label == "Set up differently").Items, i => i.Text.StartsWith("Graphics driver: ", StringComparison.Ordinal));
        page.Current = page.Rows.First(r => r.Name == "Vertical sync on");
        Assert.Contains("held by the display", page.UsualHeadline, StringComparison.Ordinal);
        page.Current = page.Rows.Single(r => r.App == "OldQuest");
        Assert.StartsWith("Not known yet", page.UsualHeadline, StringComparison.Ordinal);

        page.Tab = GamingTab.Compare;
        TrendViewModel trend = page.Trend;
        trend.Way = CompareWay.Time;
        Assert.Equal("Star Courier", trend.Game);
        Assert.Equal(13, trend.Chart!.Points.Count);
        Assert.Contains(trend.Marks, m => m.Title.StartsWith("Graphics driver", StringComparison.Ordinal));
        Assert.Contains(trend.Marks, m => m.Title.StartsWith("Game build", StringComparison.Ordinal));
        trend.Metric = trend.Metrics.Single(m => m.Key == "temperature");
        Assert.Contains("°C", trend.ChartNote, StringComparison.Ordinal);

        trend.Change = trend.Changes.First(c => c.Change.Kind == GameChangeKind.Driver);
        Assert.StartsWith("After this change, Star Courier ran better", trend.ChangeHeadline, StringComparison.Ordinal);
        Assert.Contains("Each of these could be the reason as well.", trend.ChangeDetail.Single(d => d.Label == "Also changed").Items[^1].Text, StringComparison.Ordinal);
        trend.Game = "Old Quest";
        Assert.Null(trend.Chart);
        Assert.Empty(trend.Changes);
    });

    [Fact]
    public Task A_benchmark_leads_through_six_runs() => WithPage(async (shell, services, page) =>
    {
        page.Tab = GamingTab.Compare;
        TrendViewModel trend = page.Trend;
        trend.Way = CompareWay.Runs;
        Assert.False(trend.BeginRunsCommand.CanExecute(null));
        trend.What = "shadows on low";
        trend.BeginRuns();
        await page.StartRunAsync();
        Assert.True(page.IsRecording);
        await Task.Delay(500); // The demo runs thirty times as fast.
        await page.StopAsync();
        Assert.Contains("shorter than 30 seconds", trend.RunProblem, StringComparison.Ordinal);
        Assert.Equal((GamingTab.Compare, "Run 1 of 3 before the change"), (page.Tab, trend.RunTitle));

        GameSession[] runs = [.. trend.Of("Star Courier").Where(s => s.CountedSeconds is > 240 and < 450 && s.Name.Length == 0).OrderBy(s => s.StartedAt)];
        GameSession[] old = [.. runs.Where(r => r.Context!.DriverVersion == runs[0].Context!.DriverVersion).Take(3)];
        Assert.Equal("shadows on low: before", trend.Offer(old[0]));
        trend.Offer(old[1]);
        trend.TakeBack();
        Assert.Equal("Run 2 of 3 before the change", trend.RunTitle);
        trend.Offer(old[1]);
        trend.Offer(old[2]);
        Assert.True(trend.WaitsForChange);
        Assert.Null(trend.Offer(old[0])); // Recorded while the change is made, so it is no run.

        // A restart of the PC in between.
        var again = new TrendViewModel(services, new ChangeState(services, shell.State));
        again.Update(page.AllRows);
        Assert.Equal(BenchmarkStep.Change, again.RunStep);
        trend.ChangeMade();
        foreach (GameSession run in runs.Where(r => r.Context!.DriverVersion != old[0].Context!.DriverVersion).Take(3))
        {
            Assert.Equal("shadows on low: after", trend.Offer(run));
        }

        Assert.StartsWith("With “shadows on low”, Star Courier ran better", trend.RunHeadline, StringComparison.Ordinal);
        Assert.NotNull(trend.RunTable);
        trend.EndRuns();
        Assert.False(trend.IsRunning);
        Assert.Null(services.History.GetSetting(Benchmark.Setting));
    });

    [Fact]
    public Task Erased_sessions_are_no_runs_of_a_benchmark_any_more() => WithPage(async (shell, services, page) =>
    {
        TrendViewModel trend = page.Trend;
        GameSession[] runs = [.. trend.Of("Star Courier").Where(s => s.CountedSeconds is > 240 and < 450 && s.Name.Length == 0).OrderBy(s => s.StartedAt).Take(3)];
        void ThreeRuns()
        {
            trend.What = "shadows on low";
            trend.BeginRuns();
            Assert.All(runs, r => Assert.NotNull(trend.Offer(r)));
        }

        async Task Erase(GameSession run)
        {
            page.Current = page.Rows.Single(r => r.Id == run.Id);
            page.AskErase();
            await page.EraseAsync();
        }

        ThreeRuns();
        await Erase(runs[2]);
        Assert.Equal((BenchmarkStep.Before, "Run 3 of 3 before the change"), (trend.RunStep, trend.RunTitle));
        Assert.Null(page.Outcome);

        runs[2] = services.History.AddSession(runs[2]);
        await page.CompareSessions(runs[0].Id, runs[2].Id);
        trend.EndRuns();
        ThreeRuns();
        trend.ChangeMade();
        await Erase(runs[2]);
        Assert.False(trend.IsRunning);
        Assert.StartsWith("The benchmark ended", page.Outcome, StringComparison.Ordinal);

        runs[2] = services.History.AddSession(runs[2]);
        await page.CompareSessions(runs[0].Id, runs[2].Id);
        ThreeRuns();
        shell.Settings.AskEraseSessions();
        shell.Settings.EraseSessions();
        Assert.Equal((BenchmarkStep.Before, false), (trend.RunStep, trend.CanTakeBack));
    });

    [Fact]
    public Task A_session_from_before_1_1_is_set_against_the_usual_of_its_game() => WithPage(async (_, services, page) =>
    {
        // Version 1.0 kept only the name of the program.
        GameSession old = services.History.AddSession(services.History.Session(page.Rows.First(r => r.Name == "New driver").Id)! with { Game = null, Name = "From 1.0", StartedAt = DateTimeOffset.UtcNow });
        await page.CompareSessions(page.Rows[0].Id, old.Id);
        page.Current = page.Rows.Single(r => r.Id == old.Id);
        Assert.Equal(("Star Courier", true), (page.Current.Game, page.Current.Session.HasSeconds));
        Assert.StartsWith("This session ran", page.UsualHeadline, StringComparison.Ordinal);
    });

    [Fact]
    public Task A_run_that_is_saved_while_closing_counts_once() => WithPage(async (_, services, page) =>
    {
        page.Trend.What = "shadows on low";
        page.Trend.BeginRuns();
        async Task Record()
        {
            await page.StartRunAsync();
            Assert.True(page.IsRecording);
            await Task.Delay(1300);
        }

        Benchmark Kept() => Benchmark.Read(services.History.GetSetting(Benchmark.Setting))!;
        await Record();
        Task stop = page.StopAsync();
        page.FinishBeforeExit(); // It is being saved.
        Assert.Equal(services.History.NewestSession(), Assert.Single(Kept().Before));
        await stop;
        Assert.Single(Kept().Before);

        await Record();
        page.FinishBeforeExit(); // It is still recording.
        Assert.Equal((2, services.History.NewestSession()), (Kept().Before.Count, Kept().Before[^1]));
        Assert.Equal("shadows on low: before", services.History.Sessions()[0].Name);
    });

    [Fact]
    public Task Stutters_say_what_else_happened_and_which_names_are_kept() => WithPage((_, services, page) =>
    {
        page.Current = page.Rows.First(r => r.App == "OldQuest");
        SessionGroup group = Group(page, MetricGroup.Stutters);
        Assert.Equal(("CloudDrive was busy", true), (group.Meanwhile!.Rows[0].Name, group.Meanwhile.Rows[0].StandsOut));
        group.ShowAllStutters();
        Assert.Contains(group.Stutters, s => s.Meanwhile?.StartsWith("At the same time CloudDrive was busy", StringComparison.Ordinal) == true);
        Assert.Contains("CloudDrive.exe", group.KeptNames, StringComparison.Ordinal);
        Assert.Contains("after 30 days", group.KeptNames, StringComparison.Ordinal);
        page.ToggleKeep();
        Assert.Contains("because you keep it in full", group.KeptNames, StringComparison.Ordinal);

        page.Current = page.Rows.Single(r => !r.Session.HasSeconds && !r.Session.IsPlayTimeOnly);
        Assert.Null(group.Meanwhile);
        Assert.DoesNotContain(services.History.Sessions(), s => s.Others is not null); // Lists and summaries have no names.
        return Task.CompletedTask;
    });

    [Fact]
    public Task Notes_stay_with_a_session() => WithPage((_, services, page) =>
    {
        page.Current = page.Rows.First(r => r.Name == "New driver");
        (page.NotedResolution, page.NotedSettings, page.NotedText) = (" 1440p ", "high", "");
        page.SaveNotes();
        Assert.Equal("1440p, high", page.NotesSummary);
        Assert.Equal(new SessionNotes("1440p", "high"), services.History.Session(page.Current!.Id)!.Notes);
        page.Current = page.Rows.First(r => r.App == "OldQuest");
        Assert.Equal("", page.NotedResolution);
        return Task.CompletedTask;
    });

    private static async Task Change(ShellViewModel shell, GamingViewModel page)
    {
        page.Auto.Toggle();
        var review = (PlanDialogViewModel)shell.Dialog!;
        await review.ConfirmAsync();
        Assert.Equal(PlanPhase.Done, review.Phase);
        review.Cancel();
    }

    private static SessionGroup Group(GamingViewModel page, MetricGroup kind) => page.Groups.Single(g => g.Kind == kind);

    private static Task WithPage(Func<ShellViewModel, AppServices, GamingViewModel, Task> test) => Ui.WithDemo(async (shell, services) =>
    {
        shell.SelectedPage = shell.Gaming;
        await Ui.Until(() => shell.Gaming.Rows.Count > 0);
        await test(shell, services, shell.Gaming);
    });
}
