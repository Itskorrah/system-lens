using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Formatting;
using SystemLens.Core.Gaming;
using SystemLens.Core.Knowledge;
using SystemLens.Core.Machine;
using SystemLens.Core.Search;
using SystemLens.Core.Settings;

namespace SystemLens.App.ViewModels;

public enum SearchKind { Place, WindowsSetting, Explanation, Game, Session, App }

public sealed record SearchResult(string Title, string Detail, string Icon, SearchKind Kind, Action Open)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Title}, {Detail}";
}

/// <summary>Finds every part of SystemLens, and the games, sessions and apps of this PC, by name or by everyday words.</summary>
public sealed partial class SearchViewModel : ObservableObject
{
    private const int Most = 9;

    /// <summary>A PC has many apps and sessions with similar names. They must not push out the pages.</summary>
    private const int MostOfOwn = 3;

    private static readonly TimeSpan ReadAppsAgain = TimeSpan.FromMinutes(1);

    private readonly SearchIndex<SearchResult> _index = new();
    private readonly ShellViewModel _shell;
    private readonly AppServices _services;
    private SearchIndex<SearchResult> _own = new();
    private IReadOnlyList<InstalledApp> _apps = [];
    private DateTimeOffset _appsReadAt = DateTimeOffset.MinValue;
    private string? _problem;
    private bool _isReading;

    public SearchViewModel(ShellViewModel shell, AppServices services)
    {
        _shell = shell;
        _services = services;
        AddPlaces();
        AddWindows();
        foreach (Topic topic in services.Knowledge.Topics.OrderBy(t => t.Title))
        {
            Add(topic.Title, "Explanation", "\uE897", SearchKind.Explanation, "", () => shell.Explain.Open(topic.Id), topic.Summary, 0.9);
        }
    }

    public ObservableCollection<SearchResult> Results { get; } = [];

    /// <summary>Everything that does not depend on this PC.</summary>
    internal IEnumerable<SearchResult> Fixed => _index.Find("");

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial SearchResult? Selected { get; set; }

    /// <summary>Says why something may be missing from the results. Null when nothing is.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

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
        _ = ReadOwnAsync();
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

    /// <summary>Reads the sessions and apps of this PC beside the search, so that typing never waits for them.</summary>
    internal async Task ReadOwnAsync()
    {
        if (_isReading)
        {
            return;
        }

        _isReading = true;
        ShowNote();
        try
        {
            (_own, _problem) = await Task.Run(ReadOwn);
        }
        finally
        {
            _isReading = false;
        }

        Update(keep: true);
    }

    private (SearchIndex<SearchResult> Index, string? Problem) ReadOwn()
    {
        var index = new SearchIndex<SearchResult>();
        var missing = new List<string>();
        try
        {
            AddSessions(index, GamingViewModel.WithNames(_services.History.Sessions()));
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            missing.Add("recorded sessions");
        }

        try
        {
            if (DateTimeOffset.UtcNow - _appsReadAt > ReadAppsAgain)
            {
                _apps = _services.Machine.ReadApps();
                _appsReadAt = DateTimeOffset.UtcNow;
            }

            AddApps(index, _apps);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            missing.Add("installed apps");
        }

        return (index, missing.Count == 0 ? null : $"The {string.Join(" and ", missing)} could not be read, so they are not searched.");
    }

    private void AddSessions(SearchIndex<SearchResult> index, IReadOnlyList<GameSession> sessions)
    {
        string icon = _shell.Gaming.Icon;
        foreach (IGrouping<string, GameSession> game in sessions.GroupBy(SessionRow.GameOf, StringComparer.CurrentCultureIgnoreCase))
        {
            string name = game.Key;
            index.Add(new SearchResult(name, Format.Plural(game.Count(), "recorded session", "recorded sessions"), icon, SearchKind.Game, () => _ = _shell.Gaming.OpenGameAsync(name)),
                name, "game sessions " + game.First().App, weight: 1.1);
        }

        foreach (GameSession session in sessions)
        {
            long id = session.Id;
            string title = SessionRow.GameOf(session) + (session.Name.Length > 0 ? ", " + session.Name : "") + ", " + When.Short(session.StartedAt);
            string notes = session.Notes is { } n ? $"{n.Resolution} {n.Settings} {n.Text}" : "";
            index.Add(new SearchResult(title, "Recorded session", icon, SearchKind.Session, () => _ = _shell.Gaming.OpenSessionAsync(id)),
                title, "session " + session.StartedAt.LocalDateTime.ToString("d MMMM yyyy dddd", CultureInfo.CurrentCulture), notes, 0.95);
        }
    }

    /// <summary>Without the parts of Windows and of other apps that the page Apps hides as well.</summary>
    private void AddApps(SearchIndex<SearchResult> index, IReadOnlyList<InstalledApp> installed)
    {
        AppsViewModel page = _shell.Pages.OfType<AppsViewModel>().Single();
        foreach (InstalledApp app in installed.Where(a => !a.IsSystemComponent).DistinctBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            index.Add(new SearchResult(app.Name, "Installed app", page.Icon, SearchKind.App, () =>
            {
                Go(page, () => page.Tab = AppsTab.Installed);
                page.Filter = app.Name;
            }), app.Name, "", app.Publisher ?? "", 0.95);
        }
    }

    private void Add(string title, string detail, string icon, SearchKind kind, string words, Action open, string about = "", double weight = 1) =>
        _index.Add(new SearchResult(title, detail, icon, kind, open), title, words, about, weight);

    private void Go(PageViewModel page, Action view)
    {
        _shell.SelectedPage = page;
        view();
    }

    private void AddPlaces()
    {
        ShellViewModel shell = _shell;
        T Page<T>() where T : PageViewModel => shell.Pages.OfType<T>().Single();
        void Place(PageViewModel page, string title, string words, Action view) => Add(title, page.Title, page.Icon, SearchKind.Place, words, () => Go(page, view), weight: 1.1);

        foreach (PageViewModel page in shell.Pages.Append(shell.Settings))
        {
            Add(page.Title, "Page", page.Icon, SearchKind.Place, page.SearchWords + " " + Words(page.Id), () => shell.SelectedPage = page, weight: 1.2);
            foreach (PagePlace place in page.Places)
            {
                Place(page, place.Title, place.Words, place.View);
            }
        }

        ActivityViewModel activity = Page<ActivityViewModel>();
        Place(activity, "Activity in the last 2 minutes", "live now graph chart current", () => activity.Tab = ActivityTab.Processes);
        void Part(string start, string title, string words) => Place(activity, title, "performance task manager " + words, () => activity.OpenPart(start));
        Part("processor", "Processor performance", "cpu cores each core threads speed ghz clock usage cache virtualization uptime handles");
        Part("memory", "Memory performance", "ram usage committed cached speed slots pool compressed");
        Part("drive", "Disk performance", "drive ssd hard disk active time read write speed response busy");
        Part("adapter", "Network performance", "wifi ethernet adapter ip address download upload send receive link speed");
        Part("card", "Graphics card performance", "gpu video memory vram temperature engine 3d decode encode clock driver");
        Place(activity, "Details of a process", "command line path user account pid process id threads handles priority architecture elevated parent task manager", () => activity.Tab = ActivityTab.Processes);
        Place(activity, "End a task", "kill stop force close quit terminate frozen hung not responding app program process task manager", () => activity.Tab = ActivityTab.Processes);
        Place(activity, "Restart Windows Explorer", "taskbar desktop frozen hangs folder window task manager", () => activity.Find("explorer.exe"));
        Place(activity, "Run new task", "start open program command run dialog task manager", activity.RunNew);
        Place(activity, "Priority and efficiency mode", "affinity cpu cores processors threads realtime high low eco qos slow down speed up process task manager", () => activity.Tab = ActivityTab.Processes);
        Place(activity, "App history", "usage over days week month cpu time which app used most total resource task manager", () => activity.Tab = ActivityTab.Apps);
        Place(activity, "Users", "who is signed in logged on accounts people sessions family disconnect sign out task manager", () => activity.Tab = ActivityTab.Users);
        Place(activity, "Services", "service start stop restart background windows services.msc what does it do depends svchost print spooler task manager", () => activity.Tab = ActivityTab.Services);
        Place(activity, "Network use of each app", "which app program downloads uploads bandwidth internet traffic data wifi task manager", () =>
        {
            activity.Tab = ActivityTab.Processes;
            activity.SortBy(ProcessSort.Network, descending: true);
        });
        Place(activity, "Activity in the last 24 hours", "day yesterday earlier graph chart past", () => activity.Tab = ActivityTab.Day);

        StorageViewModel storage = shell.Storage;
        Place(storage, "Folder sizes", "what uses takes up space map scan biggest folders full disk drive", () => storage.Tab = StorageTab.Map);
        Place(storage, "Largest files", "big biggest huge space", () => storage.Tab = StorageTab.Largest);
        Place(storage, "Duplicate files", "duplicates copies same twice double identical", () => storage.Tab = StorageTab.Duplicates);
        Place(storage, "Clean up", "cleanup cleaner temp temporary files cache junk trash free space delete recycle bin", () => storage.Tab = StorageTab.Cleanup);
        void Developer(DeveloperView view, string title, string words) => Place(storage, title, "developer programming " + words, () =>
        {
            storage.Tab = StorageTab.Developer;
            storage.DeveloperView = view;
        });
        Developer(DeveloperView.Folders, "Project folders", "node_modules node modules bin obj docker wsl build");
        Developer(DeveloperView.Repositories, "Git repositories", "github unpushed uncommitted commit push stash source code");
        Developer(DeveloperView.Caches, "Package caches", "npm pip nuget cargo gradle yarn pnpm maven go uv bun");

        AppsViewModel apps = Page<AppsViewModel>();
        void Apps(AppsTab tab, string title, string words) => Place(apps, title, words, () => apps.Tab = tab);
        Apps(AppsTab.Installed, "Installed apps", "programs software list applications size version publisher");
        Apps(AppsTab.Installed, "Uninstall apps", "remove programs delete software");
        Apps(AppsTab.Updates, "App updates", "update upgrade newer new version winget outdated latest");
        Apps(AppsTab.Find, "Get new apps", "install download find software programs winget store");
        foreach (BrowsePlace place in apps.Find.Categories.Concat(apps.Find.Sets))
        {
            Place(apps, place.IsSet ? $"Starter set: {place.Name}" : $"Get apps: {place.Name}", "install download browse category new software programs " + (place.IsSet ? "bundle several many at once setup new pc" : ""), () =>
            {
                apps.Tab = AppsTab.Find;
                apps.Find.Open(place);
            });
        }

        Apps(AppsTab.Preinstalled, "Remove preinstalled apps", "debloat bloatware uninstall unwanted built-in store come with windows get back");
        Apps(AppsTab.Lists, "App lists", "save export import restore move new pc computer setup reinstall backup apps winget");

        HistoryViewModel history = Page<HistoryViewModel>();
        Place(history, "Undo a change", "revert restore back put back changes made by systemlens recent", () => history.Tab = HistoryTab.Changes);
        Place(history, "Problems Windows recorded", "crash crashes crashed blue screen bsod freeze frozen hang errors shutdown reliability", () => history.Tab = HistoryTab.Problems);
        Place(history, "Free space over time", "disk drive filling up full history", () => history.Tab = HistoryTab.Space);

        ChangesViewModel changes = Page<ChangesViewModel>();
        Place(changes, "Timeline of changes and problems", "since when before slow broken update installed driver recently", () => changes.Tab = ChangesTab.Timeline);
        Place(changes, "Where the changes come from", "sources event log proof kept", () => changes.Tab = ChangesTab.Sources);

        GamingViewModel gaming = shell.Gaming;
        void Gaming(GamingTab tab, string title, string words) => Place(gaming, title, words, () => gaming.Tab = tab);
        void Compare(CompareWay way, string title, string words) => Place(gaming, title, "games compare " + words, () =>
        {
            gaming.Tab = GamingTab.Compare;
            gaming.Trend.Way = way;
        });
        Gaming(GamingTab.Sessions, "Recorded sessions", "record recording start game fps frame rate stutter bottleneck results");
        Compare(CompareWay.Pair, "Compare two sessions", "difference side by side better worse faster");
        Compare(CompareWay.Time, "A game over time", "trend progress months weeks chart fps history");
        Compare(CompareWay.Change, "A game around a change", "before after driver update effect did it help");
        Compare(CompareWay.Runs, "Benchmark", "test runs guided try measure setting before after");
        Gaming(GamingTab.Games, "Games that are recorded", "add a game library choose list play time playtime hours played ignore exclude automatic");
        Gaming(GamingTab.Method, "How games are measured", "method accuracy frames tracing anti-cheat explain numbers");

        foreach (ProfileTab tab in shell.Profiles.Tabs)
        {
            Add(tab.Name + " profile", "Profiles", shell.Profiles.Icon, SearchKind.Place, "mode", () => shell.Profiles.Open(tab.Profile.Id), tab.Profile.What, 1.1);
        }

        MaintenanceViewModel maintenance = shell.Maintenance;
        Place(maintenance, "Drivers and devices", "driver old version date device manager hardware missing yellow sign code graphics sound printer", () => maintenance.Tab = MaintenanceTab.Drivers);
        Place(maintenance, "Check Windows’ system files", "sfc dism scannow repair corrupt damaged broken fix reinstall reset", () => maintenance.Tab = MaintenanceTab.SystemFiles);

        Place(maintenance, "Fixes", "repair troubleshoot reset windows update network internet winget app installer component store dism broken error stuck", () => maintenance.Tab = MaintenanceTab.Fixes);
        Place(maintenance, "Windows features", "optional features turn on wsl linux subsystem hyper-v virtual machine sandbox .net framework 3.5 dotnet media player directplay old games nfs", () => maintenance.Tab = MaintenanceTab.Features);
        ConnectionViewModel connection = shell.Connection;
        Place(connection, "DNS servers", "dns name server google cloudflare quad9 opendns adguard 1.1.1.1 8.8.8.8 9.9.9.9 change ads block", () => connection.Tab = ConnectionTab.NameServers);

        void Setting(SettingsPart part, string title, string words) => Add(title, "SystemLens settings", shell.Settings.Icon, SearchKind.Place, "systemlens settings options " + words, () => shell.Settings.Open(part), weight: 1.1);
        Setting(SettingsPart.Look, "Light or dark look", "appearance theme mode colours colors black white night bright");
        Setting(SettingsPart.Look, "Custom look", "own colours colors colour color accent background text font size bigger larger zoom contrast readable appearance theme");
        Setting(SettingsPart.Look, "Text size", "bigger larger smaller font letters zoom scale custom look readable");
        Setting(SettingsPart.Installing, "Install and update apps in one click", "without review confirmation at once immediately quick skip");
        Setting(SettingsPart.Installing, "Accept publishers' agreements", "terms licence license eula accept for me");
        Setting(SettingsPart.Ending, "Ask before ending a task", "confirmation question dont show again end task kill immediately quick delete key");
        Setting(SettingsPart.Rights, "Administrator rights", "admin run as administrator elevated uac permission privileges user account control");
        Setting(SettingsPart.Measurements, "Keep a history of activity", "record measurements free space folder sizes stop recording");
        Setting(SettingsPart.Measurements, "Keep what each app uses", "app history usage names record turn off stop privacy");
        Setting(SettingsPart.Measurements, "Erase recorded measurements", "delete clear remove history data activity");
        Setting(SettingsPart.Noticing, "Notice what changed", "remember how this pc looked noticing changes startup versions watch");
        Setting(SettingsPart.Noticing, "Erase what was remembered", "delete clear remove forget changes data");
        Setting(SettingsPart.Recording, "Record games automatically", "automatic recording background start with windows tray games sessions fps");
        Setting(SettingsPart.Sessions, "Erase recorded sessions", "delete clear remove games data space");
        Setting(SettingsPart.Privacy, "Data folder and privacy", "where stored saved files telemetry account internet online location");
        Setting(SettingsPart.About, "About SystemLens", "version number licence license open source github project help feedback report bug signed");
    }

    private void AddWindows()
    {
        foreach ((string title, string uri, string words) in new[]
        {
            ("Windows Update", "ms-settings:windowsupdate", "patch restart updates"),
            ("Optional updates and drivers", "ms-settings:windowsupdate-optionalupdates", "driver"),
            ("Network settings", "ms-settings:network-status", "internet wifi ethernet dns ip address"),
            ("Recovery", "ms-settings:recovery", "reset reinstall repair windows"),
            ("Display settings", "ms-settings:display", "screen resolution scale monitor brightness"),
            ("Refresh rate", "ms-settings:display-advanced", "hz hertz screen monitor 144"),
            ("Power and battery", "ms-settings:powersleep", "sleep energy"),
            ("Startup settings", "ms-settings:startupapps", "boot sign in"),
            ("Privacy settings", "ms-settings:privacy", "permissions advertising telemetry"),
            ("Game Mode", "ms-settings:gaming-gamemode", "gaming"),
            ("Default apps", "ms-settings:defaultapps", "browser"),
            ("Storage Sense", "ms-settings:storagesense", "clean"),
        })
        {
            Add(title, "Opens Windows Settings", "\uE713", SearchKind.WindowsSetting, words, () => _shell.Navigate(uri));
        }

        foreach ((SettingGroup group, string title, string words) in new[]
        {
            (SettingGroup.Recommended, "Recommended tweaks", "tweak debloat faster speed optimise optimize winutil telemetry clean privacy"),
            (SettingGroup.Advanced, "Advanced tweaks", "tweak debloat faster speed optimise optimize winutil services disable"),
            (SettingGroup.Input, "Mouse and keys", "keyboard pointer shift sticky snap num lock"),
        })
        {
            Add(title, "Windows settings", _shell.WindowsSettings.Icon, SearchKind.Place, words, () => _shell.WindowsSettings.Show(group));
        }

        foreach (WindowsSetting setting in _services.Settings.Settings)
        {
            Add(setting.Name, "Windows settings", _shell.WindowsSettings.Icon, SearchKind.WindowsSetting, setting.Group + " " + string.Join(' ', setting.Choices.Select(c => c.Name)), () => _shell.WindowsSettings.Open(setting.Id), setting.What);
        }
    }

    private static string Words(string page) => page switch
    {
        "overview" => "home start health problems findings advice wrong",
        "activity" => "task manager processes running cpu processor ram memory disk network gpu graphics performance usage slow busy",
        "storage" => "disk drive space full folders files ssd",
        "startup" => "boot sign in login autostart slow start background",
        "apps" => "programs software applications installed update upgrade install winget version",
        "windows-settings" => "taskbar file explorer privacy notifications power options preferences customise customize tweak",
        "profiles" => "mode modes gaming work battery quiet focus switch settings together",
        "machine" => "computer hardware specs specifications system information model processor cpu gpu graphics card ram memory motherboard bios serial temperature",
        "history" => "undo crashes free space log",
        "gaming" => "game games fps frame rate frames stutter lag bottleneck benchmark compare performance record",
        "connection" => "internet network wifi router dns name lookup ping latency slow offline lag vpn proxy test cable ethernet speed web",
        "maintenance" => "drivers devices hardware system files repair",
        "changes" => "timeline before pc computer slow slowdown crash since when update driver installed recently happened problem",
        "settings" => "systemlens options preferences theme privacy data",
        _ => "", // A newer page names its own words in SearchWords.
    };

    partial void OnQueryChanged(string value) => Update();

    /// <param name="keep">Keeps what someone has chosen with the arrow keys, because only the list grew and not the question changed.</param>
    private void Update(bool keep = false)
    {
        string? before = keep && Selected != Results.FirstOrDefault() ? Selected?.Title : null;
        SearchResult[] found = [.. _index.Find(Query, _own)];
        var own = new Dictionary<SearchKind, int>();
        bool Fits(SearchResult result) => result.Kind < SearchKind.Game || (own[result.Kind] = own.GetValueOrDefault(result.Kind) + 1) <= MostOfOwn;
        HashSet<SearchResult> first = [.. found.Where(Fits).Take(Most)];
        first.UnionWith(found.Where(f => !first.Contains(f)).Take(Most - first.Count).ToArray());
        Results.Clear();
        foreach (SearchResult result in found.Where(first.Contains))
        {
            Results.Add(result);
        }

        Selected = Results.FirstOrDefault(r => r.Title == before) ?? Results.FirstOrDefault();
        ShowNote();
    }

    private void ShowNote() => Note = Results.Count > 0 ? _problem
        : _isReading ? "Still reading your sessions and apps."
        : "Nothing matches. Try a simpler word, such as memory or space." + (_problem is null ? "" : " " + _problem);
}
