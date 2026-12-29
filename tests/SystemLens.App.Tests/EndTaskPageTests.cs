using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SystemLens.App.ViewModels;
using SystemLens.Core.Actions;

namespace SystemLens.App.Tests;

public class EndTaskPageTests
{
    private static async Task<ActivityViewModel> Shown(ShellViewModel shell)
    {
        ActivityViewModel page = shell.Pages.OfType<ActivityViewModel>().Single();
        shell.SelectedPage = page;
        await Ui.Until(() => page.Rows.Any(r => r.Name == "Photo Studio"));
        return page;
    }

    private static ProcessRow Row(ActivityViewModel page, string program) => page.Rows.Single(r => r.Key == program);

    [Fact]
    public Task Ending_asks_once_and_then_no_more_when_told_so() => Ui.WithDemo(async (shell, services) =>
    {
        ActivityViewModel page = await Shown(shell);
        page.Selected = Row(page, "CodeEditor.exe");
        await page.EndAsync();
        Assert.StartsWith("End Code Editor?", shell.Confirm!.Title, StringComparison.Ordinal);
        Assert.True(shell.HasLayer);
        shell.Confirm.Cancel();
        Assert.Null(shell.Confirm);
        Assert.Contains(page.Rows, r => r.Key == "CodeEditor.exe");

        await page.EndAsync();
        shell.Confirm!.IsOptionOn = true;
        shell.Confirm.Accept();
        await Ui.Until(() => page.Outcome is not null);
        Assert.Equal("Code Editor has ended. It closed by itself.", page.Outcome);
        Assert.DoesNotContain(page.Rows, r => r.Key == "CodeEditor.exe");
        Assert.Null(page.Selected); // So that pressing Delete once more does not end the next one.
        Assert.False(shell.Settings.AsksBeforeEnding);

        page.Selected = Row(page, "CloudDrive.exe");
        await page.EndAsync();
        Assert.Null(shell.Confirm);
        Assert.Equal("Cloud Drive has ended.", page.Outcome);
        shell.Settings.AsksBeforeEnding = true;
        page.Selected = Row(page, "Chat.exe");
        await page.EndAsync();
        Assert.NotNull(shell.Confirm);
        shell.Confirm.Cancel();

        Assert.Equal(["End Cloud Drive", "End Code Editor"], services.History.Recent(2).Select(r => r.Plan.Title));
    });

    [Fact]
    public Task What_may_hold_unsaved_work_stays_until_it_is_ended_again() => Ui.WithDemo(async (shell, _) =>
    {
        ActivityViewModel page = await Shown(shell);
        shell.Settings.AsksBeforeEnding = false;
        page.Selected = Row(page, "PhotoStudio.exe");
        Assert.Equal("End task", page.EndLabel);
        await page.EndAsync();
        Assert.StartsWith("Photo Studio: Its window is still open.", page.Outcome, StringComparison.Ordinal);
        Assert.Equal("End it now", page.EndLabel);
        Assert.NotNull(page.Selected);
        ProcessRow studio = page.Selected;
        page.Selected = Row(page, "Chat.exe");
        page.Selected = studio;
        Assert.Equal("End task", page.EndLabel); // Coming back later is not the same as saying it twice.
        await page.EndAsync();
        await page.EndAsync();
        Assert.StartsWith("Photo Studio has ended.", page.Outcome, StringComparison.Ordinal);
    });

    [Fact]
    public Task What_Windows_needs_stays_also_without_a_question() => Ui.WithDemo(async (shell, services) =>
    {
        ActivityViewModel page = await Shown(shell);
        shell.Settings.AsksBeforeEnding = false;
        foreach (string program in new[] { "dwm.exe", "SystemLens.exe" })
        {
            page.Selected = Row(page, program);
            await page.EndAsync();
            Assert.Contains(" was not ended. ", page.Outcome, StringComparison.Ordinal);
            Assert.Contains(page.Rows, r => r.Key == program);
        }

        int before = services.History.Recent(50).Count;
        page.Selected = Row(page, "MsMpEng.exe");
        Assert.False(page.NeedsRights);
        await page.EndAsync();
        Assert.True(page.NeedsRights);
        Assert.EndsWith(EndTaskStepHandler.NeedsRights, page.Outcome, StringComparison.Ordinal);
        Assert.Equal(before + 1, services.History.Recent(50).Count);

        page.Selected = Row(page, "explorer.exe");
        Assert.Equal(("Restart", false), (page.EndLabel, page.CanEndTree));
        await page.EndAsync();
        Assert.Equal("Windows Explorer has started again.", page.Outcome);
    });

    /// <summary>Delete, Enter, and the keyboard is back in the table without anything selected there.</summary>
    [Fact]
    public Task A_task_ends_from_the_keyboard() => Ui.WithDemo(async (shell, _) =>
    {
        ActivityViewModel page = await Shown(shell);
        var window = new MainWindow { DataContext = shell, Left = -4000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            async Task Idle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            void Press(Key key) => ((UIElement)Keyboard.FocusedElement).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            await Idle();
            DataGrid table = SearchTests.Within<Views.ActivityPage>(window)!.Table;
            page.Selected = Row(page, "CloudDrive.exe");
            table.CurrentCell = new DataGridCellInfo(page.Selected, table.Columns[0]);
            table.Focus();
            await Idle();
            Press(Key.Delete);
            await Ui.Until(() => shell.Confirm is not null);
            await Idle();
            Button focused = Assert.IsType<Button>(Keyboard.FocusedElement);
            Assert.Equal(("End task", true), (focused.Content, focused.IsDefault));
            shell.Confirm!.Accept();
            await Ui.Until(() => page.Outcome is not null);
            await Idle();
            Assert.Equal("Cloud Drive has ended.", page.Outcome);
            Assert.Null(table.SelectedItem);
            Assert.True(table.IsKeyboardFocusWithin, "The keyboard is at " + Keyboard.FocusedElement);
            Press(Key.Delete);
            await Idle();
            Assert.Null(shell.Confirm);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task Apps_background_and_Windows_are_kept_apart() => Ui.WithDemo(async (shell, _) =>
    {
        ActivityViewModel page = await Shown(shell);
        int all = page.Rows.Count;
        page.Kind = ProcessKind.Apps;
        Assert.Contains(page.Rows, r => r.Name == "Web Browser");
        Assert.DoesNotContain(page.Rows, r => r.Key is "CloudDrive.exe" or "dwm.exe");
        int apps = page.Rows.Count;
        page.Kind = ProcessKind.Background;
        Assert.Contains(page.Rows, r => r.Key == "CloudDrive.exe");
        int background = page.Rows.Count;
        page.Kind = ProcessKind.Windows;
        Assert.Contains(page.Rows, r => r.Key == "dwm.exe");
        Assert.Equal(all, apps + background + page.Rows.Count);

        page.Find("explorer.exe");
        Assert.Equal((ProcessKind.All, "explorer.exe"), (page.Kind, page.Selected?.Key));
        page.Filter = "photo st"; // The name that people know, not only that of the file.
        Assert.Equal("PhotoStudio.exe", Assert.Single(page.Rows).Key);
    });

    [Fact]
    public void A_program_has_its_own_picture()
    {
        Assert.NotNull(Services.ProgramIcons.Of(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")));
        Assert.Null(Services.ProgramIcons.Of(@"C:\Not there\program.exe"));
    }

    [Fact]
    public Task Administrator_rights_are_offered_once() => Ui.WithDemo((shell, services) =>
    {
        shell.Rights.OfferOnce();
        Assert.Equal("Not now", shell.Confirm!.CancelLabel);
        shell.Confirm.Cancel();
        shell.Rights.OfferOnce();
        Assert.Null(shell.Confirm);

        Assert.False(RightsViewModel.IsAskedAtStart(services));
        shell.Rights.Offer();
        shell.Confirm!.IsOptionOn = true;
        shell.Confirm.Accept();
        Assert.True(RightsViewModel.IsAskedAtStart(services));
        Assert.Contains("demo", shell.Notice, StringComparison.Ordinal);
        return Task.CompletedTask;
    });
}
