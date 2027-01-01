using System.IO;
using System.Windows.Threading;
using Microsoft.Win32;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Changes;
using SystemLens.Core.Connection;
using SystemLens.Core.Devices;
using SystemLens.Core.Diagnostics;
using SystemLens.Core.Experiments;
using SystemLens.Core.Features;
using SystemLens.Core.Gaming;
using SystemLens.Core.History;
using SystemLens.Core.Knowledge;
using SystemLens.Core.Machine;
using SystemLens.Core.Profiles;
using SystemLens.Core.Repair;
using SystemLens.Core.Repositories;
using SystemLens.Core.Services;
using SystemLens.Core.Settings;
using SystemLens.Core.Storage;
using SystemLens.Core.Telemetry;
using SystemLens.Windows.Actions;
using SystemLens.Windows.Apps;
using SystemLens.Windows.Connection;
using SystemLens.Windows.Experiments;
using SystemLens.Windows.Gaming;
using SystemLens.Windows.Machine;
using SystemLens.Windows.Repair;
using SystemLens.Windows.Settings;
using SystemLens.Windows.Storage;
using SystemLens.Windows.Telemetry;

namespace SystemLens.App.Services;

/// <summary>Slow, read-only questions about the PC. The demo supplies its own answers.</summary>
public interface IMachineData
{
    MachineProfile ReadProfile();
    IReadOnlyList<VolumeInfo> ReadVolumes();
    IReadOnlyList<StabilityEvent>? ReadStability();
    IReadOnlyList<StartupEntry> ReadStartup();
    IReadOnlyList<InstalledApp> ReadApps();
    bool IsRestartPending();

    /// <summary>Null when Windows does not give the list.</summary>
    IReadOnlyList<DeviceInfo>? ReadDevices();

    /// <summary>What Windows recorded about changes and problems. A part that cannot be read says so itself.</summary>
    WindowsRecords ReadChanges();
}

internal sealed class WindowsMachineData(IStartupApprovals approvals) : IMachineData
{
    public MachineProfile ReadProfile() => MachineProfileReader.Read();
    public IReadOnlyList<VolumeInfo> ReadVolumes() => MachineProfileReader.ReadVolumes();
    public IReadOnlyList<StabilityEvent>? ReadStability() => StabilityReader.Read(TimeSpan.FromDays(30));
    public IReadOnlyList<StartupEntry> ReadStartup() => StartupReader.Read(approvals);
    public IReadOnlyList<InstalledApp> ReadApps() => InstalledAppsReader.Read();
    public bool IsRestartPending() => MachineProfileReader.IsRestartPending();
    public IReadOnlyList<DeviceInfo>? ReadDevices() => DeviceReader.Read();
    public WindowsRecords ReadChanges() => ChangeReader.Read(TimelineBuilder.Period);
}

/// <summary>Asks where a list of apps is or should go. Null when the user changes their mind.</summary>
public interface IListPlaces
{
    string? ChooseNew(string suggestedName);
    string? ChooseExisting();

    /// <summary>The program file of a game.</summary>
    string? ChooseProgram();

    /// <summary>Where the setup of a PC goes.</summary>
    string? ChooseNewSetup(string suggestedName) => ChooseNew(suggestedName);
    string? ChooseSetup() => ChooseExisting();
}

internal sealed class ListDialogs : IListPlaces
{
    private const string Setups = "PC setup (*.json)|*.json";
    private const string Lists = "App list (*.json)|*.json";

    public string? ChooseNewSetup(string suggestedName)
    {
        var dialog = new SaveFileDialog { Title = "Save the setup of this PC", FileName = suggestedName, DefaultExt = ".json", Filter = Setups };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? ChooseSetup()
    {
        var dialog = new OpenFileDialog { Title = "Open a PC setup", Filter = Setups };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? ChooseNew(string suggestedName)
    {
        var dialog = new SaveFileDialog { Title = "Save the list of apps", FileName = suggestedName, DefaultExt = ".json", Filter = Lists };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? ChooseExisting()
    {
        var dialog = new OpenFileDialog { Title = "Open a list of apps", Filter = Lists + "|All files (*.*)|*.*" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? ChooseProgram()
    {
        var dialog = new OpenFileDialog { Title = "Choose the program of a game", Filter = "Programs (*.exe)|*.exe" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}

/// <summary>Everything the interface needs, wired once at start-up.</summary>
public sealed record AppServices : IDisposable
{
    public required bool IsDemo { get; init; }
    public required string DataFolder { get; init; }
    public required IMachineData Machine { get; init; }
    public required IDirectoryReader Directories { get; init; }
    public required IFileContent Content { get; init; }
    public required IRepositoryReader Repositories { get; init; }
    public required IAppSource AppSource { get; init; }
    public required IStorePackages StorePackages { get; init; }
    public required IWindowsSettings WindowsSettings { get; init; }
    public required IListPlaces ListPlaces { get; init; }
    public required IGameRecorder GameRecorder { get; init; }
    public required IConnectionProbe Connection { get; init; }
    public required ITrialRunner Trials { get; init; }
    public required IReadOnlyDictionary<string, string> KnownFolders { get; init; }
    public required HistoryStore History { get; init; }
    public required ActionExecutor Executor { get; init; }

    /// <summary>Only for ending tasks, so that this never waits for a long update. Everything else goes through <see cref="Executor"/>, one after the other.</summary>
    public required ActionExecutor Quick { get; init; }
    public required IProcessReader Processes { get; init; }
    /// <summary>Opened when somebody looks at the performance of one part.</summary>
    public required Lazy<IPerformanceSource> Performance { get; init; }
    public required IServiceControl ServiceControl { get; init; }
    public required IWindowsFeatures WindowsFeatures { get; init; }
    public required INameServers NameServers { get; init; }
    public required ITaskControl Tasks { get; init; }
    public required IProcessTuner Tuner { get; init; }
    public required IUserSessions Users { get; init; }
    public required IAdminRights Rights { get; init; }
    public required PlanFactory Plans { get; init; }
    public required MonitorService Monitor { get; init; }
    public required AutoRecording Auto { get; init; }

    /// <summary>Set when SystemLens runs with another account than the one that is signed in to Windows.</summary>
    public OtherAccount? OtherAccount { get; internal set; }

    public ChangeMemory Memory => field ??= new ChangeMemory(History);
    public ProfileSwitch Profiles => field ??= new ProfileSwitch(History, Executor, Settings, WindowsSettings);
    public KnowledgeBase Knowledge { get; } = KnowledgeBase.Load();
    public AppCatalogue Apps { get; } = AppCatalogue.Load();

    /// <summary>Read each time, because the settings can change while a page is open.</summary>
    public AppChoices AppChoices => AppChoices.Read(History.GetSetting);
    public CleanupCatalog Cleanup { get; } = CleanupCatalog.Load();
    public PreinstalledCatalog Preinstalled { get; } = PreinstalledCatalog.Load();
    public ServiceCatalog ServiceList { get; } = ServiceCatalog.Load();
    public SettingsCatalog Settings { get; } = SettingsCatalog.Load();
    public FeatureCatalog FeatureList { get; } = FeatureCatalog.Load();
    public NameServerCatalog NameServerList { get; } = NameServerCatalog.Load();
    public ProfileCatalog ProfileList { get; } = ProfileCatalog.Load();
    public DiagnosticEngine Diagnostics { get; } = DiagnosticEngine.CreateDefault();
    public HiddenFindings HiddenFindings => new(History);

    public StorageScanner CreateScanner() => new(Directories);

    /// <summary>The same services with other answers, so tests can make readings fail.</summary>
    internal AppServices With(IMachineData machine) => this with { Machine = machine };

    internal AppServices With(IListPlaces places) => this with { ListPlaces = places };

    /// <param name="mayStartAnew">Asked when the history file is damaged, with the name the old file would get.</param>
    public static AppServices CreateReal(Dispatcher dispatcher, Func<string, bool> mayStartAnew)
    {
        string folder = DataPlace.Create();
        HistoryStore history = HistoryStore.Open(Path.Combine(folder, DataPlace.HistoryFile), DateTimeOffset.UtcNow, mayStartAnew);
        var approvals = new RegistryStartupApprovals();
        var apps = new WinGetSource();
        var packages = new StorePackages();
        var settings = new WindowsSettings();
        var directories = new WindowsDirectoryReader();
        var content = new SharedFileContent();
        var ownStartup = new OwnStartup(Environment.ProcessPath!);
        var libraries = new GameLibraries(Core.Gaming.Automatic.GameCatalog.Load());
        var rights = new AdminRights();
        var windowsServices = new WindowsServices();
        var features = new WindowsFeatures();
        var names = new NameServers();
        var tasks = new WindowsTasks();
        var tuner = new WindowsTuner();
        IStepHandler[] handlers =
        [
            new RecycleStepHandler(RecycleStepHandler.CreateGuard(), InstalledAppsReader.ReadFolders),
            new MoveStepHandler(MoveStepHandler.CreateGuard(), InstalledAppsReader.ReadFolders),
            new DeleteStepHandler(MoveStepHandler.CreateGuard(), InstalledAppsReader.ReadFolders, RecycleStepHandler.AsksForBin),
            new StartupStepHandler(approvals, isAdministrator: rights.Has),
            new UpdateStepHandler(apps),
            new InstallStepHandler(apps),
            new RemoveAppStepHandler(packages, PreinstalledCatalog.Load()),
            new UninstallStepHandler(new DesktopApps(), packages, PreinstalledCatalog.Load()),
            new SettingStepHandler(settings, SettingsCatalog.Load()),
            new AutoStartStepHandler(ownStartup),
            new ServiceStepHandler(windowsServices),
            new TuneStepHandler(tasks, tuner),
            new FeatureStepHandler(features, FeatureCatalog.Load()),
            new RepairStepHandler([new NetworkRepair(names), new UpdateRepair(windowsServices), new FilesRepair(), new WinGetRepair(packages, WinGetSource.Ask)]),
            new NameServerStepHandler(names, NameServerCatalog.Load()),
        ];
        IStepHandler[] ending = [new EndTaskStepHandler(tasks), new RestartExplorerStepHandler(tasks)];
        return new AppServices
        {
            IsDemo = false,
            DataFolder = folder,
            Machine = new WindowsMachineData(approvals),
            Directories = directories,
            Content = content,
            Repositories = new RepositoryReader(directories, content, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
            AppSource = apps,
            StorePackages = packages,
            WindowsSettings = settings,
            ListPlaces = new ListDialogs(),
            GameRecorder = new GameRecorder(),
            Connection = new ConnectionProbe(),
            Trials = new TrialRunner(new ConnectionProbe()),
            KnownFolders = Windows.Storage.KnownFolders.ForCatalog(),
            History = history,
            Executor = new ActionExecutor(handlers, history),
            Quick = new ActionExecutor(ending, history, atOnce: 8),
            Processes = tasks,
            Performance = new Lazy<IPerformanceSource>(() => new WindowsPerformanceSource()),
            ServiceControl = windowsServices,
            WindowsFeatures = features,
            NameServers = names,
            Tasks = tasks,
            Tuner = tuner,
            Users = new UserSessions(),
            Rights = rights,
            Plans = new PlanFactory([.. handlers, .. ending]),
            Monitor = new MonitorService(new WindowsTelemetrySource(), history, dispatcher, tasks.Describe),
            Auto = new AutoRecording(ownStartup, new BackgroundPart(), history, libraries.Read, libraries.AntiCheatIn, GameWatch.PathOf),
            OtherAccount = AccountReader.Read(),
        };
    }

    public void Dispose()
    {
        Monitor.Dispose();
        if (Performance.IsValueCreated)
        {
            Performance.Value.Dispose();
        }

        Executor.Dispose();
        Quick.Dispose();
        History.Dispose();
    }
}

/// <summary>Samples in the background and hands results to the interface. Slows down when the window is not in view.</summary>
/// <param name="describe">Finds out what the makers call their programs.</param>
public sealed class MonitorService(ITelemetrySource source, HistoryStore history, Dispatcher dispatcher, Func<IReadOnlyList<ProcessReading>, IReadOnlyDictionary<int, ProcessFacts>> describe) : IDisposable
{
    public const string RecordSetting = "history.record";

    /// <summary>"on" when what each app uses may be kept. Off as delivered, because it holds the names of apps.</summary>
    public const string AppsSetting = "history.apps";
    private const int BackgroundTicksPerMinute = 12;
    public static readonly TimeSpan ActiveInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromSeconds(5);
    private readonly CancellationTokenSource _stop = new();
    private readonly MinuteAggregator _minutes = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private Task? _loop;
    private volatile bool _inView = true;
    private volatile bool _wantsNetwork;
    private volatile bool _keepsApps = history.GetSetting(AppsSetting) == "on";
    private readonly Lock _appsGate = new();
    private AppUseCounter _apps = new();
    private IReadOnlyList<ProcessReading> _counted = [];
    private volatile string? _readFailure;
    private volatile string? _saveFailure;

    /// <summary>Raised on the interface thread.</summary>
    public event EventHandler? Sampled;

    public SampleHistory Samples { get; } = new(300);

    /// <summary>Refreshed every second sample while in view, because it is the most expensive reading.</summary>
    public IReadOnlyList<ProcessReading> Processes { get; private set; } = [];

    /// <summary>Set when readings stop or cannot be saved, so the interface can say so instead of showing old numbers as live.</summary>
    public string? Failure => _readFailure is { } read ? "Live readings stopped. " + read : _saveFailure is { } save ? "Activity is not being saved to History. " + save : null;

    public bool IsRecording { get; set; } = history.GetSetting(RecordSetting) != "off";

    public bool KeepsApps
    {
        get => _keepsApps;
        set
        {
            _keepsApps = value;
            history.SetSetting(AppsSetting, value ? "on" : "off");
        }
    }

    public bool InView
    {
        get => _inView;
        set
        {
            _inView = value;
            if (value && _wake.CurrentCount == 0)
            {
                _wake.Release();
            }
        }
    }

    /// <summary>Somebody looks at the list of apps. Only then does Windows write down what each of them does on the network.</summary>
    public bool WantsNetwork { get => _wantsNetwork; set => _wantsNetwork = value; }

    public void Start() => _loop ??= Task.Run(RunAsync);

    /// <summary>For the demo, which fills the charts before the window opens.</summary>
    public void Feed(SystemSample sample)
    {
        Samples.Add(sample);
        if (sample.Processes.Count > 0)
        {
            Processes = sample.Processes;
        }

        Sampled?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // Cancellation is the expected way for the loop to end.
        }

        source.Dispose();
        _stop.Dispose();
        _wake.Dispose();
    }

    private async Task RunAsync()
    {
        for (long tick = 0; !_stop.IsCancellationRequested; tick++)
        {
            try
            {
                source.MeasureNetwork(_inView && _wantsNetwork);
                SystemSample sample = source.Read(includeProcesses: _inView ? tick % 2 == 0 : _keepsApps && tick % BackgroundTicksPerMinute == 0);
                Samples.Add(sample);
                _readFailure = null;
                CountApps(sample);
                _minutes.SecondsApart = (_inView ? ActiveInterval : BackgroundInterval).TotalSeconds;
                if (_minutes.Add(sample) is { } minute)
                {
                    Save(minute);
                }

                _ = dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    if (sample.Processes.Count > 0)
                    {
                        Processes = sample.Processes;
                    }

                    Sampled?.Invoke(this, EventArgs.Empty);
                });
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
            {
                // Any kind of failure must be shown. A loop that ended quietly would leave old numbers looking live.
                _readFailure = ex.Message;
                _ = dispatcher.BeginInvoke(DispatcherPriority.Background, () => Sampled?.Invoke(this, EventArgs.Empty));
            }

            try
            {
                // Coming back into view ends a long pause early.
                await _wake.WaitAsync(_inView ? ActiveInterval : BackgroundInterval, _stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Erases what was measured, also what was counted since the last minute was written.</summary>
    public void EraseMeasurements()
    {
        lock (_appsGate)
        {
            (_apps, _counted) = (new AppUseCounter(), []);
            history.ClearMeasurements();
        }
    }

    internal void CountApps(SystemSample sample)
    {
        lock (_appsGate)
        {
            if (!_keepsApps)
            {
                (_apps, _counted) = (new AppUseCounter(), []); // What was used meanwhile does not count later either.
            }
            else if (sample.Processes.Count > 0)
            {
                _apps.Add(sample.Processes, sample.At);
                _counted = sample.Processes;
            }
        }
    }

    internal void SaveApps()
    {
        using Lock.Scope _ = _appsGate.EnterScope();
        IReadOnlyDictionary<int, ProcessFacts> facts = describe(_counted);
        ILookup<string, string?> titles = _counted.ToLookup(p => p.Name, p => facts.GetValueOrDefault(p.Id)?.Title, StringComparer.OrdinalIgnoreCase);
        history.AddAppUses(DateOnly.FromDateTime(DateTime.Now), _apps.Take(program => titles[program].FirstOrDefault(t => t is not null)));
    }

    private void Save(MinuteRecord minute)
    {
        try
        {
            if (IsRecording)
            {
                history.AddMinute(minute);
                if (_minutes.Load is { } load)
                {
                    history.AddLoad(load);
                }
            }

            if (_keepsApps)
            {
                SaveApps();
            }

            _saveFailure = null;
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidOperationException)
        {
            _saveFailure = ex.Message;
        }
    }
}
