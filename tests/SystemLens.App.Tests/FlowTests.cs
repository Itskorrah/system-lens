using SystemLens.App.Demo;
using SystemLens.App.Services;
using SystemLens.App.ViewModels;
using SystemLens.Core.Actions;
using SystemLens.Core.Machine;
using SystemLens.Core.Settings;
using SystemLens.Core.Storage;

namespace SystemLens.App.Tests;

public class FlowTests
{
    [Fact]
    public Task A_hidden_finding_stays_away_until_it_is_shown_again() => Ui.WithDemo((shell, services) =>
    {
        OverviewViewModel overview = shell.Pages.OfType<OverviewViewModel>().Single();
        int count = overview.Findings.Count;
        string title = overview.Findings[0].Finding.Title;

        overview.Hide(overview.Findings[0]);
        Assert.Equal(count - 1, overview.Findings.Count);
        Assert.DoesNotContain(overview.Findings, f => f.Finding.Title == title);
        Assert.Equal("Show 1 hidden finding", overview.HiddenLabel);

        overview.ToggleHidden();
        Assert.True(overview.ShowsHidden);
        overview.Unhide(Assert.Single(overview.Hidden));
        Assert.Equal(count, overview.Findings.Count);
        Assert.Empty(overview.Hidden);
        Assert.False(overview.ShowsHidden);
        Assert.Equal("", overview.HiddenLabel);
        return Task.CompletedTask;
    });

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
    public Task Items_move_to_another_drive_and_come_back() => Ui.WithDemo(async (shell, services) =>
    {
        StorageViewModel storage = shell.Storage;
        await storage.StartScanAsync(@"C:\");
        long before = storage.Scan!.Root.AllocatedBytes;
        const string edits = DemoDisk.Profile + @"\Videos\Edits";
        long size = storage.Scan.Root.Find(edits)!.AllocatedBytes;
        long free = services.Machine.ReadVolumes()[0].FreeBytes;
        storage.Selection = [(edits, true, size)];
        await storage.MoveSelectionAsync();
        PlacePromptViewModel prompt = shell.Prompt!;
        Assert.True(shell.HasLayer);
        Assert.Equal([@"D:\", @"E:\"], prompt.Drives.Select(d => d.Root));

        // Each reason stays with the text that caused it, and nothing opens.
        foreach ((string text, string reason) in new[] { ("", "full path"), ("Archive", "full path"), (@"D:\Missing", "is not there"), (edits + @"\Old", "inside itself"), (DemoDisk.Profile + @"\Videos", "already in that folder"), (@"C:\Windows", "cannot go to") })
        {
            prompt.Text = text;
            await prompt.AcceptAsync();
            Assert.Contains(reason, prompt.Problem);
            Assert.Null(shell.Dialog);
        }

        prompt.Text = "\"D:\\Archive\"";
        await prompt.AcceptAsync();
        Assert.Null(shell.Prompt);
        PlanDialogViewModel review = shell.Dialog!;
        Assert.Equal(@"To D:\Archive\Edits", Assert.Single(review.Steps).Detail);
        Assert.Equal("Stop", review.StopLabel);
        await review.ConfirmAsync();
        Assert.Equal("Done and checked.", review.Summary);
        review.Cancel();
        Assert.False(shell.HasLayer);
        Assert.Equal(before - size, storage.Scan.Root.AllocatedBytes);
        Assert.Equal(free + size, services.Machine.ReadVolumes()[0].FreeBytes);

        HistoryViewModel history = shell.Pages.OfType<HistoryViewModel>().Single();
        shell.SelectedPage = history;
        RunViewModel run = Assert.Single(history.Runs);
        Assert.Equal(@"To D:\Archive\Edits", Assert.Single(run.Steps).Detail);
        history.Restore(run);
        Assert.Equal(@"Back from D:\Archive\Edits", Assert.Single(shell.Dialog!.Steps).Detail);
        await shell.Dialog.ConfirmAsync();
        Assert.Equal("Everything is back as it was.", shell.Dialog.Summary);
        shell.Dialog.Cancel();
        Assert.Equal(free, services.Machine.ReadVolumes()[0].FreeBytes);
    });

    [Fact]
    public Task A_rename_shows_in_the_scan_at_once() => Ui.WithDemo(async (shell, _) =>
    {
        StorageViewModel storage = shell.Storage;
        await storage.StartScanAsync(@"C:\");
        const string downloads = DemoDisk.Profile + @"\Downloads";
        storage.Open(storage.Scan!.Root.Find(downloads)!);
        StorageItem zip = storage.Items.Single(i => i.Name == "holiday-photos.zip");
        storage.Selection = [(zip.FullPath, false, zip.Bytes)];
        storage.RenameSelection();
        PlacePromptViewModel prompt = shell.Prompt!;
        Assert.Equal("holiday-photos".Length, prompt.SelectedLength);
        foreach ((string text, string reason) in new[] { ("holiday-photos.zip", "already has"), ("a:b", "cannot contain"), ("PHOTOSTUDIO-setup.exe", "already there") })
        {
            prompt.Text = text;
            await prompt.AcceptAsync();
            Assert.Contains(reason, prompt.Problem);
        }

        prompt.Text = "Holiday 2025.zip";
        Assert.Empty(prompt.Problem);
        await prompt.AcceptAsync();
        await shell.Dialog!.ConfirmAsync();
        shell.Dialog.Cancel();
        Assert.Contains(storage.Items, i => i.Name == "Holiday 2025.zip" && i.Bytes == zip.Bytes);
        Assert.DoesNotContain(storage.Items, i => i.Name == zip.Name);
        Assert.Equal(downloads, storage.Current!.FullPath);
    });

    [Fact]
    public Task Closing_the_prompt_changes_nothing() => Ui.WithDemo(async (shell, services) =>
    {
        await shell.Storage.StartScanAsync(@"C:\");
        shell.Storage.Selection = [(DemoDisk.Profile + @"\Music", true, 1)];
        await shell.Storage.MoveSelectionAsync();
        shell.Prompt!.Text = @"D:\Archive";
        Task accepting = shell.Prompt.AcceptAsync();
        shell.Prompt.Cancel();
        await accepting;
        Assert.False(shell.HasLayer);
        Assert.Empty(services.History.Recent(10));

        // Developer folders are found by their place, so they are never offered for a move.
        shell.Storage.Tab = StorageTab.Developer;
        shell.Storage.DeveloperSelection = [.. shell.Storage.DeveloperRows.Take(1)];
        Assert.False(shell.Storage.CanMoveSelection || shell.Storage.CanRenameSelection);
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
        string was = shell.Dialog.Steps[0].Before;
        await shell.Dialog.UndoAsync();
        Assert.False(shell.Dialog.CanUndo);
        Assert.Equal(was, shell.Dialog.Steps[0].After); // The line now shows the way back.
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
    public Task New_apps_are_chosen_over_several_searches_reviewed_and_installed() => Ui.WithDemo(async (shell, services) =>
    {
        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        FindAppsViewModel find = apps.Find;
        await find.SearchAsync();
        Assert.Equal(FindPhase.Ask, find.Phase); // Without words nothing goes online.
        find.Words = "note";
        await find.SearchAsync();
        FoundAppRow Row(string name) => find.Rows.Single(r => r.Name == name);
        Assert.False(Row("Code Editor").CanChoose); // Already installed.
        Row("Note Taker").IsChosen = true;
        Row("Banknote Reader").IsChosen = true;
        Row("Note Sync").IsChosen = true;
        find.Words = "video";
        await find.SearchAsync();
        Row("Video Player").IsChosen = true;
        find.Words = "note";
        await find.SearchAsync();
        Assert.True(Row("Note Taker").IsChosen);

        await find.ReviewAsync();
        PlanDialogViewModel review = shell.Dialog!;
        Assert.Equal(["Video Player (ExampleMedia.VideoPlayer)", "Note Taker (ExampleSoftware.NoteTaker)"], review.Steps.Select(s => s.Target));
        Assert.Equal(2, review.LeftOut.Count); // One needs an agreement, one does not fit this PC.
        Assert.Empty(services.History.Recent(5));
        await review.ConfirmAsync();
        Assert.All(review.Steps, s => Assert.Equal("Done", s.Outcome));
        Assert.False(review.CanUndo);
        review.Cancel();

        Assert.Equal("8.2.1", Row("Note Taker").Installed);
        Assert.False(Row("Note Taker").CanChoose);
        Assert.StartsWith("2 apps chosen", find.ChosenText, StringComparison.Ordinal);
        await Ui.Until(() => apps.Rows.Any(r => r.Name == "Video Player"));
        find.ClearChosen();
        Assert.False(find.HasChosen);
        Assert.DoesNotContain(find.Rows, r => r.IsChosen);

        find.Words = "note";
        Task searching = find.SearchAsync();
        find.Words = ""; // Cleared before the answer is there, so the way back has nothing left to clear.
        await searching;
        Assert.Equal(FindPhase.Ready, find.Phase);
        find.Browse();
        Assert.Equal(FindPhase.Ask, find.Phase);
    });

    [Fact]
    public Task Every_app_to_browse_shows_its_icon_or_the_sign_of_its_category() => Ui.WithDemo((shell, services) =>
    {
        const string Prefix = "apps/", Ending = ".png";
        string[] inside = [.. typeof(AppIcons).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Select(n => n[Prefix.Length..^Ending.Length])];
        string[] without = [.. services.Apps.Apps.Select(a => a.Id).Except(inside)];
        Assert.Equal(["CodecGuide.K-LiteCodecPack.Standard", "JesseDuffield.lazygit", "Microsoft.VCRedist.2015+.x64"], without.Order(StringComparer.Ordinal));
        Assert.Empty(inside.Except(services.Apps.Apps.Select(a => a.Id))); // An app that left the list, or a name with a mistake.
        Assert.All(inside, id =>
        {
            var picture = Assert.IsAssignableFrom<System.Windows.Media.Imaging.BitmapSource>(AppIcons.Of(id));
            Assert.Equal((64, 64), (picture.PixelWidth, picture.PixelHeight));
        });

        FindAppsViewModel find = shell.Pages.OfType<AppsViewModel>().Single().Find;
        find.Words = "lazygit";
        Assert.Null(find.Cards[0].Picture);
        Assert.NotEmpty(find.Cards[0].Icon);
        find.Words = "firefox";
        Assert.NotNull(find.Cards[0].Picture);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Apps_are_browsed_ticked_installed_and_uninstalled_together() => Ui.WithDemo(async (shell, services) =>
    {
        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        FindAppsViewModel find = apps.Find;
        await apps.ReloadAsync();
        Assert.All(find.Cards, c => Assert.Equal("browsers", c.App.Category));
        find.Open(find.Sets.Single(s => s.Name == "Media"));
        int set = find.Cards.Count;
        Assert.All(find.Cards, c => Assert.True(c.IsChosen));
        find.Cards[0].IsChosen = false;
        find.Open(find.Categories[0]);
        find.Words = "firefox";
        find.Cards[0].IsChosen = true;
        Assert.StartsWith($"{set} apps chosen", find.ChosenText, StringComparison.Ordinal);

        await find.ReviewAsync();
        PlanDialogViewModel review = shell.Dialog!;
        Assert.Equal((PlanPhase.Review, set), (review.Phase, review.Steps.Count));
        await review.ConfirmAsync();
        review.Cancel();
        Assert.False(find.HasChosen);
        await Ui.Until(() => find.Cards[0].IsHere);

        // What is here can be updated or uninstalled from the same cards, and an app of each kind may be ticked.
        find.Cards[0].IsChosen = true;
        find.Words = "vlc";
        find.Cards[0].IsChosen = true;
        find.Words = "krita";
        find.Cards[0].IsChosen = true;
        Assert.True(find.HasOld && find.HasNew);
        await find.UpdateAsync();
        Assert.False(shell.Dialog!.CanConfirm);
        Assert.Equal(2, shell.Dialog.LeftOut.Count);
        shell.Dialog.Cancel();
        services.History.SetSetting(SystemLens.Core.Apps.AppChoices.AtOnceSetting, "on"); // Uninstalling waits for the confirmation all the same.
        await find.UninstallAsync();
        Assert.Equal((PlanPhase.Review, "Uninstall 2 apps"), (shell.Dialog.Phase, shell.Dialog.Title));
        await shell.Dialog.ConfirmAsync();
        shell.Dialog.Cancel();
        Assert.StartsWith("1 app chosen: Krita", find.ChosenText, StringComparison.Ordinal);
        await Ui.Until(() => apps.Rows.All(r => r.Name != "Firefox"));

        // On the page Installed, ticked apps stay ticked while the filter changes.
        apps.Rows.Single(r => r.Name == "Star Courier").IsChosen = true;
        apps.Filter = "weather";
        apps.Rows.Single(r => r.Name == "Weather").IsChosen = true;
        apps.Filter = "";
        Assert.Equal(2, apps.Rows.Count(r => r.IsChosen));
        await apps.ReviewUninstallAsync();
        Assert.Equal([typeof(SystemLens.Core.Apps.UninstallStep), typeof(RemoveAppStep)], shell.Dialog.Plan.Steps.Select(s => s.GetType()));
        await shell.Dialog.ConfirmAsync();
        Assert.True(shell.Dialog.CanUndo);
        shell.Dialog.Cancel();
        await Ui.Until(() => !apps.HasChosen);
    });

    [Fact]
    public Task One_click_installs_to_the_end_and_accepts_agreements_only_when_allowed() => Ui.WithDemo(async (shell, services) =>
    {
        FindAppsViewModel find = shell.Pages.OfType<AppsViewModel>().Single().Find;
        shell.Settings.InstallsAtOnce = true;
        async Task<PlanDialogViewModel> Click()
        {
            find.Words = "note";
            await find.SearchAsync();
            foreach (FoundAppRow row in find.Rows.Where(r => r.Name is "Note Taker" or "Banknote Reader" or "Voice Notes" && r.CanChoose))
            {
                row.IsChosen = true;
            }

            await find.ReviewAsync();
            await Ui.Until(() => shell.Dialog is { Phase: PlanPhase.Done });
            return shell.Dialog!;
        }

        PlanDialogViewModel done = await Click();
        Assert.Equal(2, done.Steps.Count(s => s.Outcome == "Done"));
        Assert.EndsWith("1 app was left out, for the reason above.", done.Summary, StringComparison.Ordinal);
        done.Cancel();

        shell.Settings.AcceptsAgreements = true;
        done = await Click();
        Assert.Contains("Accepted for you: Terms of use (https://example.com/terms)", Assert.Single(done.Steps).Detail);
        Assert.Equal("Terms of use", Assert.Single(((InstallStep)services.History.Recent(1)[0].Plan.Steps[0]).Agreements!).Label);
        done.Cancel();
    });

    [Fact]
    public Task Preinstalled_apps_are_chosen_removed_and_put_back() => Ui.WithDemo(async (shell, services) =>
    {
        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        PreinstalledViewModel view = apps.Preinstalled;
        shell.SelectedPage = apps;
        apps.Tab = AppsTab.Preinstalled;
        await Ui.Until(() => view.Check is not null);
        Assert.Equal(("Can be removed (10)", "Left out (9)", "Removed (0)"), (view.OfferedLabel, view.LeftOutLabel, view.RemovedLabel));
        Assert.DoesNotContain(view.Offered, r => r.IsChosen);
        Assert.False(view.CanReview);
        Assert.All(view.LeftOut, r => Assert.NotEmpty(r.Reason));
        Assert.Equal("Music", view.LeftOut[^1].Name); // Unknown apps come last.

        PreinstalledRow Row(string name) => view.Offered.Single(r => r.Name == name);
        Row("News").IsChosen = true;
        Row("TikTok").IsChosen = true;
        await view.ReloadAsync();
        Assert.Equal("2 apps chosen", view.ChosenText); // Reading again keeps the choice.
        await view.ReviewAsync();
        PlanDialogViewModel review = shell.Dialog!;
        Assert.Equal(["News", "TikTok"], review.Steps.Select(s => s.Target));
        Assert.All(review.Steps, s => Assert.Contains("deleted", s.Detail));
        Assert.Empty(services.History.Recent(5));
        await review.ConfirmAsync();
        Assert.Equal("All 2 changes were made and checked.", review.Summary);
        review.Cancel();
        await Ui.Until(() => view.Removed.Count == 2 && apps.Rows.Count > 0 && apps.Rows.All(r => r.Name != "News"));
        Assert.Equal("Can be removed (8)", view.OfferedLabel);

        // One of them comes back alone, although both were removed together.
        view.List = PreinstalledList.Removed;
        view.CurrentRemoved = view.Removed.Single(r => r.Name == "News");
        view.PutBack();
        Assert.Equal(("Undo: Remove News", "Installed as new"), (shell.Dialog!.Title, Assert.Single(shell.Dialog.Steps).After));
        await shell.Dialog.ConfirmAsync();
        Assert.Equal("The app is back, as new.", shell.Dialog.Summary);
        shell.Dialog.Cancel();
        await Ui.Until(() => view.Removed.Count == 1);
        Assert.False(Row("News").IsChosen);

        // Windows kept no copy of the other one. The reason is visible at once, in the list and in History.
        view.CurrentRemoved = view.Removed[0];
        view.PutBack();
        await shell.Dialog!.ConfirmAsync();
        Assert.Equal("0 of 1 put back. The reason is above.", shell.Dialog.Summary);
        Assert.True(shell.Dialog.Steps[0].IsProblem);
        Assert.Contains("Microsoft Store", shell.Dialog.Steps[0].Outcome);
        shell.Dialog.Cancel();
        await Ui.Until(() => view.Removed.Single().Problem.Length > 0);
        Assert.True(view.CanPutBack && view.CanOpenStore);
        view.OpenStore();
        Assert.Contains("demo", shell.Notice);
        var record = new RunViewModel(Assert.Single(services.History.Recent(5)));
        Assert.Equal(("Partly put back", true), (record.Status, record.Steps[1].IsProblem));
    });

    [Fact]
    public Task Windows_settings_are_chosen_in_several_groups_changed_and_put_back() => Ui.WithDemo(async (shell, services) =>
    {
        WindowsSettingsViewModel page = shell.WindowsSettings;
        shell.SelectedPage = page;
        await Ui.Until(() => page.Rows.Count > 0);
        Assert.False(page.CanReview);
        foreach (SettingGroup group in Enum.GetValues<SettingGroup>())
        {
            page.Group = group;
            Assert.Same(page.Rows[0], page.Current);
            Assert.All(page.Rows, r => Assert.True(!r.HasChange && r.Options.Count(o => o.IsChosen) == Math.Min(r.Options.Count, 1), r.Id));
            Assert.All(page.Rows, r => Assert.True(r.Options.Count > 1 || r.WhyNot is not null, r.Id));
        }

        page.Open("explorer-extensions");
        page.Current!.Options.Single(o => o.Name == "Shown").IsChosen = true;
        Assert.Equal([false, true], page.Current.Options.Select(o => o.IsChosen));
        page.Open("taskbar-alignment");
        page.Current!.Options.Single(o => o.Name == "Left").IsChosen = true;
        Assert.Equal("2 changes chosen: Taskbar alignment, File name extensions", page.ChosenText);

        // Coming back to the page reads everything again and keeps the choices.
        shell.SelectedPage = shell.Pages[0];
        await page.ReloadAsync();
        Assert.Equal(("taskbar-alignment", "To: Left"), (page.Current!.Id, page.Current.Change));

        await page.ReviewAsync();
        Assert.Equal(["Centre (not set)", "Hidden"], shell.Dialog!.Steps.Select(s => s.Before));
        await shell.Dialog.ConfirmAsync();
        Assert.True(shell.Dialog.CanUndo, shell.Dialog.Summary);
        shell.Dialog.Cancel();
        await Ui.Until(() => page.Rows[0].Now == "Left");
        Assert.False(page.CanReview);

        shell.Dialog = new PlanDialogViewModel(services, services.History.Recent(1)[0], _ => shell.Dialog = null);
        await shell.Dialog.ConfirmAsync();
        shell.Dialog.Cancel();
        await page.ReloadAsync();
        Assert.Equal("Centre (not set)", page.Rows[0].Now);
        page.Group = SettingGroup.Explorer;
        Assert.Equal("Hidden", page.Rows[0].Now);
    });

    [Fact]
    public Task Managed_unknown_and_protected_settings_offer_nothing_but_a_reason() => Ui.WithDemo(async (shell, _) =>
    {
        WindowsSettingsViewModel page = shell.WindowsSettings;
        await page.ReloadAsync();
        foreach ((string id, string change, string reason) in new[]
        {
            ("notifications-start-tips", "Managed", "policy"),
            ("notifications-usb", "Left alone", "does not know"),
            ("taskbar-widgets", "In Windows Settings", "refuses"),
            ("power-sleep", "In Windows Settings", "power plan"),
        })
        {
            page.Open(id);
            Assert.Equal((id, change), (page.Current!.Id, page.Current.Change));
            Assert.Empty(page.Current.Options);
            Assert.Contains(reason, page.Current.WhyNot);
        }

        page.OpenPage();
        Assert.Contains("demo", shell.Notice);
        page.Open("privacy-online-speech");
        Assert.Equal(["Leave it", "Off"], page.Current!.Options.Select(o => o.Name));
        Assert.Null(page.Current.WhyNot);
    });

    [Fact]
    public Task Search_leads_to_the_setting_itself() => Ui.WithDemo(async (shell, _) =>
    {
        shell.Search.Open();
        shell.Search.Query = "hidden files";
        shell.Search.Selected = shell.Search.Results.Single(r => r.Title == "Hidden files and folders");
        shell.Search.Accept();
        await Ui.Until(() => shell.WindowsSettings.Current is not null);
        Assert.Same(shell.WindowsSettings, shell.SelectedPage);
        Assert.Equal("explorer-hidden-files", shell.WindowsSettings.Current!.Id);
    });

    [Fact]
    public Task An_app_is_uninstalled_from_the_list_after_a_review() => Ui.WithDemo(async (shell, services) =>
    {
        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        await apps.ReloadAsync();
        Assert.False(apps.CanUninstall);

        async Task<PlanDialogViewModel> Review(string name)
        {
            apps.Current = apps.Rows.Single(r => r.Name == name);
            await apps.ReviewUninstallAsync();
            return shell.Dialog!;
        }

        PlanDialogViewModel review = await Review("Star Courier");
        Assert.Equal(("Uninstall Star Courier", "Stop waiting", Reversibility.None), (review.Title, review.StopLabel, review.Plan.Reversibility));
        review.Cancel();
        Assert.Contains(services.Machine.ReadApps(), a => a.Name == "Star Courier");

        review = await Review("Star Courier");
        await review.ConfirmAsync();
        Assert.Equal("Done", review.Steps[0].Outcome);
        Assert.False(review.CanUndo);
        review.Cancel();
        await Ui.Until(() => apps.Rows.All(r => r.Name != "Star Courier"));
        Assert.Null(apps.Current);

        // An app that Windows can bring back takes the way that has an undo, and an unknown Store app the other one.
        Assert.IsType<RemoveAppStep>((await Review("Weather")).Plan.Steps[0]);
        shell.Dialog!.Cancel();
        Assert.IsType<SystemLens.Core.Apps.UninstallStep>((await Review("Music")).Plan.Steps[0]);
        shell.Dialog!.Cancel();
        Assert.False((await Review("Microsoft Store")).CanConfirm);
        Assert.NotEmpty(shell.Dialog!.LeftOut);
    });

    [Fact]
    public Task An_app_that_is_gone_before_the_review_is_left_out() => Ui.WithDemo(async (shell, services) =>
    {
        PreinstalledViewModel view = shell.Pages.OfType<AppsViewModel>().Single().Preinstalled;
        await view.ReloadAsync();
        PreinstalledRow weather = view.Offered.Single(r => r.Name == "Weather");
        weather.IsChosen = true;
        services.StorePackages.Remove(weather.App.Package.FullName, new Progress<string>()); // As if done in Windows Settings.
        await view.ReviewAsync();
        Assert.False(shell.Dialog!.CanConfirm);
        Assert.Contains("not installed", Assert.Single(shell.Dialog.LeftOut));
        shell.Dialog.Cancel();
        await view.ReloadAsync();
        Assert.Empty(view.Removed); // SystemLens did not remove it.
    });

    [Fact]
    public Task A_list_of_apps_is_chosen_and_saved() => Ui.WithDemo(async (shell, services) =>
    {
        AppListsViewModel lists = shell.Pages.OfType<AppsViewModel>().Single().Lists;
        await lists.ChooseAppsAsync();
        Assert.Equal(ListPhase.Ready, lists.Phase);
        Assert.StartsWith("WinGet knows 8 of the 28 apps", lists.Summary, StringComparison.Ordinal);
        Assert.True(lists.AllChosen);
        ListRow[] unknown = [.. lists.Rows.Where(r => !r.CanChoose)];
        Assert.Equal(["Star Courier", "Calculator", "Clipchamp"], unknown.Take(3).Select(r => r.Name));
        Assert.Equal(unknown, lists.Rows.TakeLast(20));
        Assert.All(unknown, r => Assert.Contains("cannot go in the list", r.Detail));

        lists.AllChosen = false;
        Assert.DoesNotContain(lists.Rows, r => r.IsChosen);
        await lists.FinishAsync(); // Nothing is chosen, so nothing is saved.
        Assert.Null(shell.Notice);
        lists.AllChosen = true;
        Assert.DoesNotContain(unknown, r => r.IsChosen);
        lists.Rows.Single(r => r.Name == "Chat").IsChosen = false;
        Assert.Null(lists.AllChosen);
        await lists.FinishAsync();
        Assert.StartsWith("Saved 7 apps to Apps ", shell.Notice, StringComparison.Ordinal);

        string file = Assert.Single(System.IO.Directory.GetFiles(services.DataFolder, "Apps *.json"));
        SystemLens.Core.Apps.AppList list = SystemLens.Core.Apps.AppListFile.Load(file);
        Assert.Equal(7, list.PackageIds.Count);
        Assert.DoesNotContain("ExampleSocial.Chat", list.PackageIds);
        Assert.Empty(services.History.Recent(5));
    });

    [Fact]
    public Task A_list_from_another_pc_is_compared_reviewed_and_installed() => Ui.WithDemo(async (shell, services) =>
    {
        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        AppListsViewModel lists = apps.Lists;
        await lists.OpenAsync();
        Assert.Contains("4 can be installed, 2 already here, 4 cannot be installed", lists.Summary);
        Assert.Equal(["Note Taker", "Notebook", "Video Player", "Voice Notes"], lists.Rows.Where(r => r.IsChosen).Select(r => r.Name));
        Assert.All(lists.Rows.Where(r => !r.CanChoose), r => Assert.NotEmpty(r.Detail));
        lists.Rows.Single(r => r.Name == "Notebook").IsChosen = false;

        await lists.FinishAsync();
        PlanDialogViewModel review = shell.Dialog!;
        Assert.Equal(3, review.Steps.Count);
        Assert.Empty(review.LeftOut);
        Assert.Empty(services.History.Recent(5));
        await review.ConfirmAsync();
        review.Cancel();

        Assert.Contains("1 can be installed, 5 already here", lists.Summary);
        ListRow added = lists.Rows.Single(r => r.Name == "Voice Notes");
        Assert.Equal(("Already here", false, false), (added.Status, added.CanChoose, added.IsChosen));
        Assert.False(lists.CanFinish);
        await Ui.Until(() => apps.Rows.Any(r => r.Name == "Voice Notes"));
    });

    [Fact]
    public Task A_file_that_is_no_list_says_so_and_stopping_returns_to_the_start() => Ui.WithDemo(async (shell, services) =>
    {
        string file = System.IO.Path.Combine(services.DataFolder, "holiday.json");
        System.IO.File.WriteAllText(file, "{ \"photos\": 3 }");
        var lists = new AppListsViewModel(shell, services.With(new FixedPlace(file)), () => { });
        await lists.OpenAsync();
        Assert.Equal(ListPhase.Ask, lists.Phase);
        Assert.Contains("not an app list", lists.Problem);

        lists = new AppListsViewModel(shell, services.With(new FixedPlace(System.IO.Path.Combine(file, "missing", "Apps.json"))), () => { });
        await lists.ChooseAppsAsync();
        await lists.FinishAsync();
        Assert.StartsWith("The list was not saved.", lists.Problem, StringComparison.Ordinal);
        Assert.Equal(ListPhase.Ready, lists.Phase); // The choices are still there for another try.

        lists = shell.Pages.OfType<AppsViewModel>().Single().Lists;
        Task open = lists.OpenAsync();
        Assert.Equal(ListPhase.Reading, lists.Phase);
        lists.Stop();
        await open;
        Assert.Equal(ListPhase.Ask, lists.Phase);
        Assert.Empty(lists.Rows);

        lists = new AppListsViewModel(shell, services.With(new FixedPlace(null)), () => { });
        await lists.OpenAsync();
        Assert.Equal((ListPhase.Ask, ""), (lists.Phase, lists.Problem));
    });

    private sealed class FixedPlace(string? path) : IListPlaces
    {
        public string? ChooseProgram() => null;

        public string? ChooseNew(string suggestedName) => path;
        public string? ChooseExisting() => path;
    }

    [Fact]
    public Task Only_the_app_that_is_still_selected_shows_its_details() => Ui.WithDemo(async (shell, _) =>
    {
        FindAppsViewModel find = shell.Pages.OfType<AppsViewModel>().Single().Find;
        find.Words = "note";
        await find.SearchAsync();
        find.Current = find.Rows[0];
        Assert.Null(find.Offer);
        find.Current = find.Rows[1];
        await Ui.Until(() => find.Offer is not null);
        Assert.Equal(find.Rows[1].PackageId, find.Offer!.PackageId);
        find.Current = null;
        Assert.Null(find.Offer);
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
    public Task What_has_no_recycle_bin_is_deleted_only_after_a_review_of_its_own() => Ui.WithDemo(async (shell, services) =>
    {
        StorageViewModel storage = shell.Storage;
        await storage.StartScanAsync(@"E:\");
        long before = storage.Scan!.Root.AllocatedBytes, free = services.Machine.ReadVolumes()[2].FreeBytes;
        storage.Selection = [(@"E:\Old backup", true, 1), (@"E:\presentation.pptx", false, 1)];
        await storage.RecycleSelectionAsync();
        PlanDialogViewModel first = shell.Dialog!;
        Assert.Equal((false, true, false), (first.CanConfirm, first.OffersDeletion, first.IsDeletion));
        Assert.Equal("Windows has no Recycle Bin for this", first.Title);
        Assert.Equal(2, first.LeftOut.Count);

        // Leading to the other review changes nothing.
        first.ReviewDeletion();
        await Ui.Until(() => shell.Dialog is not null && shell.Dialog != first);
        PlanDialogViewModel second = shell.Dialog!;
        Assert.Empty(services.History.Recent(10));
        Assert.Equal((PlanPhase.Review, true, false, "Delete permanently"), (second.Phase, second.IsDeletion, second.OffersDeletion, second.ConfirmLabel));
        Assert.StartsWith("25 files, 13.4 GB, will be deleted for good.", second.Warning);

        await second.ConfirmAsync();
        Assert.Equal("All 2 items were deleted for good and checked.", second.Summary);
        Assert.False(second.CanUndo || second.OfferRecycleBin);
        second.Cancel();
        Assert.True(storage.Scan.Root.AllocatedBytes < before / 2 && services.Machine.ReadVolumes()[2].FreeBytes > free);

        HistoryViewModel history = shell.Pages.OfType<HistoryViewModel>().Single();
        shell.SelectedPage = history;
        Assert.Equal(("Done", false), (Assert.Single(history.Runs).Status, history.Runs[0].CanRestore));
    });

    [Fact]
    public Task Duplicates_without_a_recycle_bin_are_left_alone() => Ui.WithDemo(async (shell, services) =>
    {
        ProposedPlan plan = services.Plans.Recycle("t", "w", [], [new RecycleRequest(@"E:\presentation.pptx", false, 1)]);
        var dialog = new PlanDialogViewModel(services, plan, "x", _ => { }, _ => Assert.Fail("Never offered here."));
        Assert.False(dialog.OffersDeletion);
        dialog.ReviewDeletion();
        await Task.CompletedTask;
    });

    [Fact]
    public Task A_deletion_that_a_crash_cut_off_says_what_is_left() => Ui.WithDemo(async (shell, services) =>
    {
        ActionPlan plan = services.Plans.Delete([new RecycleRequest(@"E:\Old backup", true, 1)]).Plan;
        DeleteStep step = (DeleteStep)plan.Steps[0];
        foreach ((StepState before, string expected) in new[]
        {
            (step.Before, "before anything was deleted. Everything is still there."),
            (new StepState("other", "40 files, 20 GB"), "Before: 40 files, 20 GB. Still there: 24 files, 13.4 GB. The rest was deleted for good."),
        })
        {
            var run = new ActionRun
            {
                Id = Guid.NewGuid(),
                Plan = plan with { Id = Guid.NewGuid(), Steps = [step with { Before = before }] },
                StartedAt = DateTimeOffset.Now,
                Status = RunStatus.Interrupted,
                Steps = [new StepRecord(0, step with { Before = before }, new StepResult(StepStatus.Started, "Started"))],
            };
            var row = new RunViewModel(run);
            await row.LookAsync(services.Executor.Observe);
            Assert.Contains(expected, row.Steps[0].Outcome);
            await row.LookAsync(_ => new StepState("unreadable", "Some folders in it cannot be read"));
            Assert.EndsWith("cannot be read, so what is left could not be counted.", row.Steps[0].Outcome);
        }
    });

    [Fact]
    public Task A_change_older_than_the_first_page_of_the_history_can_be_undone() => Ui.WithDemo(async (shell, services) =>
    {
        await shell.Storage.StartScanAsync(@"C:\");
        shell.Storage.Selection = [(DemoDisk.Profile + @"\Music", true, 1)];
        await shell.Storage.RecycleSelectionAsync();
        await shell.Dialog!.ConfirmAsync();
        shell.Dialog.Cancel();
        ActionRun oldest = Assert.Single(services.History.Recent(5));
        for (int i = 1; i <= (2 * HistoryViewModel.PageSize) + 20; i++)
        {
            services.History.Begin(new ActionRun
            {
                Id = Guid.NewGuid(),
                Plan = oldest.Plan with { Id = Guid.NewGuid() },
                StartedAt = oldest.StartedAt.AddMinutes(i),
                Status = RunStatus.Failed,
                Steps = [new StepRecord(0, oldest.Plan.Steps[0], new StepResult(StepStatus.Failed, "Failed"))],
            });
        }

        HistoryViewModel history = shell.Pages.OfType<HistoryViewModel>().Single();
        shell.SelectedPage = history;
        Assert.Equal((HistoryViewModel.PageSize, true), (history.Runs.Count, history.HasOlder));
        history.ShowOlder();
        Assert.Equal((2 * HistoryViewModel.PageSize, true), (history.Runs.Count, history.HasOlder));
        Assert.DoesNotContain(history.Runs, r => r.CanRestore);
        history.ShowOlder();
        Assert.Equal(((2 * HistoryViewModel.PageSize) + 21, false), (history.Runs.Count, history.HasOlder));
        Assert.Equal(history.Runs.Count, history.Runs.Select(r => r.Run.Id).Distinct().Count());

        history.Restore(history.Runs[^1]);
        await shell.Dialog!.ConfirmAsync();
        Assert.Equal("Everything is back as it was.", shell.Dialog.Summary);
        shell.Dialog.Cancel();
        Assert.Equal("Put back", history.Runs[^1].Status); // Still listed, so the result can be seen.

        shell.SelectedPage = shell.Pages[0];
        shell.SelectedPage = history;
        Assert.Equal(HistoryViewModel.PageSize, history.Runs.Count);
    });

    [Fact]
    public Task Running_with_another_account_is_said_on_every_page_and_in_every_review() => Ui.WithDemo(async (shell, services) =>
    {
        Assert.Null(shell.AccountNotice);
        shell.SetAccount(new("Admin", "Alex"));
        Assert.StartsWith("SystemLens runs as Admin, but Alex is signed in to Windows.", shell.AccountNotice);
        shell.DismissNotice();
        shell.SelectedPage = shell.Pages[3];
        Assert.NotNull(shell.AccountNotice);

        await shell.Storage.StartScanAsync(@"C:\");
        shell.Storage.Selection = [(DemoDisk.Profile + @"\Music", true, 1)];
        await shell.Storage.RecycleSelectionAsync();
        Assert.Equal((PlanPhase.Review, "This runs as Admin"), (shell.Dialog!.Phase, shell.Dialog.AccountTitle));
        Assert.Contains("change for Admin only", shell.Dialog.AccountNote);
        await shell.Dialog.ConfirmAsync();
        shell.Dialog.Cancel();
        shell.Dialog = new PlanDialogViewModel(services, services.History.Recent(1)[0], _ => { });
        Assert.NotNull(shell.Dialog.AccountTitle);
        shell.Dialog = null;
    });

    [Fact]
    public Task An_item_that_can_never_move_says_so_when_it_is_selected() => Ui.WithDemo(async (shell, _) =>
    {
        StorageViewModel storage = shell.Storage;
        await storage.StartScanAsync(@"C:\");
        storage.Selection = [(@"C:\pagefile.sys", false, 1)];
        await Ui.Until(() => storage.SelectionNote.Length > 0);
        Assert.Equal((true, true, "This cannot be moved, renamed or deleted. Windows manages this itself, so SystemLens will not move it."), (storage.IsSelectionFixed, storage.IsSelectionKept, storage.SelectionNote));
        await storage.MoveSelectionAsync();
        storage.RenameSelection();
        await storage.RecycleSelectionAsync();
        Assert.False(shell.HasLayer);

        // An app may still go to the Recycle Bin of the demo, and one item among others is only left out.
        storage.Selection = [(@"C:\Games\Star Courier", true, 1)];
        await Ui.Until(() => storage.SelectionNote.Length > 0);
        Assert.StartsWith("This cannot be moved or renamed. Star Courier is installed here", storage.SelectionNote);
        Assert.False(storage.IsSelectionKept);
        storage.Selection = [(@"C:\pagefile.sys", false, 1), (DemoDisk.Profile + @"\Music", true, 1)];
        await Ui.Until(() => storage.SelectionNote.Length > 0);
        Assert.StartsWith("1 of these cannot be moved or renamed and will be left out.", storage.SelectionNote);
        Assert.False(storage.IsSelectionFixed);
        storage.Selection = [(DemoDisk.Profile + @"\Music", true, 1)];
        Assert.Empty(storage.SelectionNote);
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
    public Task A_review_with_nothing_left_says_so() => Ui.WithDemo(async (shell, _) =>
    {
        await shell.Storage.StartScanAsync(@"C:\");
        shell.Storage.Selection = [(@"C:\Windows", true, 1)];
        await shell.Storage.RecycleSelectionAsync();
        Assert.Equal("Nothing here can be changed", shell.Dialog!.Title);
        Assert.False(shell.Dialog.ShowsDetails);
        shell.OpenSettings();
        shell.Search.Open();
        Assert.False(shell.Search.IsOpen); // Nothing else opens on top of a review.
        Assert.NotSame(shell.Settings, shell.SelectedPage);
    });

    [Fact]
    public Task Clean_up_opens_without_a_scan() => Ui.WithDemo(async (shell, _) =>
    {
        shell.SelectedPage = shell.Storage;
        Assert.True(shell.Storage.ShowsChooser);
        shell.Storage.Tab = StorageTab.Cleanup;
        await Ui.Until(() => shell.Storage.CleanupRows.Count > 0);
        Assert.False(shell.Storage.ShowsChooser);
        Assert.False(shell.Storage.ShowsResults);
    });

    [Fact]
    public Task Developer_folders_can_be_moved_but_virtual_disks_cannot() => Ui.WithDemo(async (shell, _) =>
    {
        StorageViewModel storage = shell.Storage;
        await storage.StartScanAsync(@"C:\");
        storage.Tab = StorageTab.Developer;
        DeveloperRow disk = storage.DeveloperRows.Single(r => r.Owner == "Docker Desktop");
        DeveloperRow packages = storage.DeveloperRows.Single(r => r.Owner == "old-portfolio");

        // One virtual disk in the selection blocks all of it, so nothing is dropped without saying so.
        storage.DeveloperSelection = [disk, packages];
        await storage.RecycleSelectionAsync();
        Assert.Null(shell.Dialog);

        storage.DeveloperSelection = [packages];
        await storage.RecycleSelectionAsync();
        Assert.Contains(shell.Dialog!.Plan.SideEffects, s => s.Contains("npm install"));
        await shell.Dialog.ConfirmAsync();
        shell.Dialog.Cancel();
        Assert.DoesNotContain(storage.DeveloperRows, r => r.Owner == "old-portfolio");
    });

    [Fact]
    public Task Repositories_are_read_on_request_and_never_offered_for_removal() => Ui.WithDemo(async (shell, _) =>
    {
        StorageViewModel storage = shell.Storage;
        await storage.StartScanAsync(@"C:\");
        storage.Tab = StorageTab.Developer;
        Assert.Empty(storage.Repositories.Rows); // Not before someone asks.
        storage.DeveloperView = DeveloperView.Repositories;
        await Ui.Until(() => storage.Repositories.Rows.Count > 0 && !storage.Repositories.IsReading);
        RepositoriesViewModel repositories = storage.Repositories;
        Assert.Equal(["ml-notes", "inventory", "recipes", "shop-app", "trip-planner", "old-portfolio"], repositories.Rows.Select(r => r.Name));
        Assert.StartsWith("4 of 6 repositories hold work that is only on this PC. 1 more could not be read in full.", repositories.Status);
        Assert.Equal(("All 41 commits", "None"), (repositories.Rows[0].Unpushed, repositories.Rows[0].Remote));
        Assert.Equal("Unknown", repositories.Rows[4].Uncommitted);

        repositories.Current = repositories.Rows[0];
        Assert.Contains("the whole history of 41 commits", repositories.Details);
        Assert.Equal(repositories.Rows[0].FullPath, Assert.Single(storage.Selection).Path);
        Assert.False(storage.CanRecycleSelection || storage.CanMoveSelection || storage.CanRenameSelection);
        await storage.RecycleSelectionAsync();
        Assert.Null(shell.Dialog);

        // Checking again keeps the selected row. A new scan forgets the answers and asks again.
        await repositories.CheckAsync();
        Assert.Equal("ml-notes", repositories.Current?.Name);
        await storage.StartScanAsync(@"D:\");
        await Ui.Until(() => repositories.Status.StartsWith("No Git repositories", StringComparison.Ordinal));
        Assert.Empty(repositories.Rows);
        Assert.Empty(storage.Selection);
        storage.Tab = StorageTab.Map;
        Assert.True(storage.CanRecycleSelection);
    });

    [Fact]
    public Task Package_caches_show_their_projects_and_leave_clearing_to_the_tool() => Ui.WithDemo(async (shell, _) =>
    {
        StorageViewModel storage = shell.Storage;
        await storage.StartScanAsync(@"C:\");
        storage.Tab = StorageTab.Developer;
        storage.DeveloperView = DeveloperView.Caches;
        await Ui.Until(() => storage.Caches.Rows.Count > 0 && !storage.Caches.IsReading);
        PackageCacheRow npm = storage.Caches.Rows.Single(r => r.Title == "npm download cache");
        Assert.Equal("old-portfolio, shop-app", npm.UsedBy);
        Assert.Equal("Not found", storage.Caches.Rows.Single(r => r.Title == "pnpm store").Size);
        storage.Caches.Current = npm;
        Assert.Contains("npm cache clean", storage.Caches.Details);
        Assert.Single(storage.Selection);
        await storage.RecycleSelectionAsync();
        Assert.Null(shell.Dialog);

        // Something selected in one view is never acted on from another.
        storage.DeveloperView = DeveloperView.Folders;
        Assert.Empty(storage.Selection);
    });

    [Fact]
    public Task Totals_follow_a_move_and_an_undo_marks_the_scan() => Ui.WithDemo(async (shell, _) =>
    {
        await shell.Storage.StartScanAsync(@"C:\");
        string before = shell.Storage.Subtitle;
        StorageItem item = shell.Storage.Items.First(i => i.Name == "Users");
        DirectoryNodePath(shell, item.FullPath + @"\Alex\Videos");
        await shell.Storage.RecycleSelectionAsync();
        await shell.Dialog!.ConfirmAsync();
        Assert.Equal(1, shell.Dialog.Completed);
        shell.Dialog.Cancel();
        Assert.NotEqual(before, shell.Storage.Subtitle);
        Assert.DoesNotContain("put back", shell.Storage.ScanNotes);

        HistoryViewModel history = shell.Pages.OfType<HistoryViewModel>().Single();
        shell.SelectedPage = history;
        history.Restore(history.Runs[0]);
        await shell.Dialog!.ConfirmAsync();
        shell.Dialog.Cancel();
        Assert.Contains("put back", shell.Storage.ScanNotes);

        static void DirectoryNodePath(ShellViewModel shell, string path) => shell.Storage.Selection = [(path, true, 1)];
    });

    [Fact]
    public Task Erasing_measurements_needs_a_separate_second_choice() => Ui.WithDemo((shell, _) =>
    {
        shell.OpenSettings();
        shell.Settings.Clear();
        Assert.Null(shell.Settings.ClearNote);
        shell.Settings.AskClear();
        shell.SelectedPage = shell.Pages[0];
        shell.Settings.Clear(); // Leaving the page withdrew the question.
        Assert.Null(shell.Settings.ClearNote);
        shell.Settings.AskClear();
        shell.Settings.Clear();
        Assert.NotNull(shell.Settings.ClearNote);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_timeline_leads_from_a_problem_to_what_came_before_and_back_to_the_page_that_can_undo_it() => Ui.WithDemo(async (shell, _) =>
    {
        ChangesViewModel page = shell.Pages.OfType<ChangesViewModel>().Single();
        shell.SelectedPage = page;
        await shell.Changes.RefreshAsync();
        Assert.StartsWith("Photo Studio was updated from 15.0.4 to 15.1.0, 2 hours before this began: PhotoStudio.exe crashed", page.Headline);
        Assert.Single(page.Rows, r => r.What.StartsWith("Photo Studio was", StringComparison.Ordinal));
        Assert.DoesNotContain("Missing", page.Counts);
        page.Filter = TimelineFilter.Changes;
        Assert.DoesNotContain(page.Rows, r => r.IsProblem);
        page.ShowStandout();
        Assert.Equal(TimelineFilter.All, page.Filter);
        Assert.Equal("PhotoStudio.exe crashed", page.Current!.What);
        Assert.Equal(page.Current.Day, page.SelectedDay);
        DetailPart before = page.Detail.Single(p => p.Label == "Happened before");
        Assert.Contains("same app", before.Items[0].Note);

        // The same line stays chosen when everything is read again.
        string key = page.Current.Key;
        await shell.Changes.RefreshAsync();
        Assert.Equal(key, page.Current?.Key);

        int shown = page.Rows.Count;
        page.ShowRoutine = true;
        Assert.True(page.Rows.Count > shown);
        page.ShowRoutine = false;
        TimelineRow setting = page.Rows.Single(r => r.Kind == "Setting");
        page.SelectedDay = setting.Day;
        Assert.Equal(setting.Day, page.Current?.Day);
        DateOnly empty = page.Days.First(d => d is { Problems: 0, Changes: 0 }).Day;
        page.SelectedDay = empty;
        Assert.Null(page.Current);
        Assert.Equal(empty, page.SelectedDay);
        page.Current = setting;
        page.Go(page.Actions.Single());
        Assert.Same(shell.WindowsSettings, shell.SelectedPage);
        Assert.All(page.Rows.Select(r => r.Change?.Action?.Destination).OfType<string>(), d => Assert.True(d.StartsWith("ms-settings:", StringComparison.Ordinal) || shell.Pages.Any(p => p.Id == d), d));
    });

    [Fact]
    public Task A_change_made_elsewhere_is_noticed_and_one_made_here_is_listed_once() => Ui.WithDemo(async (shell, services) =>
    {
        ChangesViewModel page = shell.Pages.OfType<ChangesViewModel>().Single();
        shell.SelectedPage = page;
        await shell.Changes.RefreshAsync();
        int rows = page.Rows.Count;
        WindowsSetting taskbar = services.Settings.Settings.First(s => s.Key is not null && SettingsCheck.Of(s, services.WindowsSettings).CanChange);
        int other = SettingsCheck.Of(taskbar, services.WindowsSettings).Offered.First().Data;
        services.WindowsSettings.Write(taskbar, other);
        await shell.Changes.RefreshAsync();
        Assert.Equal(rows + 1, page.Rows.Count);
        Assert.StartsWith(taskbar.Name + " changed from", page.Rows[0].What);

        StartupEntry chat = services.Machine.ReadStartup().Single(e => e.Name == "Chat");
        shell.Pages.OfType<StartupViewModel>().Single().Change(new StartupRow(chat, false));
        await shell.Dialog!.ConfirmAsync();
        shell.Dialog.Cancel();
        await shell.Changes.RefreshAsync();
        Assert.Equal(rows + 2, page.Rows.Count);
        Assert.Equal("SystemLens", page.Rows[0].Kind);
    });

    [Fact]
    public Task Noticing_changes_can_be_turned_off_and_erased() => Ui.WithDemo(async (shell, services) =>
    {
        ChangesViewModel page = shell.Pages.OfType<ChangesViewModel>().Single();
        await shell.Changes.RefreshAsync();
        Assert.NotNull(services.History.GetSeen("Startup"));
        shell.OpenSettings();
        shell.Settings.Forget(); // Not asked yet.
        Assert.NotNull(services.History.GetSeen("Startup"));
        shell.Settings.IsNoticing = false;
        shell.Settings.AskForget();
        shell.Settings.Forget();
        await shell.Changes.RefreshAsync();
        Assert.Null(services.History.GetSeen("Startup"));
        Assert.DoesNotContain(page.Rows, r => r.Kind is "Startup" or "Setting");
        Assert.Contains("What SystemLens noticed", page.Counts);
        Assert.Equal("Turned off", page.Sources.Single(s => s.Name == "What SystemLens noticed").State);
        shell.Settings.IsNoticing = true;
        await shell.Changes.RefreshAsync();
        Assert.NotNull(services.History.GetSeen("Startup"));
        Assert.False(page.Sources.Single(s => s.Name == "What SystemLens noticed").IsMissing);
    });

    [Fact]
    public Task Many_requests_at_once_read_one_after_the_other_and_end_with_the_newest_state() => Ui.WithDemo(async (shell, services) =>
    {
        await shell.Changes.RefreshAsync();
        for (int round = 0; round < 5; round++)
        {
            Task[] all = [.. Enumerable.Range(0, 6).Select(_ => shell.Changes.RefreshAsync())];
            services.Memory.Erase();
            await Task.WhenAll([.. all, shell.Changes.RefreshAsync()]);
            Assert.Null(shell.Changes.Problem);
            Assert.NotNull(services.Memory.Since);
        }
    });

    [Fact]
    public Task The_demo_says_why_it_opens_nothing() => Ui.WithDemo((shell, _) =>
    {
        shell.Settings.OpenProject();
        Assert.Contains("demo", shell.Notice);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Missing_readings_are_named_and_never_reported_as_good_news() => Ui.Run(async () =>
    {
        AppServices demo = DemoMachine.Create(System.Windows.Threading.Dispatcher.CurrentDispatcher);
        var machine = new BrokenMachine(demo.Machine);
        AppServices services = demo.With(machine);
        try
        {
            var shell = new ShellViewModel(services);
            var overview = (OverviewViewModel)shell.Pages[0];
            HistoryViewModel history = shell.Pages.OfType<HistoryViewModel>().Single();
            shell.SelectedPage = history;
            Assert.StartsWith("Reading", history.ProblemNote);

            await shell.State.RefreshAsync(); // Startup apps throw, and that must not end the app.
            Assert.Contains("recent errors", overview.Subtitle);
            Assert.Contains("Startup apps could not be read", overview.Subtitle);
            Assert.DoesNotContain("no crashes", history.ProblemNote);

            AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
            shell.SelectedPage = apps;
            await Ui.Until(() => apps.Summary.Contains("could not be read"));

            DateTimeOffset? first = shell.State.LoadedAt;
            await shell.State.RefreshIfOlderAsync(TimeSpan.FromHours(1));
            Assert.Equal(first, shell.State.LoadedAt);
            await shell.State.RefreshIfOlderAsync(TimeSpan.Zero);
            Assert.NotEqual(first, shell.State.LoadedAt);
        }
        finally
        {
            demo.Dispose();
            System.IO.Directory.Delete(demo.DataFolder, recursive: true);
        }
    });

    internal sealed class BrokenMachine(IMachineData real) : IMachineData
    {
        public MachineProfile ReadProfile() => real.ReadProfile();
        public IReadOnlyList<VolumeInfo> ReadVolumes() => real.ReadVolumes();
        public IReadOnlyList<StabilityEvent>? ReadStability() => null;
        public IReadOnlyList<StartupEntry> ReadStartup() => throw new System.Security.SecurityException("Not allowed");
        public IReadOnlyList<InstalledApp> ReadApps() => throw new UnauthorizedAccessException("Not allowed");
        public bool IsRestartPending() => false;
        public IReadOnlyList<SystemLens.Core.Devices.DeviceInfo>? ReadDevices() => null;
        public SystemLens.Core.Changes.WindowsRecords ReadChanges() => real.ReadChanges();
    }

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
