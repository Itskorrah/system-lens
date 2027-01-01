using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SystemLens.App.Controls;
using SystemLens.App.Services;
using SystemLens.App.Theme;
using SystemLens.App.ViewModels;
using SystemLens.Core.Actions;
using SystemLens.Core.Settings;

namespace SystemLens.App.Views;

/// <summary>
/// Draws each screen to a PNG for design review and documentation. Only the --capture argument starts it.
/// Followed by light, dark, custom, small, large, highdpi or contrast it draws only those pictures, so that several copies can share the work.
/// A word after a colon, as in small:find, draws only the pictures with that word in their name.
/// The word page with the id of a page, as in page:security, draws only that page and its states, in a few looks and sizes. It takes seconds.
/// The window is placed off screen, so what is captured never includes anything else on the desktop.
/// </summary>
internal static class Capture
{
    public static async Task RunAsync(MainWindow window, ShellViewModel shell, AppServices services, string folder, string? only)
    {
        string part = "", word = only?.Split(':', 2).ElementAtOrDefault(1) ?? "";
        only = only?.Split(':', 2)[0];
        Directory.CreateDirectory(folder);
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -4000;
        window.Show();
        if (!services.IsDemo)
        {
            services.Monitor.Start();
        }

        await shell.State.RefreshAsync();
        await Task.Delay(services.IsDemo ? 200 : 6000);

        if (only == "page")
        {
            await ShootPage(window, shell, services.IsDemo, folder, word);
            return;
        }

        StorageViewModel storage = shell.Storage;
        string root = services.IsDemo ? @"C:\" : Path.GetDirectoryName(Environment.ProcessPath)!;
        async Task Shoot(string name, double width, double height, double scale = 1)
        {
            if ((only is not null && only != part) || !name.Contains(word, StringComparison.Ordinal))
            {
                return;
            }

            await Settle(window);
            Save(window.Root, Path.Combine(folder, name + ".png"), width, height, scale);
        }

        async Task ShootDeveloper(string before, string after, double width, double height, double scale)
        {
            storage.Tab = StorageTab.Developer;
            foreach (DeveloperView view in new[] { DeveloperView.Repositories, DeveloperView.Caches })
            {
                storage.DeveloperView = view;
                while (storage.Repositories.IsReading || storage.Caches.IsReading)
                {
                    await Task.Delay(50);
                }

                storage.Repositories.Current = view == DeveloperView.Repositories ? storage.Repositories.Rows.FirstOrDefault(r => r.Name == "shop-app") : null;
                storage.Caches.Current = view == DeveloperView.Caches ? storage.Caches.Rows.FirstOrDefault(r => r.Projects > 1) : null;
                await Shoot($"{before}developer-{view.ToString().ToLowerInvariant()}{after}", width, height, scale);
            }

            storage.DeveloperView = DeveloperView.Folders;
        }

        static async Task Until(Func<bool> condition)
        {
            while (!condition())
            {
                await Task.Delay(20);
            }
        }

        async Task ShootDeletion(string before, string after, double width, double height, double scale)
        {
            StorageViewModel storage = shell.Storage;
            storage.Selection = [(@"C:\Windows", true, 24L << 30)];
            await Until(() => storage.SelectionNote.Length > 0);
            await Shoot(before + "selection-stays" + after, width, height, scale);
            storage.Selection = [(@"E:\Trip photos", true, 3L << 30), (@"E:\presentation.pptx", false, 38L << 20)];
            await storage.RecycleSelectionAsync();
            await Shoot(before + "delete-offer" + after, width, height, scale);
            PlanDialogViewModel offer = shell.Dialog!;
            offer.ReviewDeletion();
            await Until(() => shell.Dialog is not null && shell.Dialog != offer);
            await Shoot(before + "delete-review" + after, width, height, scale);
            shell.Dialog!.Cancel();
            storage.Selection = [];
        }

        async Task ShootTasks(string before, string after, double width, double height, double scale)
        {
            ActivityViewModel page = shell.Pages.OfType<ActivityViewModel>().Single();
            (page.Tab, page.Kind, page.Filter) = (ActivityTab.Processes, ProcessKind.All, "");
            shell.SelectedPage = page;
            await Until(() => page.Rows.Any(r => r.Name == "Photo Studio"));
            page.Selected = page.Rows.Single(r => r.Name == "Photo Studio");
            await Shoot(before + "task-selected" + after, width, height, scale);
            page.ShowDetails();
            await shell.Details!.Loading;
            await Shoot(before + "task-details" + after, width, height, scale);
            shell.Details.Close();
            shell.Settings.AsksBeforeEnding = true;
            await page.EndAsync();
            await Shoot(before + "task-question" + after, width, height, scale);
            shell.Confirm!.Accept();
            await Until(() => page.Outcome is not null);
            await Shoot(before + "task-still-open" + after, width, height, scale);
            page.Selected = page.Rows.Single(r => r.Key == "MsMpEng.exe");
            await page.EndAsync();
            shell.Confirm!.Accept();
            await Until(() => page.Outcome is not null);
            await Shoot(before + "task-needs-rights" + after, width, height, scale);
            page.Selected = page.Rows.Single(r => r.Key == "SearchIndexer.exe");
            await page.EndAsync();
            await Shoot(before + "task-question-windows" + after, width, height, scale);
            shell.Confirm!.Cancel();
            page.Rights.Offer();
            await Shoot(before + "rights-offer" + after, width, height, scale);
            shell.Confirm!.Cancel();
            if (scale == 1 && (only is null || only == part)) // Every part walks through here, and only one may write the file.
            {
                ActivityPage view = Under<ActivityPage>(window).First();
                ContextMenu menu = view.Menu;
                (menu.PlacementTarget, menu.IsOpen) = (view.MoreButton, true);
                await Settle(window);
                var picture = new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth), (int)Math.Ceiling(menu.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                picture.Render(menu);
                menu.IsOpen = false;
                var file = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
                using FileStream stream = File.Create(Path.Combine(folder, before + "task-menu" + after + ".png"));
                file.Save(stream);
            }

            page.Selected = null;
            page.Tab = ActivityTab.Performance;
            await Until(() => page.Performance.Parts.Count > 0);
            foreach (PerformancePart part in page.Performance.Parts.Where(p => scale == 1 || p.Id is "processor" or "drive0").ToList())
            {
                page.Performance.Selected = part;
                await Shoot(before + "performance-" + new string([.. part.Id.Where(char.IsLetterOrDigit)]) + after, width, height, scale);
            }

            page.Tab = ActivityTab.Services;
            await page.Services.ReadAsync();
            await Shoot(before + "services" + after, width, height, scale);
            await page.Services.FindAsync("Audiosrv");
            await Shoot(before + "service-selected" + after, width, height, scale);
            await page.Services.FindAsync("mpssvc");
            await Shoot(before + "service-kept" + after, width, height, scale);
            await page.Services.FindAsync("AudioEndpointBuilder");
            page.Services.Restart();
            await Shoot(before + "service-review" + after, width, height, scale);
            shell.Dialog!.Cancel();
            page.Services.Selected = null;
            page.Tab = ActivityTab.Apps;
            await Shoot(before + "app-history" + after, width, height, scale);
            page.Tab = ActivityTab.Users;
            await page.Users.ReadAsync();
            await Shoot(before + "users" + after, width, height, scale);
            page.Tab = ActivityTab.Processes;
            page.Selected = page.Rows.Single(r => r.Name == "Photo Studio");
            page.Tune();
            await shell.Tune!.Loading;
            shell.Tune.IsEfficient = true;
            await Shoot(before + "tune" + after, width, height, scale);
            await shell.Tune.ReviewAsync();
            await Shoot(before + "tune-review" + after, width, height, scale);
            shell.Dialog!.Cancel();
            page.Selected = null;
            page.Tab = ActivityTab.Processes;
        }

        async Task ShootAccount(string before, string after, double width, double height, double scale)
        {
            shell.SetAccount(new("Admin", "Alex"));
            storage.Selection = [(Demo.DemoDisk.Profile + @"\Videos\Edits", true, 63L << 30)];
            await storage.RecycleSelectionAsync();
            await Shoot(before + "account-review" + after, width, height, scale);
            shell.Dialog!.Cancel();
            storage.Selection = [];
            shell.SelectedPage = shell.Pages.Single(p => p.Id == "startup");
            await Shoot(before + "account" + after, width, height, scale);
            shell.SelectedPage = storage;
            shell.SetAccount(null);
        }

        async Task ShootPreinstalled(AppsViewModel apps, string before, string after, double width, double height, double scale)
        {
            PreinstalledViewModel view = apps.Preinstalled;
            shell.SelectedPage = apps;
            apps.Tab = AppsTab.Preinstalled;
            view.List = PreinstalledList.Offered;
            await view.ReloadAsync();
            view.Current = null;
            await Shoot(before + "preinstalled-start" + after, width, height, scale);
            view.Current = view.Offered.FirstOrDefault(r => r.Name == "Sticky Notes");
            foreach (PreinstalledRow row in view.Offered)
            {
                row.IsChosen = row.Name is "News" or "Sticky Notes" or "TikTok";
            }

            await Shoot(before + "preinstalled" + after, width, height, scale);
            await view.ReviewAsync();
            await Shoot(before + "preinstalled-review" + after, width, height, scale);
            await shell.Dialog!.ConfirmAsync();
            await Shoot(before + "preinstalled-done" + after, width, height, scale);
            await shell.Dialog.UndoAsync();
            await Shoot(before + "preinstalled-undone" + after, width, height, scale);
            shell.Dialog.Cancel();
            await view.ReloadAsync();
            view.List = PreinstalledList.LeftOut;
            await Shoot(before + "preinstalled-leftout" + after, width, height, scale);
            view.List = PreinstalledList.Removed;
            view.CurrentRemoved = view.Removed[0];
            await Shoot(before + "preinstalled-removed" + after, width, height, scale);
            view.PutBack();
            await Shoot(before + "preinstalled-putback" + after, width, height, scale);
            shell.Dialog.Cancel();
        }

        async Task ShootSettings(string before, string after, double width, double height, double scale)
        {
            WindowsSettingsViewModel view = shell.WindowsSettings;
            shell.SelectedPage = view;
            await view.ReloadAsync();
            foreach (SettingGroup group in Enum.GetValues<SettingGroup>())
            {
                view.Group = group;
                await Shoot(before + "settings-" + group.ToString().ToLowerInvariant() + after, width, height, scale);
            }

            void Choose(string id, int data)
            {
                view.Open(id);
                view.Current!.Chosen = view.Current.State.Setting.Choice(data);
            }

            foreach (string id in new[] { "tweak-diagnostics", "tweak-service-search", "input-pointer" })
            {
                view.Open(id);
                await Shoot(before + "settings-" + id + after, width, height, scale);
            }

            view.Open("notifications-start-tips");
            await Shoot(before + "settings-managed" + after, width, height, scale);
            Choose("privacy-online-speech", 0);
            Choose("privacy-recent-items", 0);
            Choose("explorer-extensions", 0);
            Choose("taskbar-labels", 1);
            await Shoot(before + "settings-chosen" + after, width, height, scale);
            await view.ReviewAsync();
            await Shoot(before + "settings-review" + after, width, height, scale);
            await shell.Dialog!.ConfirmAsync();
            await Shoot(before + "settings-done" + after, width, height, scale);
            await shell.Dialog.UndoAsync();
            await Shoot(before + "settings-undone" + after, width, height, scale);
            shell.Dialog.Cancel();
            await view.ReloadAsync();
            foreach (SettingRow row in Enum.GetValues<SettingGroup>().SelectMany(g => { view.Group = g; return view.Rows; }))
            {
                row.Chosen = null;
            }

            view.Group = SettingGroup.Taskbar;
        }

        async Task ShootProfiles(string before, string after, double width, double height, double scale)
        {
            ProfilesViewModel view = shell.Profiles;
            var windows = (Demo.DemoSettings)services.WindowsSettings;
            async Task Choose(string id)
            {
                view.Open(id);
                await shell.ProfileOn.RefreshAsync();
                await view.ReloadAsync();
            }

            async Task Confirm()
            {
                await shell.Dialog!.ConfirmAsync();
            }

            foreach (ProfileTab tab in view.Tabs)
            {
                await Choose(tab.Profile.Id);
                await Shoot(before + "profiles-" + tab.Profile.Id + after, width, height, scale);
            }

            await Choose("work");
            await view.ReviewAsync();
            await Shoot(before + "profiles-review" + after, width, height, scale);
            await Confirm();
            await Shoot(before + "profiles-done" + after, width, height, scale);
            shell.Dialog!.Cancel();
            await Choose("work");
            await Shoot(before + "profiles-on" + after, width, height, scale);
            windows.Write(services.Settings.Find("taskbar-labels")!, 2);
            await Choose("work");
            await Shoot(before + "profiles-newer" + after, width, height, scale);
            await Choose("battery");
            await Shoot(before + "profiles-other" + after, width, height, scale);
            await view.ReviewAsync();
            await Shoot(before + "profiles-switch" + after, width, height, scale);
            await Confirm();
            await Shoot(before + "profiles-switched" + after, width, height, scale);
            shell.Dialog!.Cancel();
            await Choose("battery");
            await view.EndAsync();
            await Confirm();
            shell.Dialog!.Cancel();
            await Choose("work");
            await view.ReviewAsync();
            await Confirm();
            shell.Dialog!.Cancel();
            windows.Policies.Add("NoFolderOptions");
            await Choose("work");
            await view.EndAsync();
            await Shoot(before + "profiles-end" + after, width, height, scale);
            await Confirm();
            await Shoot(before + "profiles-ended" + after, width, height, scale);
            shell.Dialog!.Cancel();
            await Choose("work");
            await Shoot(before + "profiles-partly" + after, width, height, scale);
            windows.Policies.Remove("NoFolderOptions");
            await view.EndAsync();
            await Confirm();
            shell.Dialog!.Cancel();
            windows.Clear(services.Settings.Find("taskbar-labels")!, []);
            await Choose("gaming");
        }

        async Task ShootChanges(string before, string after, double width, double height, double scale)
        {
            ChangesViewModel view = shell.Pages.OfType<ChangesViewModel>().Single();
            shell.SelectedPage = view;
            await shell.Changes.RefreshAsync();
            view.Filter = TimelineFilter.All;
            view.Current = null;
            view.SelectedDay = null;
            await Shoot(before + "changes-start" + after, width, height, scale);
            view.ShowStandout();
            await Shoot(before + "changes-problem" + after, width, height, scale);
            view.Current = view.Rows.FirstOrDefault(r => r.Change?.Parts.Count > 0);
            await Shoot(before + "changes-change" + after, width, height, scale);
            view.Filter = TimelineFilter.Problems;
            view.Current = view.Rows.FirstOrDefault(r => r.Problem?.Kind == Core.Changes.ProblemKind.Slow);
            await Shoot(before + "changes-slow" + after, width, height, scale);
            view.Filter = TimelineFilter.All;
            view.Current = null;
            view.Tab = ChangesTab.Sources;
            await Shoot(before + "changes-sources" + after, width, height, scale);
            view.Tab = ChangesTab.Timeline;
        }

        async Task ShootConnection(string before, string after, double width, double height, double scale)
        {
            ConnectionViewModel view = shell.Connection;
            var network = (Demo.DemoConnection)services.Connection;
            shell.SelectedPage = view;
            foreach (Demo.DemoNetwork state in Enum.GetValues<Demo.DemoNetwork>())
            {
                network.Network = state;
                await view.ReloadAsync();
                await view.TestAsync();
                await Shoot(before + "connection-" + state.ToString().ToLowerInvariant() + after, width, height, scale);
            }

            network.Network = Demo.DemoNetwork.WeakWiFi;
            await view.ReloadAsync();
            network.Wait = TimeSpan.FromMinutes(1);
            Task test = view.TestAsync();
            while (view.Stations.All(s => s.State != "Testing"))
            {
                await Task.Delay(20);
            }

            await Shoot(before + "connection-testing" + after, width, height, scale);
            view.Stop();
            await test;
            network.Wait = TimeSpan.Zero;
            MaintenanceViewModel maintenance = shell.Maintenance;
            shell.SelectedPage = maintenance;
            maintenance.List = DriverList.All;
            await Shoot(before + "maintenance-all" + after, width, height, scale);
            maintenance.List = DriverList.Makers;
            maintenance.Tab = MaintenanceTab.SystemFiles;
            await Shoot(before + "maintenance-files" + after, width, height, scale);
            maintenance.Tab = MaintenanceTab.Fixes;
            await Shoot(before + "tools-fixes" + after, width, height, scale);
            maintenance.Fixes.Review(Core.Repair.RepairKind.WindowsUpdate);
            await Shoot(before + "tools-fixes-review" + after, width, height, scale);
            shell.Dialog = null;
            maintenance.Tab = MaintenanceTab.Features;
            await maintenance.Features.ReadAsync();
            await Shoot(before + "tools-features" + after, width, height, scale);
            maintenance.Tab = MaintenanceTab.Drivers;
            shell.SelectedPage = view;
            view.Tab = ConnectionTab.NameServers;
            await view.Names.ReadAsync();
            view.Names.Choice = view.Names.Choices.Single(c => c.Id == "quad9");
            await Shoot(before + "tools-dns" + after, width, height, scale);
            view.Tab = ConnectionTab.Test;
        }

        async Task ShootGaming(string before, string after, double width, double height, double scale)
        {
            GamingViewModel view = shell.Gaming;
            shell.SelectedPage = view;
            await Settle(window);
            while (view.Rows.Count == 0)
            {
                await Task.Delay(20);
            }

            view.Auto.Toggle();
            await Shoot(before + "gaming-switch-on" + after, width, height, scale);
            ((PlanDialogViewModel)shell.Dialog!).CancelCommand.Execute(null);
            view.Tab = GamingTab.Sessions;
            foreach (string name in new[] { "New driver", "Vertical sync on" })
            {
                view.Current = view.Rows.First(r => r.Name == name);
                await Shoot(before + "gaming-" + name.Split(' ')[0].ToLowerInvariant() + after, width, height, scale);
            }

            GamingPage page = TableKeys.Descendants<GamingPage>(window).First();
            view.Current = view.Rows.Where(r => r.Game == "Star Courier").OrderBy(r => r.SortedAt).First(r => r.AverageValue > 90);
            page.ShowUsual(true);
            await Shoot(before + "gaming-usual" + after, width, height, scale);
            page.ShowUsual(false);
            foreach (Core.Gaming.MetricGroup kind in after.Length > 0 ? Enum.GetValues<Core.Gaming.MetricGroup>() : [Core.Gaming.MetricGroup.Frames, Core.Gaming.MetricGroup.Graphics])
            {
                view.Current = view.Rows.First(r => kind == Core.Gaming.MetricGroup.Stutters ? r.App == "OldQuest" : r.Name == "New driver");
                page.ShowGroup(kind);
                await Shoot(before + "gaming-group-" + kind.ToString().ToLowerInvariant() + after, width, height, scale);
            }

            view.Current = view.Rows.First(r => r.App == "OldQuest");
            page.ShowMeanwhile();
            await Shoot(before + "gaming-meanwhile" + after, width, height, scale);
            view.ToggleIntro();
            await Shoot(before + "gaming-intro" + after, width, height, scale);
            view.ToggleIntro();
            view.Current = view.Rows.First(r => r.App == "OldQuest");
            view.AskErase();
            await Shoot(before + "gaming-processor" + after, width, height, scale);
            view.Current = view.Rows.First(r => r.Session.Frames is null && !r.Session.IsPlayTimeOnly);
            await Shoot(before + "gaming-missing" + after, width, height, scale);
            view.Current = view.Rows.First(r => r.Session.IsPlayTimeOnly);
            await Shoot(before + "gaming-timeonly" + after, width, height, scale);
            view.Current = view.Rows.First(r => !r.Session.IsPlayTimeOnly && !r.Session.HasSeconds);
            await Shoot(before + "gaming-reduced" + after, width, height, scale);
            view.Tab = GamingTab.Games;
            while (view.Games.Count == 0)
            {
                await Task.Delay(20);
            }

            view.CurrentGame = view.Games.First(g => g.AntiCheat is not null);
            await Shoot(before + "gaming-games" + after, width, height, scale);
            view.First = view.Rows.First(r => r.Name == "Old driver");
            view.Second = view.Rows.First(r => r.Name == "New driver");
            view.Tab = GamingTab.Compare;
            await Shoot(before + "gaming-better" + after, width, height, scale);
            view.First = view.Second;
            view.Second = view.Rows.First(r => r.Name == "Fine textures");
            await Shoot(before + "gaming-same" + after, width, height, scale);
            view.Second = view.Rows.First(r => r.App == "OldQuest");
            await Shoot(before + "gaming-sidebyside" + after, width, height, scale);
            view.Trend.Way = CompareWay.Time;
            await Shoot(before + "gaming-time" + after, width, height, scale);
            view.Trend.Way = CompareWay.Change;
            view.Trend.Change = view.Trend.Changes.First(c => c.Change.Kind == Core.Gaming.GameChangeKind.Driver);
            await Shoot(before + "gaming-change" + after, width, height, scale);
            view.Trend.Way = CompareWay.Runs;
            await Shoot(before + "gaming-runs" + after, width, height, scale);
            view.Trend.What = "new driver";
            view.Trend.BeginRuns();
            Core.Gaming.GameSession[] runs = [.. view.Trend.Of("Star Courier").Where(s => s.CountedSeconds is > 240 and < 450 && s.Name.Length == 0).OrderBy(s => s.StartedAt)];
            await Shoot(before + "gaming-runs-first" + after, width, height, scale);
            view.Trend.Offer(runs[0]);
            view.Trend.Offer(runs[1]);
            view.Trend.Offer(runs[2]);
            await Shoot(before + "gaming-runs-change" + after, width, height, scale);
            view.Trend.ChangeMade();
            foreach (Core.Gaming.GameSession run in runs.Where(r => r.Context!.DriverVersion != runs[0].Context!.DriverVersion).Take(3))
            {
                view.Trend.Offer(run);
            }

            await Shoot(before + "gaming-runs-done" + after, width, height, scale);
            view.Trend.EndRuns();
            view.Trend.Way = CompareWay.Pair;
            view.Tab = GamingTab.Method;
            await Shoot(before + "gaming-method" + after, width, height, scale);
            view.Tab = GamingTab.Sessions;
            var recorder = (Demo.DemoGameRecorder)services.GameRecorder;
            recorder.Access = new Core.Gaming.FrameAccess(false, SystemLens.Windows.Gaming.FrameTrace.NeedsRight);
            shell.SelectedPage = shell.Settings;
            shell.SelectedPage = view;
            await Shoot(before + "gaming-refused" + after, width, height, scale);
            view.Tab = GamingTab.Games;
            page.ShowAccess();
            await Shoot(before + "gaming-games-refused" + after, width, height, scale);
            page.ShowAccess();
            view.Tab = GamingTab.Sessions;
            recorder.Access = new Core.Gaming.FrameAccess(true);
            shell.SelectedPage = shell.Settings;
            shell.SelectedPage = view;
            await view.StartAsync();
            await Task.Delay(700);
            await Shoot(before + "gaming-recording" + after, width, height, scale);
            view.Discard();
        }

        async Task ShootCustom()
        {
            LookViewModel look = shell.Settings.Look;
            shell.Settings.Theme = ThemeChoice.Custom;
            foreach ((string name, string codes) in new[] { ("cream", "#C85A1E #FBF4E4 #3B2A1E 125"), ("night", "#14858A #0E1726 #CFE0F5 100"), ("faint", "#8E8A80 #FBF4E4 #A89F8C 100"), ("large", "#606ACC #FFFFFF #1A1A1D 150") })
            {
                CustomLook chosen = CustomLook.Read(codes)!;
                (look.Part, look.Code) = (LookPart.Accent, CustomLook.Code(chosen.Accent));
                (look.Part, look.Code) = (LookPart.Background, CustomLook.Code(chosen.Background));
                (look.Part, look.Code) = (LookPart.Text, CustomLook.Code(chosen.Text));
                look.TextSize = look.TextSizes.Single(s => s.Percent == chosen.TextSize);
                foreach (string id in new[] { "settings", "overview", "activity", "storage", "windows-settings", "gaming" })
                {
                    shell.SelectedPage = shell.Pages.Append(shell.Settings).Single(p => p.Id == id);
                    await Task.Delay(120);
                    await Shoot($"custom-{name}-{id}", 1280, 820);
                }
            }

            shell.SelectedPage = shell.Settings;
            await Shoot("custom-large-smallest-settings", 1230, 840); // The smallest window at this text size.
            look.TextSize = look.TextSizes.Single(s => s.Percent == 100);
            await Shoot("custom-small-settings", 820, 560);
            shell.Settings.Theme = ThemeChoice.Light;
        }

        foreach (ThemeChoice theme in new[] { ThemeChoice.Light, ThemeChoice.Dark }.Where(t => t == ThemeChoice.Light ? only != "dark" : only is null or "dark"))
        {
            part = theme.ToString().ToLowerInvariant();
            string suffix = theme == ThemeChoice.Light ? "-light" : "-dark";
            ((App)Application.Current).ApplyTheme(theme, null);
            foreach (PageViewModel page in shell.Pages.Append(shell.Settings))
            {
                shell.SelectedPage = page;
                await Task.Delay(120);
                await Shoot(page.Id + suffix, 1280, 820);
                if (services.IsDemo)
                {
                    await page.WalkAsync(name => Shoot(page.Id + "-" + name + suffix, 1280, 820));
                }
            }

            if (storage.Phase == StoragePhase.Choose)
            {
                await storage.StartScanAsync(root);
            }

            await ShootChanges("", suffix, 1280, 820, 1);
            if (services.IsDemo)
            {
                await ShootGaming("", suffix, 1280, 820, 1);
                await ShootConnection("", suffix, 1280, 820, 1);
            }

            shell.SelectedPage = storage;
            foreach (StorageTab tab in Enum.GetValues<StorageTab>())
            {
                storage.Tab = tab;
                if (tab == StorageTab.Duplicates && storage.Duplicates.Count == 0)
                {
                    await storage.FindDuplicatesAsync();
                }

                while (storage.IsMeasuringCleanup)
                {
                    await Task.Delay(50);
                }

                if (tab == StorageTab.Developer)
                {
                    storage.DeveloperSelection = [.. storage.DeveloperRows.Where(r => r.Item.CanBeMadeAgain).Take(1)];
                }

                await Shoot("storage-" + tab.ToString().ToLowerInvariant() + suffix, 1280, 820);
            }

            await ShootDeveloper("storage-", suffix, 1280, 820, 1);
            storage.Tab = StorageTab.Map;
            shell.SelectedPage = shell.Pages[0];
            shell.Explain.Open("memory");
            await Shoot("explain" + suffix, 1280, 820);
            if (shell.Pages[0] is OverviewViewModel { Findings: [var first, ..] })
            {
                first.IsOpen = true;
                await Shoot("finding" + suffix, 1280, 820);
                first.IsOpen = false;
                var overview = (OverviewViewModel)shell.Pages[0];
                overview.Hide(overview.Findings[0]);
                overview.ToggleHidden();
                shell.Explain.Close();
                await Shoot("hidden-findings" + suffix, 1280, 820);
                overview.Unhide(overview.Hidden[0]);
            }

            shell.Explain.Close();
            shell.Search.Open();
            shell.Search.Query = "mem";
            await Shoot("search" + suffix, 1280, 820);
            await shell.Search.ReadOwnAsync();
            shell.Search.Query = "old qeust";
            await Shoot("search-own" + suffix, 1280, 820);
            shell.Search.Query = "zzzz";
            await Shoot("search-nothing" + suffix, 1280, 820);
            shell.Search.Close();
            foreach (HistoryTab tab in Enum.GetValues<HistoryTab>())
            {
                var history = shell.Pages.OfType<HistoryViewModel>().Single();
                shell.SelectedPage = history;
                history.Tab = tab;
                await Shoot("history-" + tab.ToString().ToLowerInvariant() + suffix, 1280, 820);
            }

            if (services.IsDemo)
            {
                shell.SelectedPage = storage;
                storage.Tab = StorageTab.Cleanup;
                foreach (CleanupRow row in storage.CleanupRows.Where(r => r.CanRecycle))
                {
                    row.IsSelected = true;
                }

                await Shoot("cleanup-selected" + suffix, 1280, 820);
                await storage.ReviewCleanupAsync();
                await Shoot("review" + suffix, 1280, 820);
                shell.Dialog!.Cancel();
                storage.Tab = StorageTab.Largest;
                storage.Selection = [.. storage.LargestFiles.Where(f => f.Folder.EndsWith("Edits", StringComparison.Ordinal)).Take(2).Select(f => (f.FullPath, false, f.Bytes))];
                await storage.MoveSelectionAsync();
                await Shoot("move-ask" + suffix, 1280, 820);
                shell.Prompt!.Text = @"D:\Archive";
                await shell.Prompt.AcceptAsync();
                await Shoot("move-review" + suffix, 1280, 820);
                shell.Dialog!.Cancel();
                storage.Selection = [.. storage.Selection.Take(1)];
                storage.RenameSelection();
                shell.Prompt!.Text = "final:cut.mov";
                await shell.Prompt.AcceptAsync();
                await Shoot("rename-problem" + suffix, 1280, 820);
                shell.Prompt.Cancel();
                storage.Tab = StorageTab.Map;
                await ShootDeletion("", suffix, 1280, 820, 1);
                await ShootAccount("", suffix, 1280, 820, 1);
                await ShootTasks("", suffix, 1280, 820, 1);
                AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
                shell.SelectedPage = apps;
                await apps.ReloadAsync();
                apps.Current = apps.Rows.First(r => r.Name == "Star Courier");
                await Shoot("uninstall" + suffix, 1280, 820);
                await apps.ReviewUninstallAsync();
                await Shoot("uninstall-review" + suffix, 1280, 820);
                shell.Dialog!.Cancel();
                apps.Current = null;
                apps.Tab = AppsTab.Updates;
                await Shoot("updates-ask" + suffix, 1280, 820);
                await apps.CheckForUpdatesAsync();
                apps.AllSelected = true;
                apps.CurrentUpdate = apps.Updates[0];
                await Shoot("updates" + suffix, 1280, 820);
                await apps.ReviewUpdatesAsync();
                await Shoot("updates-review" + suffix, 1280, 820);
                shell.Dialog!.Cancel();
                apps.Tab = AppsTab.Find;
                if (apps.Find.Phase == FindPhase.Ask)
                {
                    apps.Find.Open(apps.Find.Categories[1]);
                    await Shoot("find-ask" + suffix, 1280, 820);
                    apps.Find.Words = "git"; // One of these apps has no icon of its own.
                    await Shoot("find-words" + suffix, 1280, 820);
                    apps.Find.Open(apps.Find.Sets[0]);
                    await Shoot("find-set" + suffix, 1280, 820);
                    apps.Find.ClearChosen();
                    apps.Find.Words = "note";
                    await apps.Find.SearchAsync();
                    apps.Find.Rows[0].IsChosen = true;
                    apps.Find.Rows[2].IsChosen = true;
                }

                apps.Find.Current = apps.Find.Rows[0];
                await Task.Delay(500);
                await Shoot("find" + suffix, 1280, 820);
                await apps.Find.ReviewAsync();
                await Shoot("find-review" + suffix, 1280, 820);
                shell.Dialog!.Cancel();
                apps.Tab = AppsTab.Lists;
                apps.Lists.Close();
                await Shoot("lists-ask" + suffix, 1280, 820);
                await apps.Lists.ChooseAppsAsync();
                apps.Lists.Current = apps.Lists.Rows[^3];
                await Shoot("lists-save" + suffix, 1280, 820);
                await apps.Lists.OpenAsync();
                apps.Lists.Current = apps.Lists.Rows[0];
                await Shoot("lists-open" + suffix, 1280, 820);
                await apps.Lists.FinishAsync();
                await Shoot("lists-review" + suffix, 1280, 820);
                shell.Dialog!.Cancel();
                await ShootPreinstalled(apps, "", suffix, 1280, 820, 1);
                await ShootProfiles("", suffix, 1280, 820, 1);
                await ShootSettings("", suffix, 1280, 820, 1);
                shell.Explain.Open("windows-settings");
                await Shoot("settings-explained" + suffix, 1280, 820);
                shell.Explain.Close();
                shell.SelectedPage = apps;
                apps.Tab = AppsTab.Installed;
            }
        }

        if (only is "light" or "dark")
        {
            return; // The other sizes are drawn in the light theme, and need what it left behind.
        }

        part = "custom";
        if (services.IsDemo && only is null or "custom")
        {
            await ShootCustom();
        }

        ((App)Application.Current).ApplyTheme(ThemeChoice.Light, null);
        foreach ((string label, double width, double height, double scale) in new[] { ("small", 820.0, 560.0, 1.0), ("large", 1900.0, 1000.0, 1.0), ("highdpi", 1100.0, 720.0, 2.0) })
        {
            part = label;
            if (only is not null && only != part)
            {
                continue;
            }

            foreach (PageViewModel page in shell.Pages.Append(shell.Settings))
            {
                shell.SelectedPage = page;
                await Shoot(label + "-" + page.Id, width, height, scale);
                if (services.IsDemo)
                {
                    await page.WalkAsync(name => Shoot(label + "-" + page.Id + "-" + name, width, height, scale));
                }
            }

            await ShootChanges(label + "-", "", width, height, scale);

            if (services.IsDemo)
            {
                shell.Search.Open();
                await shell.Search.ReadOwnAsync();
                shell.Search.Query = "code editr";
                await Shoot(label + "-search", width, height, scale);
                shell.Search.Close();
                await ShootGaming(label + "-", "", width, height, scale);
                await ShootConnection(label + "-", "", width, height, scale);
                shell.SelectedPage = storage;
                storage.Tab = StorageTab.Developer;
                storage.DeveloperSelection = [.. storage.DeveloperRows.Take(1)];
                await Shoot(label + "-developer", width, height, scale);
                await ShootDeveloper(label + "-", "", width, height, scale);
                storage.Tab = StorageTab.Map;
                storage.Selection = [(Demo.DemoDisk.Profile + @"\Videos\Edits", true, 63L << 30)];
                await Shoot(label + "-selection", width, height, scale);
                await storage.MoveSelectionAsync();
                shell.Prompt!.Text = @"D:\Archive";
                await shell.Prompt.AcceptAsync();
                await Shoot(label + "-move-review", width, height, scale);
                shell.Dialog!.Cancel();
                await ShootDeletion(label + "-", "", width, height, scale);
                await ShootAccount(label + "-", "", width, height, scale);
                await ShootTasks(label + "-", "", width, height, scale);
                storage.Selection = [];
                AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
                shell.SelectedPage = apps;
                apps.Tab = AppsTab.Updates;
                await Shoot(label + "-updates", width, height, scale);
                apps.Tab = AppsTab.Find;
                await Shoot(label + "-find", width, height, scale);
                apps.Find.Open(apps.Find.Sets[0]);
                await Shoot(label + "-find-set", width, height, scale);
                apps.Find.ClearChosen();
                apps.Find.Words = "note";
                await apps.Find.SearchAsync();
                apps.Tab = AppsTab.Lists;
                await Shoot(label + "-lists-open", width, height, scale);
                await apps.Lists.ChooseAppsAsync();
                await Shoot(label + "-lists-save", width, height, scale);
                apps.Lists.Close();
                await Shoot(label + "-lists-ask", width, height, scale);
                await apps.Lists.OpenAsync();
                apps.Lists.Current = apps.Lists.Rows[4];
                await ShootPreinstalled(apps, label + "-", "", width, height, scale);
                await ShootProfiles(label + "-", "", width, height, scale);
                await ShootSettings(label + "-", "", width, height, scale);
                apps.Tab = AppsTab.Installed;
                shell.Settings.AskClear();
            }
        }

        part = "contrast";
        if (!services.IsDemo || (only is not null && only != part))
        {
            return;
        }

        storage.Tab = StorageTab.Map;
        foreach ((string name, Theme.ContrastColors colours) in Theme.ContrastColors.Known)
        {
            ((App)Application.Current).ApplyTheme(ThemeChoice.Light, colours);
            string before = "contrast-" + name + "-";
            foreach (string id in new[] { "overview", "activity", "storage", "apps", "changes", "settings" })
            {
                shell.SelectedPage = shell.Pages.Append(shell.Settings).Single(p => p.Id == id);
                await Shoot(before + id, 1280, 820);
            }

            shell.SelectedPage = storage;
            await ShootDeletion(before, "", 1280, 820, 1);
        }

        // More changes than one page of the history lists.
        ActionPlan plan = services.History.Recent(1)[0].Plan;
        for (int i = 0; i < 101; i++)
        {
            services.History.Begin(new ActionRun { Id = Guid.NewGuid(), Plan = plan, StartedAt = DateTimeOffset.Now.AddHours(-i - 24), Status = RunStatus.Completed, Steps = [new StepRecord(0, plan.Steps[0], new StepResult(StepStatus.Succeeded, "Done"))] });
        }

        HistoryViewModel past = shell.Pages.OfType<HistoryViewModel>().Single();
        past.Tab = HistoryTab.Changes;
        shell.SelectedPage = past;
        (window.Root.Width, window.Root.Height) = (1280, 820); // Without a size the window grows with the list, and nothing scrolls.
        await Settle(window);
        Under<ScrollViewer>(window).First(s => s is { IsVisible: true, ScrollableHeight: > 400 }).ScrollToEnd();
        await Shoot("contrast-history-older", 1280, 820);
    }

    private static IEnumerable<T> Under<T>(DependencyObject parent)
        where T : DependencyObject =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => VisualTreeHelper.GetChild(parent, i))
            .SelectMany(c => c is T match ? Under<T>(c).Prepend(match) : Under<T>(c));

    private static async Task ShootPage(MainWindow window, ShellViewModel shell, bool isDemo, string folder, string id)
    {
        PageViewModel page = shell.Pages.Append(shell.Settings).Single(p => p.Id == id);
        foreach ((string look, ThemeChoice theme, double width, double height) in new[] { ("dark", ThemeChoice.Dark, 1280.0, 820.0), ("light", ThemeChoice.Light, 1280, 820), ("small", ThemeChoice.Dark, 820, 560), ("large", ThemeChoice.Light, 1900, 1000) })
        {
            ((App)Application.Current).ApplyTheme(theme, null);
            shell.SelectedPage = page;
            await Task.Delay(120);
            await Draw("");
            if (isDemo)
            {
                await page.WalkAsync(name => Draw("-" + name));
            }

            async Task Draw(string state)
            {
                await Settle(window);
                Save(window.Root, Path.Combine(folder, $"{id}{state}-{look}.png"), width, height, 1);
            }
        }
    }

    private static async Task Settle(Window window)
    {
        for (int i = 0; i < 2; i++)
        {
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
    }

    private static void Save(FrameworkElement element, string path, double width, double height, double scale)
    {
        element.Width = width;
        element.Height = height;
        Window.GetWindow(element)!.SizeToContent = SizeToContent.WidthAndHeight;
        element.UpdateLayout();
        ((MainWindow)Window.GetWindow(element)!).PlaceExplain();
        element.UpdateLayout();
        element.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(element);
        File.AppendAllLines(Path.Combine(Path.GetDirectoryName(path)!, "cut-off-" + Path.GetFileNameWithoutExtension(path) + ".txt"), CutOff(element).Distinct());
        element.Width = double.NaN;
        element.Height = double.NaN;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream file = File.Create(path);
        encoder.Save(file);
    }

    /// <summary>Text that does not fit in its place, so that nobody has to spot every "..." in hundreds of pictures.</summary>
    private static IEnumerable<string> CutOff(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { IsVisible: false })
            {
                continue;
            }

            if (child is TextBlock { ActualWidth: > 0 } text)
            {
                var free = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight, TextWrapping = text.TextWrapping, LineHeight = text.LineHeight };
                Typography.SetNumeralAlignment(free, Typography.GetNumeralAlignment(text));
                free.Measure(new Size(text.TextWrapping == TextWrapping.NoWrap ? double.PositiveInfinity : text.ActualWidth + 0.5, double.PositiveInfinity));
                if (free.DesiredSize.Width > text.ActualWidth + 1 || free.DesiredSize.Height > text.ActualHeight + 1 || LayoutInformation.GetLayoutClip(text) is not null)
                {
                    yield return text.Text;
                }
            }

            foreach (string found in CutOff(child))
            {
                yield return found;
            }
        }
    }
}
