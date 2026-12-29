using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SystemLens.App.ViewModels;
using SystemLens.App.Views;

namespace SystemLens.App.Tests;

public class SearchTests
{
    private static string[] Titles(ShellViewModel shell, string query)
    {
        shell.Search.Query = query;
        return [.. shell.Search.Results.Select(r => r.Title)];
    }

    internal static T? Within<T>(DependencyObject parent) where T : DependencyObject =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => VisualTreeHelper.GetChild(parent, i)).Select(c => c as T ?? Within<T>(c)).FirstOrDefault(c => c is not null);

    private static void Open(ShellViewModel shell, string query, string title)
    {
        Titles(shell, query);
        shell.Search.Selected = shell.Search.Results.First(r => r.Title == title);
        shell.Search.Accept();
    }

    [Fact]
    public Task Every_page_and_every_tab_can_be_reached() => Ui.WithDemo((shell, _) =>
    {
        var reached = new HashSet<object>();
        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        HistoryViewModel history = shell.Pages.OfType<HistoryViewModel>().Single();
        ChangesViewModel changes = shell.Pages.OfType<ChangesViewModel>().Single();
        foreach (SearchResult result in shell.Search.Fixed.Where(r => r.Kind == SearchKind.Place))
        {
            shell.Settings.Wanted = null;
            result.Open();
            reached.Add(shell.SelectedPage!);
            reached.UnionWith(shell.SelectedPage switch
            {
                GamingViewModel gaming => gaming.Tab == GamingTab.Compare ? [gaming.Tab, gaming.Trend.Way] : [gaming.Tab],
                StorageViewModel storage => storage.Tab == StorageTab.Developer ? [storage.Tab, storage.DeveloperView] : [storage.Tab],
                AppsViewModel => [apps.Tab],
                HistoryViewModel => [history.Tab],
                ChangesViewModel => [changes.Tab],
                MaintenanceViewModel maintenance => [maintenance.Tab],
                SettingsViewModel { Wanted: { } part } => [part],
                _ => Array.Empty<object>(),
            });
        }

        void All<T>() where T : struct, Enum => Assert.All(Enum.GetValues<T>(), v => Assert.Contains(v, reached));
        Assert.All(shell.Pages.Append(shell.Settings), p => Assert.Contains(p, reached));
        All<GamingTab>();
        All<CompareWay>();
        All<StorageTab>();
        All<DeveloperView>();
        All<AppsTab>();
        All<HistoryTab>();
        All<ChangesTab>();
        All<MaintenanceTab>();
        All<SettingsPart>();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Everything_is_found_by_its_own_name() => Ui.WithDemo((shell, _) =>
    {
        foreach (SearchResult result in shell.Search.Fixed.ToArray())
        {
            Assert.Contains(result.Title, Titles(shell, result.Title).Take(3));
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task Everyday_words_and_typing_mistakes_lead_to_the_right_place() => Ui.WithDemo((shell, _) =>
    {
        (string Query, string Title)[] expected =
        [
            ("taks manager", "Activity"), ("ram", "This PC"), ("what is using my memory", "Memory use"), ("disk full", "Storage"), ("biggest files", "Largest files"),
            ("dublicates", "Duplicate files"), ("temp files", "Clean up"), ("autostart", "Startup apps"), ("bloatware", "Remove preinstalled apps"),
            ("update apps", "App updates"), ("install program", "Get new apps"), ("new computer", "App lists"), ("blue screen", "Problems Windows recorded"),
            ("undo", "Undo a change"), ("why is my pc slow", "What changed?"), ("wifi", "Connection"), ("slow intrenet", "Connection"), ("fps", "Gaming"),
            ("benchmrk", "Benchmark"), ("compare sessions", "Compare two sessions"), ("play time", "Games that are recorded"), ("anti cheat", "How games are measured"),
            ("dark mode", "Light or dark look"), ("thmee", "Light or dark look"), ("record games automatically", "Record games automatically"),
            ("delete history", "Erase recorded measurements"), ("delete sessions", "Erase recorded sessions"), ("privacy", "Data folder and privacy"),
            ("licence", "About SystemLens"), ("old drivers", "Drivers and devices"), ("sfc scannow", "Check Windows’ system files"), ("npm", "Package caches"),
            ("git", "Git repositories"), ("do not distrub", "Do not disturb"), ("file extensions", "File name extensions"), ("hz", "Refresh rate"),
            ("svchost", "Service Host (svchost)"), ("studder", "Stutter"), ("battery profile", "Battery profile"), ("last 24 hours", "Activity in the last 24 hours"),
            ("text size", "Text size"), ("biger text", "Text size"), ("letters too small", "Text size"), ("accent color", "Custom look"), ("own colours", "Custom look"), ("change background", "Custom look"),
        ];
        string[] missed = [.. expected.Where(e => !Titles(shell, e.Query).Take(4).Contains(e.Title)).Select(e => $"{e.Query}: {string.Join(" | ", Titles(shell, e.Query))}")];
        Assert.Empty(missed);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Games_sessions_and_apps_of_this_pc_are_found() => Ui.WithDemo(async (shell, services) =>
    {
        shell.Search.Open();
        await Ui.Until(() => Titles(shell, "old quest").Contains("Old Quest"));
        Assert.True(shell.Search.Results.Count(r => r.Kind == SearchKind.Session) is > 0 and <= 9);
        Open(shell, "old quest", "Old Quest");
        await Ui.Until(() => shell.Gaming.GameFilter.Game == "Old Quest");
        Assert.Equal((GamingTab.Sessions, shell.Gaming), (shell.Gaming.Tab, shell.SelectedPage));
        Assert.All(shell.Gaming.Rows, r => Assert.Equal("Old Quest", r.Game));

        long wanted = services.History.Sessions().Last(s => s.Game != "Old Quest").Id;
        await shell.Gaming.OpenSessionAsync(wanted);
        Assert.Equal(wanted, shell.Gaming.Current!.Id); // Also when another game was chosen before.
        services.History.RemoveSession(wanted);
        await shell.Gaming.OpenSessionAsync(wanted);
        Assert.Contains("no longer", shell.Notice);

        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        apps.Tab = AppsTab.Lists;
        Open(shell, "code editr", "Code Editor");
        await Ui.Until(() => apps.Rows.Count > 0);
        Assert.Same(apps, shell.SelectedPage);
        Assert.Equal(AppsTab.Installed, apps.Tab);
        Assert.All(apps.Rows, r => Assert.Contains("Code Editor", r.Name));
    });

    [Fact]
    public Task Late_results_keep_the_choice_and_many_apps_do_not_hide_the_pages() => Ui.WithDemo(async (shell, _) =>
    {
        Titles(shell, "game");
        shell.Search.Move(2);
        string chosen = shell.Search.Selected!.Title;
        await shell.Search.ReadOwnAsync();
        Assert.Equal(chosen, shell.Search.Selected!.Title);
        shell.Search.Query = "gamin"; // Typing on asks something new, so the best comes first again.
        Assert.Same(shell.Search.Results[0], shell.Search.Selected);
        shell.Search.Query = "game";
        Assert.All(new[] { SearchKind.App, SearchKind.Session, SearchKind.Game }, k => Assert.True(shell.Search.Results.Count(r => r.Kind == k) <= 3));
        Titles(shell, "zzzz");
        Assert.StartsWith("Nothing matches", shell.Search.Note, StringComparison.Ordinal);
    });

    [Fact]
    public Task Settings_scroll_to_the_part_that_was_searched_for() => Ui.WithDemo(async (shell, _) =>
    {
        var window = new MainWindow { DataContext = shell, Left = -4000, Height = 500, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            foreach (SettingsPart part in Enum.GetValues<SettingsPart>().Reverse()) // The first one comes when the page is not there yet.
            {
                shell.Settings.Open(part);
                await Ui.Until(() => shell.Settings.Wanted is null);
                window.UpdateLayout();
                SettingsPage page = Within<SettingsPage>(window)!;
                var title = (TextBlock)page.FindName(part + "Part");
                double top = title.TranslatePoint(default, page.Scroll).Y;
                Assert.InRange(top, 0, page.Scroll.ViewportHeight - title.ActualHeight);
                var focused = (FrameworkElement)FocusManager.GetFocusedElement(window);
                Assert.True(focused.TranslatePoint(default, page.Parts).Y > title.TranslatePoint(default, page.Parts).Y, $"{part}: the keyboard is in front of it");
            }
        }
        finally
        {
            window.Close();
        }
    });
}
