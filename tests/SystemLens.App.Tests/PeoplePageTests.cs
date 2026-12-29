using SystemLens.App.ViewModels;
using SystemLens.Core.Actions;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.Tests;

public class PeoplePageTests
{
    private static async Task<ActivityViewModel> Shown(ShellViewModel shell, ActivityTab tab)
    {
        ActivityViewModel page = shell.Pages.OfType<ActivityViewModel>().Single();
        shell.SelectedPage = page;
        page.Tab = tab;
        await Ui.Until(() => tab != ActivityTab.Processes || page.Rows.Any(r => r.Name == "Photo Studio"));
        return page;
    }

    [Fact]
    public Task Priority_changes_after_a_review_and_can_be_undone() => Ui.WithDemo(async (shell, services) =>
    {
        ActivityViewModel page = await Shown(shell, ActivityTab.Processes);
        page.Selected = page.Rows.Single(r => r.Name == "Photo Studio");
        page.Tune();
        TuneViewModel card = shell.Tune!;
        await card.Loading;
        Assert.True(shell.HasLayer);
        Assert.False(card.ReviewCommand.CanExecute(null));
        Assert.Equal((ProcessPriority.Normal, false, 16), (card.Priority!.Priority, card.IsEfficient, card.Threads.Count(t => t.IsOn)));

        card.IsEfficient = true;
        Assert.Equal(ProcessPriority.Idle, card.Priority!.Priority);
        card.Threads[0].IsOn = false;
        Assert.Contains("slower", card.Warning, StringComparison.Ordinal);
        await card.ReviewAsync();
        Assert.Null(shell.Tune);
        await shell.Dialog!.ConfirmAsync();
        shell.Dialog?.Cancel();
        ActionRun run = services.History.Recent(1)[0];
        Assert.Equal(["Low", "On", "15 processor threads"], run.Plan.Steps.Select(s => s.ProposedState));
        Assert.All(run.Steps, s => Assert.Equal(StepStatus.Succeeded, s.Result.Status));

        RunningProcess process = ((TuneStep)run.Plan.Steps[0]).Processes[0];
        Assert.Equal((long)ProcessPriority.Idle, services.Tuner.Get(process, TuneKind.Priority));
        await services.Executor.RestoreAsync(run, null, TestContext.Current.CancellationToken);
        Assert.Equal(((long)ProcessPriority.Normal, 0L, 0xFFFFL), (services.Tuner.Get(process, TuneKind.Priority), services.Tuner.Get(process, TuneKind.Efficiency), services.Tuner.Get(process, TuneKind.Processors)));
    });

    [Fact]
    public Task At_least_one_processor_stays() => Ui.WithDemo(async (shell, _) =>
    {
        ActivityViewModel page = await Shown(shell, ActivityTab.Processes);
        page.Selected = page.Rows.Single(r => r.Name == "Photo Studio");
        page.Tune();
        TuneViewModel card = shell.Tune!;
        await card.Loading;
        foreach (ThreadChoice thread in card.Threads)
        {
            thread.IsOn = false;
        }

        Assert.Equal("It needs at least one processor thread.", card.Warning);
        Assert.False(card.ReviewCommand.CanExecute(null));
        card.AllThreads();
        Assert.Null(card.Warning);
        card.Close();
        Assert.False(shell.HasLayer);
    });

    [Fact]
    public Task People_and_Windows_are_kept_apart() => Ui.WithDemo(async (shell, _) =>
    {
        UsersViewModel page = (await Shown(shell, ActivityTab.Users)).Users;
        await Ui.Until(() => page.Rows.Count == 3);
        Assert.Equal(["Alex", "Sam", "Windows and its services"], page.Rows.Select(r => r.Name));
        Assert.StartsWith("Using this PC", page.Rows[0].State, StringComparison.Ordinal);
        page.Selected = page.Rows[1];
        Assert.Equal("Game Launcher", Assert.Single(page.Apps).Name);
        UserRow row = page.Selected;
        await page.ReadAsync();
        Assert.Same(row, page.Selected);
    });

    [Fact]
    public Task App_history_is_a_choice_and_says_so() => Ui.WithDemo(async (shell, services) =>
    {
        AppHistoryViewModel page = (await Shown(shell, ActivityTab.Apps)).AppHistory;
        Assert.False(page.IsOffered);
        int week = page.Rows.Count;
        Assert.True(week > 0);
        TimeSpan time = page.Rows[0].Time;
        page.Period = UsePeriod.Month;
        Assert.True(page.Rows[0].Time > time);

        shell.Settings.KeepsApps = false;
        services.History.ClearAppUses();
        page.Load();
        Assert.True(page.IsOffered && page.Rows.Count == 0);
        page.Keep();
        Assert.True(services.Monitor.KeepsApps && !page.IsOffered);
        Assert.True(shell.Settings.KeepsApps);
    });
}
