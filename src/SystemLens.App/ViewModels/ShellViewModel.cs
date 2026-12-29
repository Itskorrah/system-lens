using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Knowledge;
using SystemLens.Core.Settings;

namespace SystemLens.App.ViewModels;

public abstract class PageViewModel(string id, string title, string icon) : ObservableObject
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    public string Icon { get; } = icon;

    /// <summary>True while this page is on screen. Pages skip live updates when it is not.</summary>
    public bool IsShown { get; private set; }

    public void Show()
    {
        IsShown = true;
        OnShown();
    }

    public void Hide()
    {
        IsShown = false;
        OnHidden();
    }

    protected virtual void OnShown()
    {
    }

    protected virtual void OnHidden()
    {
    }
}

public sealed partial class ShellViewModel : ObservableObject
{
    private readonly AppServices _services;

    public ShellViewModel(AppServices services)
    {
        _services = services;
        State = new SystemState(services);
        Changes = new ChangeState(services, State);
        ProfileOn = new ProfileState(services, State);
        Explain = new ExplainViewModel(services, State, this);
        Storage = new StorageViewModel(services, State, this);
        WindowsSettings = new WindowsSettingsViewModel(services, this);
        Auto = new AutoRecordingViewModel(services, this);
        Gaming = new GamingViewModel(services, State, Changes, this);
        Profiles = new ProfilesViewModel(services, ProfileOn, this);
        Connection = new ConnectionViewModel(services, this);
        Maintenance = new MaintenanceViewModel(State, this);
        ProfileOn.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(ProfileMarker));
            OnPropertyChanged(nameof(ProfileMarkerDetail));
            OnPropertyChanged(nameof(ProfileMarkerName));
        };
        Pages =
        [
            new OverviewViewModel(services, State, this),
            new ActivityViewModel(services),
            Storage,
            new StartupViewModel(services, State, this),
            new AppsViewModel(this, services),
            WindowsSettings,
            new MachineViewModel(State),
            new HistoryViewModel(services, State, this),
            new ChangesViewModel(Changes, this),
            Gaming,
            Profiles,
            Connection, // New pages come last, so that the keys of the others stay as they are.
            Maintenance,
        ];
        Settings = new SettingsViewModel(services, this);
        Search = new SearchViewModel(this, services.Knowledge, services.Settings);
        SelectedPage = Pages[0];
    }

    public SystemState State { get; }
    public ChangeState Changes { get; }
    public ExplainViewModel Explain { get; }
    public StorageViewModel Storage { get; }
    public WindowsSettingsViewModel WindowsSettings { get; }
    public AutoRecordingViewModel Auto { get; }
    public GamingViewModel Gaming { get; }
    public ProfileState ProfileOn { get; }
    public ProfilesViewModel Profiles { get; }
    public ConnectionViewModel Connection { get; }
    public MaintenanceViewModel Maintenance { get; }

    /// <summary>Says beside every page that a profile is on. Null when none is.</summary>
    public string? ProfileMarker => ProfileOn.Active is not { } active ? null : active.IsPartlyEnded ? active.Name + " is partly on" : active.Name + " is on";
    public string ProfileMarkerDetail => ProfileOn.Active is { } active ? "since " + When.Short(active.Since) : "";
    public string ProfileMarkerName => $"{ProfileMarker} {ProfileMarkerDetail}. Open Profiles";
    public IReadOnlyList<PageViewModel> Pages { get; }
    public SettingsViewModel Settings { get; }
    public SearchViewModel Search { get; }
    public bool IsDemo => _services.IsDemo;

    /// <summary>Stays on screen, because every page shows and changes what belongs to the other account.</summary>
    public string? AccountNotice => _services.OtherAccount is not { } other ? null
        : $"SystemLens runs as {other.RunsAs}, but {other.SignedIn} is signed in to Windows. The settings, startup apps and Store apps you see and change here belong to {other.RunsAs}. "
        + $"To change those of {other.SignedIn}, close SystemLens and start it without administrator rights.";

    internal void SetAccount(Windows.Machine.OtherAccount? other)
    {
        _services.OtherAccount = other;
        OnPropertyChanged(nameof(AccountNotice));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedMain), nameof(SelectedFooter))]
    public partial PageViewModel? SelectedPage { get; set; }

    /// <summary>What the main list has selected. Null while Settings is open, because that is in the list below.</summary>
    public PageViewModel? SelectedMain
    {
        get => Pages.Contains(SelectedPage) ? SelectedPage : null;
        set => SelectedPage = value ?? SelectedPage;
    }

    public PageViewModel? SelectedFooter
    {
        get => SelectedPage == Settings ? Settings : null;
        set => SelectedPage = value ?? SelectedPage;
    }

    public IReadOnlyList<PageViewModel> FooterPages => [Settings];

    /// <summary>The review dialog, when open. It covers the window until the user decides.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLayer))]
    public partial PlanDialogViewModel? Dialog { get; set; }

    /// <summary>A question that comes before a review, such as a new name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLayer))]
    public partial PlacePromptViewModel? Prompt { get; set; }

    /// <summary>True while the page behind must wait for an answer.</summary>
    public bool HasLayer => Dialog is not null || Prompt is not null;

    [ObservableProperty]
    public partial string? Notice { get; set; }

    /// <summary>Stops a running change after its current step. False when none is running.</summary>
    public bool StopRunningChange()
    {
        if (Dialog is not { Phase: PlanPhase.Running } running)
        {
            return false;
        }

        running.Cancel();
        Notice = "Windows wanted to close while a change was running. SystemLens asked it to wait and stops after the current step.";
        return true;
    }

    [RelayCommand]
    public void OpenSettings()
    {
        if (!HasLayer)
        {
            SelectedPage = Settings;
        }
    }

    /// <summary>False in the demo, which says so instead of doing nothing.</summary>
    public bool CanLeaveApp()
    {
        if (IsDemo)
        {
            Notice = "This is the demo, so it does not open anything outside SystemLens.";
        }

        return !IsDemo;
    }

    /// <summary>Goes to a page id, or opens a Windows Settings address.</summary>
    [RelayCommand]
    public void Navigate(string destination)
    {
        if (destination.StartsWith("ms-settings:", StringComparison.Ordinal))
        {
            if (CanLeaveApp())
            {
                Notice = WindowsLinks.OpenSettings(destination) ? null : "Windows could not open that settings page.";
            }
        }
        else
        {
            SelectedPage = Pages.FirstOrDefault(p => p.Id == destination) ?? (destination == Settings.Id ? Settings : SelectedPage);
        }
    }

    [RelayCommand]
    public void OpenActiveProfile()
    {
        if (ProfileOn.Active is { } active)
        {
            Profiles.Open(active.Id);
        }
    }

    /// <summary>Tells monitoring whether anyone can see the window.</summary>
    public void SetInView(bool inView) => _services.Monitor.InView = inView;

    [RelayCommand]
    public void DismissNotice() => Notice = null;

    partial void OnSelectedPageChanged(PageViewModel? oldValue, PageViewModel? newValue)
    {
        oldValue?.Hide();
        newValue?.Show();
        Notice = null;
    }
}

public sealed partial class ExplainViewModel(AppServices services, SystemState state, ShellViewModel shell) : ObservableObject
{
    private readonly Stack<Topic> _back = new();

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Related))]
    public partial Topic? Topic { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> OnThisPc { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial bool CanGoBack { get; private set; }

    [ObservableProperty]
    public partial bool ShowTechnical { get; set; }

    public IReadOnlyList<Topic> Related => Topic is null ? [] : [.. Topic.Related.Select(services.Knowledge.Find).OfType<Topic>()];

    [RelayCommand]
    public void Open(string topicId)
    {
        if (services.Knowledge.Find(topicId) is not { } topic)
        {
            return;
        }

        if (IsOpen && Topic is not null && Topic != topic)
        {
            _back.Push(Topic);
        }

        Show(topic);
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    public void Back() => Show(_back.Pop());

    [RelayCommand]
    public void Close()
    {
        _back.Clear();
        CanGoBack = false;
        IsOpen = false;
    }

    [RelayCommand]
    public void OpenSource(string url)
    {
        if (shell.CanLeaveApp())
        {
            WindowsLinks.OpenWeb(url);
        }
    }

    private void Show(Topic topic)
    {
        Topic = topic;
        OnThisPc = KnowledgeBase.Personalise(topic, state.LiveValues());
        CanGoBack = _back.Count > 0;
        IsOpen = true;
    }
}

public sealed record SearchResult(string Title, string Detail, string Icon, Action Open)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Title;
}

/// <summary>Finds pages, explanations and Windows settings by name.</summary>
public sealed partial class SearchViewModel : ObservableObject
{
    private readonly List<(SearchResult Result, string Text)> _index = [];
    private readonly ShellViewModel _shell;

    public SearchViewModel(ShellViewModel shell, KnowledgeBase knowledge, SettingsCatalog settings)
    {
        _shell = shell;
        void Add(string title, string detail, string icon, string keywords, Action open) =>
            _index.Add((new SearchResult(title, detail, icon, open), (title + " " + keywords).ToLowerInvariant()));

        foreach (PageViewModel page in shell.Pages.Append(shell.Settings))
        {
            Add(page.Title, "Page", page.Icon, Keywords(page.Id), () => shell.SelectedPage = page);
        }

        void StorageView(StorageTab tab, string title, string keywords) => Add(title, "Storage", "\uEDA2", keywords, () =>
        {
            shell.SelectedPage = shell.Storage;
            shell.Storage.Tab = tab;
        });
        StorageView(StorageTab.Largest, "Largest files", "big space");
        StorageView(StorageTab.Duplicates, "Duplicate files", "copies same");
        void DeveloperPart(DeveloperView view, string title, string keywords) => Add(title, "Storage, after a scan", "\uEDA2", keywords, () =>
        {
            shell.SelectedPage = shell.Storage;
            shell.Storage.Tab = StorageTab.Developer;
            shell.Storage.DeveloperView = view;
        });
        DeveloperPart(DeveloperView.Folders, "Project folders", "developer node_modules bin obj docker wsl build");
        DeveloperPart(DeveloperView.Repositories, "Git repositories", "developer unpushed uncommitted commit push stash source code");
        DeveloperPart(DeveloperView.Caches, "Package caches", "developer npm pip nuget cargo gradle yarn pnpm maven go uv bun");
        StorageView(StorageTab.Cleanup, "Clean up", "temp temporary cache junk free space delete");

        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        void AppsView(AppsTab tab, string title, string keywords) => Add(title, "Apps", apps.Icon, keywords, () =>
        {
            shell.SelectedPage = apps;
            apps.Tab = tab;
        });
        AppsView(AppsTab.Updates, "App updates", "update upgrade newer version winget");
        AppsView(AppsTab.Find, "Get new apps", "install download find software programs winget");
        AppsView(AppsTab.Preinstalled, "Remove preinstalled apps", "debloat bloatware uninstall unwanted built-in store come with windows get back");
        foreach (ProfileTab tab in shell.Profiles.Tabs)
        {
            Add(tab.Name + " profile", "Profiles", shell.Profiles.Icon, "mode " + tab.Profile.What, () => shell.Profiles.Open(tab.Profile.Id));
        }

        void MaintenanceView(MaintenanceTab tab, string title, string keywords) => Add(title, "Maintenance", shell.Maintenance.Icon, keywords, () =>
        {
            shell.SelectedPage = shell.Maintenance;
            shell.Maintenance.Tab = tab;
        });
        MaintenanceView(MaintenanceTab.Drivers, "Drivers and devices", "driver version date device manager hardware missing yellow sign code");
        MaintenanceView(MaintenanceTab.SystemFiles, "Check Windows’ system files", "sfc dism scannow repair corrupt damaged broken fix reinstall reset");
        AppsView(AppsTab.Lists, "App lists", "save export import restore move new pc setup reinstall backup apps winget");

        foreach ((string title, string uri, string keywords) in new[]
        {
            ("Windows Update", "ms-settings:windowsupdate", "patch restart"),
            ("Optional updates and drivers", "ms-settings:windowsupdate-optionalupdates", "driver"),
            ("Network settings", "ms-settings:network-status", "internet wifi wi-fi ethernet dns ip address"),
            ("Recovery", "ms-settings:recovery", "reset reinstall repair windows"),
            ("Display settings", "ms-settings:display", "screen resolution scale monitor"),
            ("Refresh rate", "ms-settings:display-advanced", "hz screen monitor"),
            ("Power and battery", "ms-settings:powersleep", "sleep energy"),
            ("Uninstall apps", "ms-settings:appsfeatures", "remove programs"),
            ("Startup settings", "ms-settings:startupapps", "boot sign in"),
            ("Privacy settings", "ms-settings:privacy", "permissions advertising telemetry"),
            ("Game Mode", "ms-settings:gaming-gamemode", "gaming"),
            ("Default apps", "ms-settings:defaultapps", "browser"),
            ("Storage Sense", "ms-settings:storagesense", "clean"),
        })
        {
            Add(title, "Windows Settings", "\uE713", keywords, () => shell.Navigate(uri));
        }

        foreach (WindowsSetting setting in settings.Settings)
        {
            Add(setting.Name, "Windows settings", shell.WindowsSettings.Icon, setting.Group + " " + setting.What, () => shell.WindowsSettings.Open(setting.Id));
        }

        foreach (Topic topic in knowledge.Topics.OrderBy(t => t.Title))
        {
            Add(topic.Title, "Explanation", "\uE897", topic.Summary, () => shell.Explain.Open(topic.Id));
        }
    }

    public ObservableCollection<SearchResult> Results { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial SearchResult? Selected { get; set; }

    [RelayCommand]
    public void Open()
    {
        if (_shell.HasLayer)
        {
            return; // A review must be answered before going anywhere else.
        }

        Query = "";
        Update();
        IsOpen = true;
    }

    [RelayCommand]
    public void Close() => IsOpen = false;

    [RelayCommand]
    public void Accept()
    {
        IsOpen = false;
        Selected?.Open();
    }

    public void Move(int by)
    {
        if (Results.Count > 0)
        {
            int index = Selected is null ? 0 : Results.IndexOf(Selected) + by;
            Selected = Results[Math.Clamp(index, 0, Results.Count - 1)];
        }
    }

    private static string Keywords(string page) => page switch
    {
        "overview" => "home health problems findings",
        "activity" => "task manager processes cpu processor memory disk network gpu graphics performance",
        "storage" => "disk space folders files",
        "startup" => "boot sign in",
        "apps" => "programs software installed update upgrade install winget version",
        "windows-settings" => "taskbar file explorer privacy notifications power options preferences customise customize tweak",
        "profiles" => "mode modes gaming work battery quiet focus switch settings together",
        "machine" => "hardware specs system information",
        "history" => "changes undo crashes free space",
        "gaming" => "game games fps frame rate frames stutter lag bottleneck benchmark compare performance record",
        "connection" => "internet network wifi wi-fi router dns name lookup ping latency slow offline lag vpn proxy test cable ethernet",
        "maintenance" => "drivers devices hardware system files",
        "changes" => "timeline before slow slowdown crash since when update driver installed recently happened problem",
        _ => "theme dark light privacy data",
    };

    partial void OnQueryChanged(string value) => Update();

    private void Update()
    {
        string[] words = Query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Results.Clear();
        IEnumerable<(SearchResult Result, string Text)> matches = _index
            .Where(i => words.All(w => i.Text.Contains(w, StringComparison.Ordinal)))
            .OrderByDescending(i => words.Length > 0 && i.Result.Title.StartsWith(words[0], StringComparison.CurrentCultureIgnoreCase))
            .ThenByDescending(i => words.All(w => i.Result.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
        foreach ((SearchResult result, _) in matches.Take(9))
        {
            Results.Add(result);
        }

        Selected = Results.FirstOrDefault();
    }
}
