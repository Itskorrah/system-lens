using SystemLens.App.ViewModels;
using SystemLens.Core.Actions;

namespace SystemLens.App.Tests;

public class FlowTests
{
    [Fact]
    public Task Cleanup_is_reviewed_then_moved_then_undone() => Ui.WithDemo(async (shell, services) =>
    {
        await shell.Storage.StartScanAsync(@"C:\");
        await shell.Storage.MeasureCleanupAsync();
        Assert.DoesNotContain(shell.Storage.CleanupRows, r => r.IsSelected);
        Assert.False(shell.Storage.HasCleanupSelection);
        CleanupRow temp = shell.Storage.CleanupRows.Single(r => r.Location.Id == "user-temp");
        temp.IsSelected = true;
        long before = shell.Storage.Scan!.Root.AllocatedBytes;

        await shell.Storage.ReviewCleanupAsync();
        PlanDialogViewModel review = shell.Dialog!;
        Assert.Equal(PlanPhase.Review, review.Phase);
        Assert.Empty(services.History.Recent(10));
        string[] planned = [.. review.Steps.Select(s => s.Target)];
        Assert.DoesNotContain(planned, p => p.Contains("active-session", StringComparison.Ordinal));

        await review.ConfirmAsync();
        Assert.Equal(PlanPhase.Done, review.Phase);
        Assert.All(review.Steps, s => Assert.Equal(StepStatus.Succeeded, s.Result!.Status));
        ActionRun run = Assert.Single(services.History.Recent(10));
        Assert.Equal(planned, run.Steps.Select(s => s.Step.Target));
        review.Cancel();
        Assert.Null(shell.Dialog);
        Assert.Equal(before - temp.Opportunity.Bytes, shell.Storage.Scan!.Root.AllocatedBytes);

        HistoryViewModel history = shell.Pages.OfType<HistoryViewModel>().Single();
        shell.SelectedPage = history;
        history.Restore(Assert.Single(history.Runs));
        await shell.Dialog!.ConfirmAsync();
        Assert.Equal("Everything is back as it was.", shell.Dialog.Summary);
        shell.Dialog.Cancel();
        Assert.False(Assert.Single(history.Runs).CanRestore);
    });

    [Fact]
    public Task Cancelling_a_review_changes_and_records_nothing() => Ui.WithDemo((shell, services) =>
    {
        StartupViewModel startup = shell.Pages.OfType<StartupViewModel>().Single();
        StartupRow row = startup.Rows.First(r => r is { CanChange: true, IsEnabled: true });
        startup.Change(row);
        shell.Dialog!.Cancel();
        Assert.Null(shell.Dialog);
        Assert.Empty(services.History.Recent(10));
        Assert.True(services.Machine.ReadStartup().Single(e => e.Name == row.Entry.Name).IsEnabled);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_startup_app_can_be_turned_off_and_the_list_follows() => Ui.WithDemo(async (shell, _) =>
    {
        StartupViewModel startup = shell.Pages.OfType<StartupViewModel>().Single();
        StartupRow row = startup.Rows.First(r => r is { CanChange: true, IsEnabled: true });
        startup.Change(row);
        await shell.Dialog!.ConfirmAsync();
        await shell.Dialog.ConfirmAsync(); // A second click must not run it again.
        shell.Dialog.Cancel();
        await Ui.Until(() => !startup.Rows.Single(r => r.Name == row.Name).IsEnabled);

        startup.Change(startup.Rows.Single(r => r.Name == row.Name));
        await shell.Dialog!.ConfirmAsync();
        Assert.True(shell.Dialog.CanUndo);
        await shell.Dialog.UndoAsync();
        Assert.False(shell.Dialog.CanUndo);
        Assert.Equal("Everything is back as it was.", shell.Dialog.Summary);
    });

    [Fact]
    public Task Updating_an_app_removes_it_from_the_list() => Ui.WithDemo(async (shell, _) =>
    {
        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        Assert.Equal(UpdatesPhase.Ask, apps.Phase); // Nothing goes online before the button is pressed.
        await apps.CheckForUpdatesAsync();
        int before = apps.Updates.Count;
        apps.AllSelected = true;
        await apps.ReviewUpdatesAsync();
        Assert.Single(shell.Dialog!.LeftOut); // The one that needs an agreement.
        await shell.Dialog.ConfirmAsync();
        Assert.All(shell.Dialog.Steps, s => Assert.Equal("Done", s.Outcome));
        Assert.False(shell.Dialog.CanUndo);
        shell.Dialog.Cancel();
        Assert.Single(apps.Updates);
        Assert.Equal(4, before);
    });

    [Fact]
    public Task Stopping_a_check_returns_to_the_start() => Ui.WithDemo(async (shell, _) =>
    {
        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        Task check = apps.CheckForUpdatesAsync();
        Assert.Equal(UpdatesPhase.Checking, apps.Phase);
        apps.StopCheck();
        await check;
        Assert.Equal(UpdatesPhase.Ask, apps.Phase);
    });

    [Fact]
    public Task Duplicates_never_lose_their_last_copy() => Ui.WithDemo(async (shell, _) =>
    {
        await shell.Storage.StartScanAsync(@"C:\Users\Alex");
        await shell.Storage.FindDuplicatesAsync();
        Assert.NotEmpty(shell.Storage.Duplicates);
        DuplicateSet set = shell.Storage.Duplicates.First(s => s.Copies.Count == 3);
        foreach (DuplicateCopy copy in set.Copies)
        {
            copy.IsSelected = true;
        }

        Assert.False(shell.Storage.HasDuplicateSelection);
        await shell.Storage.ReviewDuplicatesAsync();
        Assert.Null(shell.Dialog);

        set.Copies[1].IsSelected = false;
        await shell.Storage.ReviewDuplicatesAsync();
        Assert.All(shell.Dialog!.Steps, s => Assert.Equal("Keeping " + set.Copies[1].FullPath, s.Detail));
    });

    [Fact]
    public Task Protected_folders_are_explained_instead_of_planned() => Ui.WithDemo(async (shell, _) =>
    {
        await shell.Storage.StartScanAsync(@"C:\");
        shell.Storage.Selection = [(@"C:\Windows", true, 1), (@"C:\pagefile.sys", false, 1)];
        await shell.Storage.RecycleSelectionAsync();
        Assert.False(shell.Dialog!.CanConfirm);
        Assert.Equal(2, shell.Dialog.LeftOut.Count);
    });

    [Fact]
    public Task Settings_takes_the_highlight_from_the_main_list() => Ui.WithDemo((shell, _) =>
    {
        shell.OpenSettings();
        Assert.Null(shell.SelectedMain);
        Assert.Same(shell.Settings, shell.SelectedFooter);
        shell.SelectedMain = null; // What the list reports when it clears its own selection.
        Assert.Same(shell.Settings, shell.SelectedPage);
        shell.SelectedMain = shell.Pages[1];
        Assert.Null(shell.SelectedFooter);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Every_finding_leads_to_an_explanation_and_a_real_place() => Ui.WithDemo((shell, services) =>
    {
        var findings = shell.State.Diagnose();
        Assert.NotEmpty(findings);
        Assert.All(findings, f =>
        {
            Assert.NotNull(f.TopicId is null ? null : services.Knowledge.Find(f.TopicId));
            Assert.All(f.Actions, a => Assert.True(a.Destination.StartsWith("ms-settings:", StringComparison.Ordinal) || shell.Pages.Any(p => p.Id == a.Destination), a.Destination));
        });
        return Task.CompletedTask;
    });

    [Fact]
    public Task Search_finds_pages_by_what_people_call_them() => Ui.WithDemo((shell, _) =>
    {
        void Finds(string query, string title)
        {
            shell.Search.Query = query;
            Assert.Contains(shell.Search.Results, r => r.Title == title);
        }

        Finds("task manager", "Activity");
        Finds("uninstall", "Uninstall apps");
        Finds("junk", "Clean up");
        shell.Search.Query = "zzzz";
        Assert.Empty(shell.Search.Results);
        shell.Search.Accept();
        return Task.CompletedTask;
    });
}
