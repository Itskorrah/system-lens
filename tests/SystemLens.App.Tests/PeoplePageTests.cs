using System.IO;
using System.Windows.Threading;
using SystemLens.App.Services;
using SystemLens.App.ViewModels;
using SystemLens.Core.Actions;
using SystemLens.Core.History;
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
    public Task What_only_administrators_may_change_is_said_beforehand() => Ui.WithDemo(async (shell, _) =>
    {
        ActivityViewModel page = await Shown(shell, ActivityTab.Processes);
        page.Selected = page.Rows.Single(r => r.Key == "MsMpEng.exe");
        page.Tune();
        TuneViewModel card = shell.Tune!;
        await card.Loading;
        Assert.StartsWith("Windows lets only administrators", card.Note, StringComparison.Ordinal);
        card.IsEfficient = true;
        Assert.False(card.ReviewCommand.CanExecute(null));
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

    /// <summary>One app that is always half busy, on a clock that runs forty times too fast.</summary>
    private sealed class Busy : ITelemetrySource
    {
        private readonly DateTimeOffset _start = DateTimeOffset.Now;
        private int _reads;

        public SystemSample Read(bool includeProcesses)
        {
            TimeSpan passed = TimeSpan.FromSeconds(40 * _reads++);
            return new SystemSample
            {
                At = _start + passed,
                Memory = new MemoryReading(8, 4, 4, 8, 1),
                Processes = includeProcesses ? [new ProcessReading(7, 1, "busy.exe", _start.AddHours(-1), 50, 1, 1, 0, 0, 1, 1) { ProcessorTicks = TimeSpan.FromHours(1).Ticks + (passed.Ticks / 2), IoBytes = _reads }] : [],
            };
        }

        public void Dispose()
        {
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Only_a_wanted_app_history_is_written(bool isWanted) => Ui.Run(async () =>
    {
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        using (var history = new HistoryStore(Path.Combine(folder, "history.db")))
        {
            using (var monitor = new MonitorService(new Busy(), history, Dispatcher.CurrentDispatcher, all => all.ToDictionary(p => p.Id, _ => new ProcessFacts(null, "Busy app", null, false, false))))
            {
                Assert.False(monitor.KeepsApps); // As delivered.
                monitor.KeepsApps = isWanted;
                monitor.Start();
                DateTimeOffset end = DateTimeOffset.Now.AddSeconds(isWanted ? 30 : 5);
                while (DateTimeOffset.Now < end && history.AppUses(DateOnly.MinValue).Count == 0)
                {
                    await Task.Delay(100);
                }
            }

            if (isWanted)
            {
                AppUse use = Assert.Single(history.AppUses(DateOnly.MinValue));
                Assert.Equal(("busy.exe", "Busy app"), (use.Program, use.Title));
                Assert.InRange(use.ProcessorTime, TimeSpan.FromSeconds(39), TimeSpan.FromMinutes(20)); // Not the hour before.
            }
            else
            {
                Assert.Empty(history.AppUses(DateOnly.MinValue));
            }
        }

        Directory.Delete(folder, recursive: true);
    });

    [Fact]
    public Task Erasing_also_forgets_what_was_not_written_yet() => Ui.WithDemo((_, services) =>
    {
        using var source = new Busy();
        services.Monitor.CountApps(source.Read(true));
        services.Monitor.CountApps(source.Read(true));
        services.Monitor.EraseMeasurements();
        services.Monitor.SaveApps();
        Assert.Empty(services.History.AppUses(DateOnly.MinValue));
        services.Monitor.CountApps(source.Read(true));
        services.Monitor.CountApps(source.Read(true));
        services.Monitor.SaveApps();
        Assert.Equal(TimeSpan.FromSeconds(20), Assert.Single(services.History.AppUses(DateOnly.MinValue)).ProcessorTime); // Only since then.
        return Task.CompletedTask;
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
        services.History.ClearMeasurements();
        page.Load();
        Assert.True(page.IsOffered && page.Rows.Count == 0);
        page.Keep();
        Assert.True(services.Monitor.KeepsApps && !page.IsOffered);
        Assert.True(shell.Settings.KeepsApps);
    });
}
