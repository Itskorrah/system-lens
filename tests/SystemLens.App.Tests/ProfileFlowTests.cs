using SystemLens.App.Demo;
using SystemLens.App.Services;
using SystemLens.App.ViewModels;
using SystemLens.Core.Actions;
using SystemLens.Core.Gaming;
using SystemLens.Core.Profiles;
using SystemLens.Core.Settings;

namespace SystemLens.App.Tests;

public class ProfileFlowTests
{
    [Fact]
    public Task A_profile_is_reviewed_switched_on_shown_everywhere_and_ended() => WithPage("work", async (shell, services, page) =>
    {
        Assert.Null(shell.ProfileMarker);
        Assert.Equal(["Taskbar button labels", "File name extensions", "Tips and suggested apps in Start"], page.Rows.Select(r => r.Name));
        Assert.False(page.Rows[2].CanInclude); // A policy decides it.
        Assert.NotNull(page.Rows[2].Note);
        Assert.StartsWith("2 settings change.", page.ChosenText, StringComparison.Ordinal);
        page.Rows[0].IsIncluded = false;
        await page.ReloadAsync();
        Assert.False(page.Rows[0].IsIncluded); // A choice survives reading again.
        page.Rows[1].IsIncluded = false;
        Assert.False(page.CanReview);
        page.Rows[0].IsIncluded = page.Rows[1].IsIncluded = true;

        await page.ReviewAsync();
        Assert.Equal(["Always combine (not set)", "Hidden"], shell.Dialog!.Steps.Select(s => s.Before));
        Assert.Null(shell.Dialog.FirstTitle);
        await shell.Dialog.ConfirmAsync();
        Assert.Equal("Work is on. All 2 settings were changed and checked.", shell.Dialog.Summary);
        shell.Dialog.Cancel();
        await Ui.Until(() => shell.ProfileMarker == "Work is on" && page.Rows.Count > 0);
        Assert.StartsWith("since ", shell.ProfileMarkerDetail, StringComparison.Ordinal);
        Assert.True(page.IsCurrentOn);
        Assert.Equal("Work, on", page.Current.FullName);
        Assert.Equal(["Always combine (not set)", "Hidden"], page.ActiveRows.Select(r => r.After));

        shell.SelectedPage = shell.Pages[0];
        page.Current = page.Tabs[0];
        shell.OpenActiveProfile();
        Assert.Same(page, shell.SelectedPage);
        Assert.Equal("work", page.Current.Profile.Id);

        await page.EndAsync();
        Assert.Equal("End Work", shell.Dialog!.Title);
        await shell.Dialog.ConfirmAsync();
        Assert.Equal("Work has ended. The settings are back as they were.", shell.Dialog.Summary);
        shell.Dialog.Cancel();
        await Ui.Until(() => shell.ProfileMarker is null);
        Assert.Equal(StoredValue.NotSet, services.WindowsSettings.Read(services.Settings.Find("taskbar-labels")!));
    });

    [Fact]
    public Task A_damaged_record_of_the_profile_does_not_stop_other_undo() => WithPage("work", async (shell, services, page) =>
    {
        shell.WindowsSettings.Open("taskbar-alignment");
        await Ui.Until(() => shell.WindowsSettings.Current?.Id == "taskbar-alignment");
        shell.WindowsSettings.Current!.Options[1].IsChosen = true;
        await shell.WindowsSettings.ReviewAsync();
        await shell.Dialog!.ConfirmAsync();
        shell.Dialog.Cancel();
        await SwitchOn(shell, page);
        using (var file = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={System.IO.Path.Combine(services.DataFolder, "history.db")};Pooling=False"))
        {
            file.Open();
            using Microsoft.Data.Sqlite.SqliteCommand damage = file.CreateCommand();
            damage.CommandText = "UPDATE run SET plan = substr(plan, 1, 200) WHERE started = (SELECT max(started) FROM run)";
            Assert.Equal(1, damage.ExecuteNonQuery());
        }

        await shell.ProfileOn.RefreshAsync();
        Assert.Contains("could not read whether a profile is on", shell.ProfileOn.Problem);
        await page.ReviewAsync();
        Assert.Null(shell.Dialog); // Another profile must not start on top of one that may be on.

        HistoryViewModel history = shell.Pages.OfType<HistoryViewModel>().Single();
        shell.SelectedPage = history;
        Assert.Equal(["Cannot be read", "Done"], history.Runs.Select(r => r.Status));
        history.Restore(history.Runs[1]);
        await shell.Dialog!.ConfirmAsync();
        Assert.Equal(StoredValue.NotSet, services.WindowsSettings.Read(services.Settings.Find("taskbar-alignment")!));
    });

    [Fact]
    public Task Switching_ends_the_first_and_keeps_a_newer_choice() => WithPage("work", async (shell, services, page) =>
    {
        await SwitchOn(shell, page);
        services.WindowsSettings.Write(services.Settings.Find("taskbar-labels")!, 2);
        page.Open("battery");
        await shell.ProfileOn.RefreshAsync();
        await page.ReloadAsync();
        Assert.Equal("After Work ends", page.NowLabel);
        Assert.Equal("Review and switch to Battery", page.ReviewLabel);
        await page.ReviewAsync();
        PlanDialogViewModel dialog = shell.Dialog!;
        Assert.Equal("First, Work ends", dialog.FirstTitle);
        Assert.Equal(["Taskbar button labels: stays Never combine, because it was changed since", "File name extensions: back to Hidden"], dialog.First);
        await dialog.ConfirmAsync();
        Assert.StartsWith("Work has ended, except for what was changed since. Battery is on.", dialog.Summary, StringComparison.Ordinal);
        Assert.Equal((2, 1, 0), (Number(services, "taskbar-labels"), Number(services, "explorer-extensions"), Number(services, "look-apps")));

        await dialog.UndoAsync(); // Ends the second. The first does not come back.
        Assert.Equal("Battery has ended. The settings are back as they were.", dialog.Summary);
        dialog.Cancel();
        await Ui.Until(() => shell.ProfileMarker is null);
        Assert.Equal((2, 1, 1), (Number(services, "taskbar-labels"), Number(services, "explorer-extensions"), Number(services, "look-apps")));
    });

    [Fact]
    public Task What_cannot_be_put_back_now_is_named_and_can_be_left() => WithPage("work", async (shell, services, page) =>
    {
        await SwitchOn(shell, page);
        ((DemoSettings)services.WindowsSettings).Policies.Add("NoFolderOptions");
        page.Open("battery");
        await shell.ProfileOn.RefreshAsync();
        await page.ReloadAsync();
        await page.ReviewAsync();
        Assert.Null(shell.Dialog);
        Assert.StartsWith("Work cannot end completely now", page.Problem, StringComparison.Ordinal);

        await page.EndAsync();
        Assert.Contains(shell.Dialog!.Steps, s => s is { After: "Stays", Detail: not null });
        await shell.Dialog.ConfirmAsync();
        Assert.Equal("Work has not ended completely. 1 setting is left. The reason is above.", shell.Dialog.Summary);
        shell.Dialog.Cancel();
        await Ui.Until(() => shell.ProfileMarker == "Work is partly on");
        Assert.True(page.CanLetGo);
        Assert.Equal("Try again", page.EndLabel);
        await page.LetGoAsync();
        Assert.Null(shell.ProfileMarker);
        Assert.Equal(0, Number(services, "explorer-extensions"));
        Assert.True(services.History.Recent(1)[0].CanRestore);
    });

    [Fact]
    public Task Undo_in_history_ends_the_profile_and_a_crash_is_told() => WithPage("work", async (shell, services, page) =>
    {
        await SwitchOn(shell, page);
        services.WindowsSettings.Write(services.Settings.Find("taskbar-labels")!, 2);
        HistoryViewModel history = shell.Pages.OfType<HistoryViewModel>().Single();
        shell.SelectedPage = history;
        await Ui.Until(() => history.Runs.Count > 0);
        history.Restore(history.Runs[0]);
        Assert.Equal("End Work", shell.Dialog!.Title);
        await shell.Dialog.ConfirmAsync();
        Assert.Equal("Work has ended. 1 setting stays as changed since, and the rest is back as it was.", shell.Dialog.Summary);
        Assert.StartsWith(ActionExecutor.LeftAlone, shell.Dialog.Steps[0].Outcome, StringComparison.Ordinal);
        shell.Dialog.Cancel();
        await Ui.Until(() => shell.ProfileMarker is null && history.Runs[0].Status == "Put back, except newer choices");
        Assert.False(history.Runs[0].CanRestore);
    });

    [Fact]
    public Task Gaming_leads_to_a_recording_and_then_to_the_comparison() => WithPage("gaming", async (shell, services, page) =>
    {
        Assert.Equal("Record a session", page.MeasureLabel);
        Assert.Equal("Already set like this, so nothing changes.", page.Rows[0].Note);
        await SwitchOn(shell, page);
        Assert.Equal("Record a session", page.MeasureLabel);
        GamingViewModel gaming = shell.Gaming;
        await page.MeasureAsync();
        Assert.Same(gaming, shell.SelectedPage);
        await Ui.Until(() => gaming.Rows.Count > 0);
        gaming.SelectedApp = gaming.Apps.Single(a => a.Name == "StarCourier.exe");
        await gaming.StartAsync();
        await Task.Delay(1300);
        await gaming.StopAsync();
        long newest = gaming.Rows[0].Id;

        page.Open("gaming");
        await Ui.Until(() => page.MeasureLabel == "Compare the two");
        await page.MeasureAsync();
        Assert.Equal((GamingTab.Compare, newest), (gaming.Tab, gaming.Second!.Id));
        Assert.True(gaming.First!.Session.StartedAt < gaming.Second.Session.StartedAt);
        Assert.Equal(gaming.First.App, gaming.Second.App);
    });

    [Fact]
    public Task Search_leads_to_a_profile() => Ui.WithDemo((shell, _) =>
    {
        shell.Search.Open();
        shell.Search.Query = "quiet";
        shell.Search.Selected = shell.Search.Results.Single(r => r.Title == "Quiet profile");
        shell.Search.Accept();
        Assert.Same(shell.Profiles, shell.SelectedPage);
        Assert.Equal("quiet", shell.Profiles.Current.Profile.Id);
        return Task.CompletedTask;
    });

    private static int Number(AppServices services, string id) => services.WindowsSettings.Read(services.Settings.Find(id)!).Number;

    private static async Task SwitchOn(ShellViewModel shell, ProfilesViewModel page)
    {
        await page.ReviewAsync();
        await shell.Dialog!.ConfirmAsync();
        shell.Dialog.Cancel();
        await Ui.Until(() => shell.ProfileMarker is not null);
        await page.ReloadAsync();
    }

    private static Task WithPage(string id, Func<ShellViewModel, AppServices, ProfilesViewModel, Task> test) => Ui.WithDemo(async (shell, services) =>
    {
        shell.Profiles.Open(id);
        await shell.ProfileOn.RefreshAsync();
        await shell.Profiles.ReloadAsync();
        await test(shell, services, shell.Profiles);
    });
}
