using SystemLens.App.Demo;
using SystemLens.App.Services;
using SystemLens.App.ViewModels;
using SystemLens.Core.Gaming;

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
        Assert.NotNull(page.GraphicsUse);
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
        Assert.Contains("different apps", page.ComparisonHeadline, StringComparison.Ordinal);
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

    private static Task WithPage(Func<ShellViewModel, AppServices, GamingViewModel, Task> test) => Ui.WithDemo(async (shell, services) =>
    {
        shell.SelectedPage = shell.Gaming;
        await Ui.Until(() => shell.Gaming.Rows.Count > 0);
        await test(shell, services, shell.Gaming);
    });
}
