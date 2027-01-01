using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SystemLens.App.Controls;
using SystemLens.App.Theme;
using SystemLens.App.ViewModels;
using SystemLens.App.Views;
using SystemLens.Core.Gaming;
using SystemLens.Core.Knowledge;

namespace SystemLens.App.Tests;

public partial class ScreenTests
{
    [Fact]
    public Task Tables_work_from_the_keyboard() => Ui.WithDemo(async (shell, _) =>
    {
        await shell.Storage.StartScanAsync(@"C:\");
        shell.SelectedPage = shell.Storage;
        shell.Storage.Tab = StorageTab.Largest;
        var window = new MainWindow { DataContext = shell, Left = -4000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
        ((App)Application.Current).ApplyTheme(ThemeChoice.Light, null);
        window.Show();
        try
        {
            async Task Idle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            async Task Press(Key key)
            {
                var focused = (UIElement)Keyboard.FocusedElement;
                bool Raise(RoutedEvent stage)
                {
                    var press = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = stage };
                    focused.RaiseEvent(press);
                    return press.Handled;
                }

                if (!Raise(Keyboard.PreviewKeyDownEvent))
                {
                    Raise(Keyboard.KeyDownEvent);
                }

                Raise(Keyboard.KeyUpEvent);

                await Idle();
            }

            static T Find<T>(DependencyObject from, Func<T, bool> wanted)
                where T : DependencyObject =>
                Tree(from).OfType<T>().First(wanted);

            await Idle();
            DataGrid largest = Find<DataGrid>(window, g => g.Name == "LargestTable");
            largest.Focus();
            largest.CurrentCell = new DataGridCellInfo(largest.Items[0], largest.Columns[0]);
            largest.SelectedIndex = 0;
            await Press(Key.Down);
            await Press(Key.Down);
            string selected = shell.Storage.SelectionText;
            Assert.NotEmpty(selected);

            // One Tab leaves the table and keeps what the buttons act on.
            await Press(Key.Tab);
            Assert.IsType<Button>(Keyboard.FocusedElement);
            Assert.Equal(selected, shell.Storage.SelectionText);

            // Up from the first row reaches the headings, and Space sorts.
            largest.SelectedIndex = 0;
            largest.CurrentCell = new DataGridCellInfo(largest.Items[0], largest.Columns[0]);
            largest.Focus();
            await Idle();
            await Press(Key.Up);
            DataGridColumnHeader header = Assert.IsType<DataGridColumnHeader>(Keyboard.FocusedElement);
            await Press(Key.Space);
            Assert.NotNull(header.Column.SortDirection);
            await Press(Key.Down);
            Assert.IsType<DataGridCell>(Keyboard.FocusedElement);

            // Leaving the tab clears the highlight as well as the bar.
            shell.Storage.Tab = StorageTab.Map;
            await Idle();
            Assert.Null(largest.SelectedItem);

            // Enter opens folders only, and never moves the selection off a file.
            DataGrid folders = Find<DataGrid>(window, g => g.Name == "FolderTable");
            shell.Storage.Open(shell.Storage.Scan!.Root.Find(Demo.DemoDisk.Profile + @"\Downloads")!); // At the top of the drive are only files that Windows needs.
            await Idle();
            StorageItem file = shell.Storage.Items.First(i => !i.IsFolder);
            folders.SelectedItem = file;
            folders.CurrentCell = new DataGridCellInfo(file, folders.Columns[0]);
            folders.Focus();
            await Press(Key.Enter);
            Assert.Equal(file.FullPath, Assert.Single(shell.Storage.Selection).Path);

            // F2 asks for a name with the ending left out of the selection, Enter reviews, and Cancel has the focus there.
            folders.CurrentCell = new DataGridCellInfo(file, folders.Columns[0]);
            folders.Focus();
            await Idle();
            IInputElement start = Keyboard.FocusedElement;
            KeyBinding rename = Find<Views.StoragePage>(window, _ => true).InputBindings.OfType<KeyBinding>().Single(b => b.Key == Key.F2);
            rename.Command.Execute(null);
            await Idle();
            TextBox entry = Assert.IsType<TextBox>(Keyboard.FocusedElement);
            Assert.Equal(System.IO.Path.GetFileNameWithoutExtension(file.Name), entry.SelectedText);
            entry.Text = "final:cut";
            await Press(Key.Return);
            await Ui.Until(() => shell.Dialog is not null || shell.Prompt!.Problem.Length > 0);
            Assert.Contains("cannot contain", shell.Prompt!.Problem);
            await Press(Key.Escape);
            Assert.False(shell.HasLayer);
            await Idle();
            Assert.Same(start, Keyboard.FocusedElement);

            // Enter in the search box searches, and Space on a row chooses the app.
            AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
            shell.SelectedPage = apps;
            apps.Tab = AppsTab.Find;
            await Idle();
            TextBox words = Find<TextBox>(window, b => b.Name == "WordsBox");
            words.Focus();
            words.Text = "note";
            await Press(Key.Return);
            await Ui.Until(() => apps.Find.HasRows);
            await Idle();
            words.Focus();
            for (int i = 0; i < 6 && Keyboard.FocusedElement is not DataGridCell; i++)
            {
                ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                await Idle();
            }

            Assert.IsType<DataGridCell>(Keyboard.FocusedElement);
            await Press(Key.Space);
            Assert.True(apps.Find.Rows[0].IsChosen);
            Assert.True(apps.Find.CanReview);
            shell.SelectedPage = shell.Storage;
            await Idle();
            folders = Find<DataGrid>(window, g => g.Name == "FolderTable");
            folders.Focus();
            await Idle();

            // Closing a layer puts the keyboard back.
            IInputElement before = Keyboard.FocusedElement;
            shell.Search.Open();
            await Idle();
            Assert.NotSame(before, Keyboard.FocusedElement);
            shell.Search.Close();
            await Idle();
            Assert.Same(before, Keyboard.FocusedElement);
            shell.Explain.Open("memory");
            await Idle();
            Assert.NotSame(before, Keyboard.FocusedElement);
            shell.Explain.Close();
            await Idle();
            Assert.Same(before, Keyboard.FocusedElement);
        }
        finally
        {
            window.Close();
        }

        static IEnumerable<DependencyObject> Tree(DependencyObject at)
        {
            yield return at;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            {
                foreach (DependencyObject child in Tree(VisualTreeHelper.GetChild(at, i)))
                {
                    yield return child;
                }
            }
        }
    });

    // Two facts instead of a theory, so that two processes can run them at the same time.
    [Fact]
    public Task Every_screen_loads_without_binding_errors_and_names_its_controls_in_light() => LoadEveryScreen(ThemeChoice.Light);

    [Fact]
    public Task Every_screen_loads_without_binding_errors_and_names_its_controls_in_dark() => LoadEveryScreen(ThemeChoice.Dark);

    [Fact]
    public Task Every_screen_loads_without_binding_errors_and_names_its_controls_in_a_contrast_theme() => LoadEveryScreen(ThemeChoice.Dark, ContrastColors.Known["desert"]);

    /// <summary>Dark text on a coloured ground, half as large again.</summary>
    [Fact]
    public Task Every_screen_loads_without_binding_errors_and_names_its_controls_in_a_custom_look() => LoadEveryScreen(ThemeChoice.Custom, null, Cream);

    [Fact]
    public Task Every_gaming_screen_loads_without_binding_errors_and_names_its_controls_in_a_custom_look() => LoadGaming(ThemeChoice.Custom, null, Cream);

    private static readonly CustomLook Cream = CustomLook.Read("#C85A1E #FBF4E4 #3B2A1E 150")!;

    // The Gaming page alone, because all of it at once takes too long on a busy machine.
    [Fact]
    public Task Every_gaming_screen_loads_without_binding_errors_and_names_its_controls_in_light() => LoadGaming(ThemeChoice.Light);

    [Fact]
    public Task Every_gaming_screen_loads_without_binding_errors_and_names_its_controls_in_dark() => LoadGaming(ThemeChoice.Dark);

    [Fact]
    public Task Every_gaming_screen_loads_without_binding_errors_and_names_its_controls_in_a_contrast_theme() => LoadGaming(ThemeChoice.Dark, ContrastColors.Known["desert"]);

    /// <summary>Pages that describe their own states. The older ones are walked through in the tests above.</summary>
    public static TheoryData<string> PagesThatWalk =>
    [
        "overview",
        "developer",
        "experiments",
        "history",
    ];

    [Theory]
    [MemberData(nameof(PagesThatWalk))]
    public Task Every_state_of_a_page_loads_without_binding_errors_and_names_its_controls(string id) => Load(ThemeChoice.Dark, null, null, async (shell, _, _, check) =>
    {
        PageViewModel page = shell.Pages.Single(p => p.Id == id);
        shell.SelectedPage = page;
        await check(id);
        await page.WalkAsync(name => check(id + ", " + name));
    });

    private static Task LoadGaming(ThemeChoice theme, ContrastColors? contrast = null, CustomLook? look = null) => Load(theme, contrast, look, async (shell, _, window, Check) =>
    {
        GamingViewModel gaming = shell.Gaming;
        shell.SelectedPage = gaming;
        await Ui.Until(() => gaming.Rows.Count > 0);
        foreach (SessionRow row in gaming.Rows)
        {
            gaming.Current = row;
            await Check("gaming session " + row.Label);
        }

        GamingPage gamingPage = TableKeys.Descendants<GamingPage>(window).First();
        foreach (MetricGroup kind in Enum.GetValues<MetricGroup>())
        {
            gaming.Current = gaming.Rows.First(r => r.App == "OldQuest");
            gamingPage.ShowGroup(kind);
            await Check("gaming, group " + kind);
        }

        gaming.ToggleIntro();
        await Check("gaming, introduction");
        gaming.ToggleIntro();
        gaming.AskErase();
        await Check("gaming, erase");
        await gaming.StartAsync();
        await Check("gaming, recording");
        gaming.Discard();
        gaming.IsChoosing = true;
        await Check("gaming, choosing an app");
        gaming.IsChoosing = false;
        gaming.Current = gaming.Rows.First(r => r.Name == "New driver");
        gaming.ShowComparison();
        await Check("gaming, compare");
        gaming.Tab = GamingTab.Method;
        await Check("gaming, method");
        gaming.Tab = GamingTab.Sessions;
    });

    private static Task LoadEveryScreen(ThemeChoice theme, ContrastColors? contrast = null, CustomLook? look = null) => Load(theme, contrast, look, async (shell, services, _, Check) =>
    {
        foreach (PageViewModel page in shell.Pages.Append(shell.Settings))
        {
            shell.SelectedPage = page;
            await Check(page.Id);
        }

        ChangesViewModel changes = shell.Pages.OfType<ChangesViewModel>().Single();
        shell.SelectedPage = changes;
        await shell.Changes.RefreshAsync();
        changes.ShowStandout();
        await Check("changes, problem");
        changes.ShowRoutine = true;
        changes.Current = changes.Rows.First(r => r.Change?.Action is not null);
        await Check("changes, change");
        changes.Tab = ChangesTab.Sources;
        await Check("changes, sources");
        shell.SelectedPage = shell.Settings;
        shell.Settings.AskEraseSessions();
        shell.Settings.AskForget();
        await Check("settings, erase what was remembered");
        shell.SelectedPage = shell.Storage;
        await shell.Storage.StartScanAsync(@"C:\");
        await shell.Storage.FindDuplicatesAsync();
        foreach (StorageTab tab in Enum.GetValues<StorageTab>())
        {
            shell.Storage.Tab = tab;
            await Ui.Until(() => !shell.Storage.IsMeasuringCleanup);
            await Check("storage " + tab);
        }

        shell.Storage.Tab = StorageTab.Developer;
        shell.Storage.DeveloperView = DeveloperView.Repositories;
        await Ui.Until(() => shell.Storage.Repositories.Rows.Count > 0);
        shell.Storage.Repositories.Current = shell.Storage.Repositories.Rows[0];
        await Check("repositories");
        shell.Storage.DeveloperView = DeveloperView.Caches;
        await Ui.Until(() => shell.Storage.Caches.Rows.Count > 0);
        shell.Storage.Caches.Current = shell.Storage.Caches.Rows[0];
        await Check("package caches");
        shell.Storage.Tab = StorageTab.Cleanup;

        shell.Storage.Tab = StorageTab.Map;
        shell.Storage.Selection = [(@"C:\pagefile.sys", false, 1)];
        await Ui.Until(() => shell.Storage.SelectionNote.Length > 0);
        await Check("something that stays");
        shell.Storage.Selection = [(@"E:\presentation.pptx", false, 1), (Demo.DemoDisk.Profile + @"\Music", true, 1)];
        await shell.Storage.RecycleSelectionAsync();
        await Check("no recycle bin");
        shell.Dialog!.ReviewDeletion();
        await Ui.Until(() => shell.Dialog?.IsDeletion == true);
        await Check("deletion review");
        shell.Dialog!.Cancel();

        shell.Storage.Tab = StorageTab.Cleanup;
        shell.Storage.CleanupRows.First(r => r.CanRecycle).IsSelected = true;
        await shell.Storage.ReviewCleanupAsync();
        await Check("review");
        await shell.Dialog!.ConfirmAsync();
        await Check("done");
        shell.Dialog.Cancel();
        HistoryViewModel history = shell.Pages.OfType<HistoryViewModel>().Single();
        shell.SelectedPage = history;
        foreach (HistoryTab tab in Enum.GetValues<HistoryTab>())
        {
            history.Tab = tab;
            await Check("history " + tab);
        }

        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        shell.SelectedPage = apps;
        apps.Tab = AppsTab.Updates;
        await apps.CheckForUpdatesAsync();
        await Check("updates");
        apps.Tab = AppsTab.Find;
        await Check("find apps");
        apps.Find.Words = "note";
        await apps.Find.SearchAsync();
        apps.Find.Rows[0].IsChosen = true;
        apps.Find.Current = apps.Find.Rows[0];
        await Check("found apps, details on their way");
        await Ui.Until(() => apps.Find.Offer is not null);
        await Check("found apps");
        apps.Tab = AppsTab.Lists;
        await Check("app lists");
        Task open = apps.Lists.OpenAsync();
        await Check("opening a list");
        await open;
        apps.Lists.Current = apps.Lists.Rows[0];
        await Check("opened list");
        await apps.Lists.ChooseAppsAsync();
        apps.Lists.Current = apps.Lists.Rows[^1];
        await Check("new list");
        PreinstalledViewModel preinstalled = apps.Preinstalled;
        apps.Tab = AppsTab.Preinstalled;
        await preinstalled.ReloadAsync();
        preinstalled.Current = preinstalled.Offered[0];
        preinstalled.Offered[0].IsChosen = true;
        await Check("preinstalled apps");
        await preinstalled.ReviewAsync();
        await Check("removal review");
        await shell.Dialog!.ConfirmAsync();
        shell.Dialog.Cancel();
        await Ui.Until(() => preinstalled.Removed.Count == 1);
        preinstalled.List = PreinstalledList.LeftOut;
        await Check("preinstalled apps left out");
        preinstalled.List = PreinstalledList.Removed;
        preinstalled.CurrentRemoved = preinstalled.Removed[0];
        await Check("removed apps");
        WindowsSettingsViewModel settings = shell.WindowsSettings;
        foreach (string id in new[] { "taskbar-search", "explorer-extensions", "privacy-recent-items", "notifications-start-tips", "power-screen" })
        {
            settings.Open(id);
            await Ui.Until(() => settings.Current?.Id == id);
            await Check("setting " + id);
        }

        settings.Open("taskbar-alignment");
        settings.Current!.Options[1].IsChosen = true;
        await Check("chosen setting");
        await settings.ReviewAsync();
        await Check("settings review");
        shell.Dialog!.Cancel();

        ProfilesViewModel profiles = shell.Profiles;
        foreach (ProfileTab tab in profiles.Tabs)
        {
            profiles.Open(tab.Profile.Id);
            await profiles.ReloadAsync();
            await Check("profile " + tab.Name);
        }

        profiles.Open("work");
        await profiles.ReloadAsync();
        await profiles.ReviewAsync();
        await Check("profile review");
        await shell.Dialog!.ConfirmAsync();
        await Check("profile switched on");
        shell.Dialog.Cancel();
        services.WindowsSettings.Write(services.Settings.Find("taskbar-labels")!, 2);
        ((Demo.DemoSettings)services.WindowsSettings).Policies.Add("NoFolderOptions");
        await shell.ProfileOn.RefreshAsync();
        await Check("profile on");
        await profiles.EndAsync();
        await Check("profile end");
        await shell.Dialog!.ConfirmAsync();
        await Check("profile partly ended");
        shell.Dialog.Cancel();

        var network = (Demo.DemoConnection)services.Connection;
        shell.SelectedPage = shell.Connection;
        foreach (Demo.DemoNetwork state in Enum.GetValues<Demo.DemoNetwork>())
        {
            network.Network = state;
            await shell.Connection.ReloadAsync();
            await shell.Connection.TestAsync();
            await Check("connection " + state);
        }

        network.Network = Demo.DemoNetwork.Fine;
        await shell.Connection.ReloadAsync();
        network.Wait = TimeSpan.FromMinutes(1);
        Task test = shell.Connection.TestAsync();
        await Ui.Until(() => shell.Connection.Stations.Any(s => s.State == "Testing"));
        await Check("connection, testing");
        shell.Connection.Stop();
        await test;
        shell.SelectedPage = shell.Maintenance;
        shell.Maintenance.List = DriverList.All;
        await Check("all drivers");
        shell.Maintenance.Tab = MaintenanceTab.SystemFiles;
        await Check("system files");

        shell.SelectedPage = shell.Pages[0];
        ((OverviewViewModel)shell.Pages[0]).Findings[0].IsOpen = true;
        shell.Explain.Open("memory");
        shell.Search.Open();
        await Check("overlays");
    });

    private static Task Load(ThemeChoice theme, ContrastColors? contrast, CustomLook? look, Func<ShellViewModel, Services.AppServices, MainWindow, Func<string, Task>, Task> walk) => Ui.WithDemo(async (shell, services) =>
    {
        var errors = new Collector();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(errors);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
        var window = new MainWindow { DataContext = shell, Left = -4000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
        ((App)Application.Current).ApplyTheme(theme, contrast, look);
        window.Show();
        var unnamed = new List<string>();
        var faint = new List<string>();
        async Task Check(string screen)
        {
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            unnamed.AddRange(Unnamed(window).Select(u => screen + ": " + u));
            faint.AddRange(Faint(window, Colors.Magenta).Select(f => screen + ": " + f));
        }

        try
        {
            await walk(shell, services, window, Check);
        }
        finally
        {
            window.Close();
            PresentationTraceSources.DataBindingSource.Listeners.Remove(errors);
        }

        Assert.Empty(errors.Messages);
        Assert.Empty(unnamed.Distinct());
        Assert.Empty(faint.Distinct());
    });

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public Task Text_has_enough_contrast_on_every_background_it_sits_on(string theme) => Ui.Run(() =>
    {
        var colours = new ResourceDictionary { Source = new Uri($"/SystemLens;component/Theme/{theme}.xaml", UriKind.Relative) };
        Color Of(string key) => ((SolidColorBrush)colours[key]).Color;
        foreach (string back in new[] { "Window", "Surface", "Raised", "Note", "Hover", "AccentSoft" })
        {
            foreach (string text in new[] { "Ink", "InkMuted", "InkFaint", "AccentInk", "Attention", "Opportunity" })
            {
                double ratio = Contrast(Of(text), Of(back));
                double needed = back is "Hover" or "AccentSoft" && text is ("InkFaint" or "Opportunity") ? 3 : 4.5;
                Assert.True(ratio >= needed, $"{text} on {back} is {ratio:0.00}");
            }
        }

        Assert.True(Contrast(Of("OnAccent"), Of("Accent")) >= 4.5);
        Assert.True(Contrast(Of("OnAttention"), Of("Attention")) >= 4.5);
        Assert.True(Contrast(Of("Measure"), Of("Track")) >= 3);
        Assert.All(new[] { "ControlLine", "Accent", "Measure", "Done" }, mark => Assert.True(Contrast(Of(mark), Of("Surface")) >= 3, mark));

        // The neutral colours have no tint, and nothing but the small mark for "Done" is green.
        Assert.All(new[] { "Window", "Surface", "Raised", "Note", "Hover", "Line", "ButtonLine", "ControlLine", "Ink", "InkMuted", "InkFaint", "Measure" }, grey =>
        {
            Color c = Of(grey);
            Assert.True(Math.Abs(c.R - c.G) <= 2 && c.B >= c.G && c.B - c.G <= 9, grey);
        });
        foreach (string key in colours.Keys.Cast<string>().Where(k => k != "Done" && colours[k] is SolidColorBrush))
        {
            Color c = Of(key);
            Assert.False(c.G > c.R + 10 && c.G > c.B + 10, key + " is green");
        }

        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("aquatic")]
    [InlineData("desert")]
    [InlineData("dusk")]
    [InlineData("night-sky")]
    public Task A_contrast_theme_of_Windows_replaces_every_colour_but_the_file_kinds(string name) => Ui.Run(() =>
    {
        ContrastColors chosen = ContrastColors.Known[name];
        var app = (App)Application.Current;
        app.ApplyTheme(chosen.IsDark ? ThemeChoice.Light : ThemeChoice.Dark, chosen); // It comes before the choice in the settings.
        try
        {
            static Color Of(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color;
            string[] backs = ["Window", "Surface", "Raised", "Note", "Hover", "AccentSoft"];
            Assert.All(backs, back => Assert.All(new[] { "Ink", "InkMuted", "InkFaint", "Attention", "Opportunity", "Done", "Line", "ButtonLine", "ControlLine", "Measure" }, text => Assert.True(Contrast(Of(text), Of(back)) >= 7, text + " on " + back)));
            Assert.All(backs, back => Assert.True(Contrast(Of("AccentInk"), Of(back)) >= 4.5, $"AccentInk on {back} is {Contrast(Of("AccentInk"), Of(back)):0.00}"));
            Assert.True(Contrast(Of("OnAccent"), Of("Accent")) >= 4.5);
            Assert.True(Contrast(Of("OnAttention"), Of("Attention")) >= 7);
            Assert.True(Contrast(Of("SelectedLine"), Of("AccentSoft")) >= 3);

            Assert.True(Contrast(Of("Measure"), Of("Track")) >= 3); // A bar shows where it ends.

            // Every colour of SystemLens' own themes is replaced, also one that somebody adds later.
            Color[] allowed = [chosen.Window, chosen.Text, chosen.Highlight, chosen.OnHighlight, chosen.Link, Of("Hover"), Of("Track")];
            Assert.All(allowed[^2..], c => Assert.True(c != ((SolidColorBrush)new ResourceDictionary { Source = new Uri("/SystemLens;component/Theme/Dark.xaml", UriKind.Relative) }["Track"]).Color));
            ResourceDictionary theme = app.Resources.MergedDictionaries[0];
            Assert.All(theme.Keys.Cast<string>().Where(k => theme[k] is SolidColorBrush && k != "Scrim" && !k.StartsWith("Kind.", StringComparison.Ordinal)), k => Assert.Contains(Of(k), allowed));
        }
        finally
        {
            app.ApplyTheme(ThemeChoice.Light, null);
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task The_chosen_fonts_are_used_and_keep_digits_in_line() => Ui.Run(() =>
    {
        static GlyphTypeface Glyphs(string key, FontWeight weight)
        {
            var family = (FontFamily)Application.Current.FindResource(key);
            Assert.True(new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal).TryGetGlyphTypeface(out GlyphTypeface glyphs), key);
            return glyphs;
        }

        Assert.All(new[] { FontWeights.Normal, FontWeights.SemiBold }, w =>
        {
            GlyphTypeface glyphs = Glyphs("TextFont", w);
            Assert.StartsWith("Segoe UI", glyphs.Win32FamilyNames.Values.First());
            Assert.Equal(w, glyphs.Weight);
        });
        Assert.StartsWith("Geist Mono", Glyphs("CodeFont", FontWeights.Normal).Win32FamilyNames.Values.First());
        Assert.True(Controls.AppFont.Text.TryGetGlyphTypeface(out GlyphTypeface drawn));
        Assert.StartsWith("Segoe UI", drawn.Win32FamilyNames.Values.First());

        static double Width(string style, string text)
        {
            var block = new TextBlock { Text = text, Style = (Style)Application.Current.FindResource(style), FontFamily = (FontFamily)Application.Current.FindResource("TextFont") };
            block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return block.DesiredSize.Width;
        }

        Assert.All(new[] { "Reading", "CellNumber" }, style => Assert.Equal(Width(style, "1111"), Width(style, "8048"), 0.01));
        return Task.CompletedTask;
    });

    [Fact]
    public void Every_term_in_the_interface_has_an_explanation()
    {
        KnowledgeBase knowledge = KnowledgeBase.Load();
        string[] files = System.IO.Directory.GetFiles(ViewsFolder, "*.xaml");
        string[] ids = [.. files.SelectMany(f => TermPattern().Matches(System.IO.File.ReadAllText(f))).Select(m => m.Groups[1].Value)];
        Assert.NotEmpty(ids);
        Assert.All(ids, id => Assert.NotNull(knowledge.Find(id)));
    }

    [GeneratedRegex("StaticResource Term}\"[^>]*?CommandParameter=\"([a-z-]+)\"")]
    private static partial Regex TermPattern();

    /// <summary>Set by the project file, because release builds hide real source paths.</summary>
    private static string ViewsFolder => typeof(ScreenTests).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
        .Cast<System.Reflection.AssemblyMetadataAttribute>().Single(a => a.Key == "ViewsFolder").Value!;

    /// <summary>Controls a screen reader would announce without saying what they are.</summary>
    private static IEnumerable<string> Unnamed(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { IsVisible: false })
            {
                continue;
            }

            bool part = child is FrameworkElement { TemplatedParent: ScrollBar or DataGrid or DataGridColumnHeader or Expander };
            if (child is not DataGridColumnHeader { Column: null } && child is ButtonBase or TextBox or DataGrid or DataGridRow or ListBox or ListBoxItem or ScrollViewer { Focusable: true, TemplatedParent: null } && !part && UIElementAutomationPeer.CreatePeerForElement((UIElement)child) is { } peer && peer.GetName() is var name && (name.Length == 0 || TypeName().IsMatch(name)))
            {
                yield return child.GetType().Name + " " + ((FrameworkElement)child).DataContext?.GetType().Name;
            }

            foreach (string inner in Unnamed(child))
            {
                yield return inner;
            }
        }
    }

    /// <summary>What a row is called when nobody gave it a name: its type, or everything in its record.</summary>
    [GeneratedRegex(@"SystemLens\.(App|Core)\.|System\.[A-Z]|ViewModel| \{ ")]
    private static partial Regex TypeName();

    /// <summary>Text that is hard to read against the background it was really drawn on. Disabled text is exempt.</summary>
    private static IEnumerable<string> Faint(DependencyObject parent, Color behind)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { IsVisible: false } or UIElement { IsEnabled: false })
            {
                continue;
            }

            Brush? fill = child switch { Border b => b.Background, Panel p => p.Background, _ => null };
            Color here = fill is SolidColorBrush { Color: { A: 255 } solid } ? solid : behind;
            if (child is TextBlock { Text.Length: > 0, Foreground: SolidColorBrush ink } text && Contrast(ink.Color, here) < 3)
            {
                yield return $"\"{text.Text}\" {ink.Color} on {here}";
            }

            foreach (string inner in Faint(child, here))
            {
                yield return inner;
            }
        }
    }

    private static double Contrast(Color a, Color b)
    {
        static double Light(Color c)
        {
            static double Channel(byte v) => v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow(((v / 255.0) + 0.055) / 1.055, 2.4);
            return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
        }

        (double x, double y) = (Light(a), Light(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private sealed class Collector : TraceListener
    {
        public List<string> Messages { get; } = [];

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message) => Messages.Add(message ?? "");
    }
}
