using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Changes;
using SystemLens.Core.Connection;
using SystemLens.Core.Devices;
using SystemLens.Core.Features;
using SystemLens.Core.History;
using SystemLens.Core.Machine;
using SystemLens.Core.Repair;
using SystemLens.Core.Settings;
using SystemLens.Core.Recovery;
using SystemLens.Core.Storage;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.Demo;

/// <summary>
/// A made-up PC for screenshots, design work and trying the app without touching anything. It reads nothing
/// from the real computer, and the window always says that it is a demo.
/// </summary>
internal static class DemoMachine
{
    private const long GB = 1L << 30;
    private const long MB = 1L << 20;

    public static AppServices Create(Dispatcher dispatcher)
    {
        string folder = Directory.CreateTempSubdirectory("systemlens-demo-").FullName;
        var history = new HistoryStore(Path.Combine(folder, "history.db"));
        history.SetSetting(MonitorService.AppsSetting, "on"); // So that the page has something to show.
        var disk = new DemoDisk();
        var startup = new DemoStartup();
        var packages = new DemoStorePackages();
        var settings = new DemoSettings();
        var apps = new DemoApps(packages);
        var ownStartup = new DemoOwnStartup();
        var telemetry = new DemoTelemetry();
        var services = new DemoServices(telemetry);
        var tasks = new DemoTasks(telemetry);
        var tuner = new DemoTuner();
        var features = new DemoFeatures();
        var names = new DemoNameServers();
        var machine = new Data(disk, startup, apps, packages);
        apps.OnThisPc = machine.ReadApps;
        IStepHandler[] handlers =
        [
            new DemoRecycleHandler(disk),
            new DemoMoveHandler(disk),
            new DemoDeleteHandler(disk),
            new Windows.Actions.StartupStepHandler(startup),
            new UpdateStepHandler(apps),
            new InstallStepHandler(apps),
            new RemoveAppStepHandler(packages, PreinstalledCatalog.Load()),
            new UninstallStepHandler(apps, packages, PreinstalledCatalog.Load()),
            new SettingStepHandler(settings, SettingsCatalog.Load()),
            new AutoStartStepHandler(ownStartup),
            new Core.Services.ServiceStepHandler(services),
            new TuneStepHandler(tasks, tuner),
            new FeatureStepHandler(features, FeatureCatalog.Load()),
            new RepairStepHandler([.. Enum.GetValues<RepairKind>().Select(k => new DemoRepair(k))]),
            new NameServerStepHandler(names, NameServerCatalog.Load()),
        ];
        IStepHandler[] ending = [new EndTaskStepHandler(tasks), new RestartExplorerStepHandler(tasks)];
        var monitor = new MonitorService(telemetry, history, dispatcher, tasks.Describe);
        foreach (SystemSample sample in telemetry.Past(150))
        {
            monitor.Feed(sample);
        }

        history.Batch(() => FillHistory(history));
        DemoTrials.Fill(history, DateTimeOffset.Now);
        DemoGameRecorder.Fill(history, DateTimeOffset.Now);
        DemoAppUse.Fill(history, DateOnly.FromDateTime(DateTime.Now));
        var made = new AppServices
        {
            IsDemo = true,
            DataFolder = folder,
            Machine = machine,
            Directories = disk,
            Content = disk,
            Repositories = new DemoRepositories(),
            AppSource = apps,
            StorePackages = packages,
            WindowsSettings = settings,
            ListPlaces = new DemoListPlaces(folder),
            GameRecorder = new DemoGameRecorder(telemetry),
            Connection = new DemoConnection(),
            Trials = new DemoTrials(),
            KnownFolders = PackageCaches.WithToolFolders(new Dictionary<string, string> { ["LocalAppData"] = DemoDisk.LocalAppData, ["UserProfile"] = DemoDisk.Profile, ["Windows"] = @"C:\Windows", ["SystemDrive"] = "C:" }, _ => null),
            History = history,
            Executor = new ActionExecutor(handlers, history),
            Quick = new ActionExecutor(ending, history, atOnce: 8),
            Processes = tasks,
            Performance = new Lazy<Core.Telemetry.IPerformanceSource>(() => new DemoPerformance()),
            ServiceControl = services,
            WindowsFeatures = features,
            NameServers = names,
            Tasks = tasks,
            Tuner = tuner,
            Users = new DemoUsers(),
            Rights = new DemoRights(),
            Plans = new PlanFactory([.. handlers, .. ending]),
            Monitor = monitor,
            Auto = new AutoRecording(ownStartup, new DemoBackground(ownStartup), history, () => DemoGames.All, DemoGames.AntiCheatIn, _ => null),
        };
        DemoSnapshots.Fill(made, DateTimeOffset.Now);
        return made;
    }

    private static void FillHistory(HistoryStore history)
    {
        var random = new Random(11);
        DateTimeOffset now = DateTimeOffset.Now;
        long free = 461 * GB;
        for (int day = 45; day >= 0; day--)
        {
            free += (long)((random.NextDouble() - 0.62) * 3 * GB) - (day == 20 ? 41 * GB : 0);
            history.AddVolume(new VolumeRecord(DateOnly.FromDateTime(now.LocalDateTime.AddDays(-day)), @"C:\", 930 * GB, day == 0 ? Data.FreeBytes : free));
        }

        // Earlier evenings, so that the app knows what is usual here. On one of them a copy keeps the disk busy.
        for (int day = 9; day >= 2; day--)
        {
            DateTimeOffset evening = new DateTimeOffset(now.LocalDateTime.Date.AddDays(-day)).AddHours(18);
            for (int minute = 0; minute < 150; minute++)
            {
                double disk = day == 4 && minute is >= 40 and < 66 ? 96 + (random.NextDouble() * 4) : random.NextDouble() * 12;
                history.AddMinute(new MinuteRecord(evening.AddMinutes(minute), 9 + (random.NextDouble() * 14), 46 + (random.NextDouble() * 8), disk, 4 + (random.NextDouble() * 6)));
            }
        }

        // What an earlier look noticed. The first look of the demo then starts from the demo PC as it is.
        history.SetSetting("changes.since", now.AddDays(-24).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        foreach (NoticedChange change in new NoticedChange[]
        {
            new(StatePart.Startup, "UserRegistry/Game Launcher", "Game Launcher", NoticedAct.Added, null, null, now.AddDays(-12).AddHours(-3), now.AddDays(-12)),
            new(StatePart.Settings, "explorer-extensions", "File name extensions", NoticedAct.Changed, "Hidden", "Shown", now.AddDays(-16).AddHours(-20), now.AddDays(-15)),
            new(StatePart.Apps, "Desktop/Coupon Helper", "Coupon Helper", NoticedAct.Removed, "2.3", null, now.AddDays(-18).AddHours(-2), now.AddDays(-18)),
        })
        {
            history.AddNoticed(change.Until, JsonSerializer.Serialize(change));
        }

        for (int minute = 1439; minute > 0; minute--)
        {
            DateTimeOffset at = now.AddMinutes(-minute);
            if (at.Hour is >= 1 and < 8)
            {
                continue;
            }

            double wave = Math.Sin(minute / 47.0) + Math.Sin(minute / 13.0);
            history.AddMinute(new MinuteRecord(at, Math.Clamp(14 + (8 * wave) + (random.NextDouble() * 9), 1, 100), 47 + (6 * Math.Sin(minute / 160.0)), Math.Clamp((5 * wave) + (random.NextDouble() * 8), 0, 100), Math.Clamp(at.Hour is 20 or 21 ? 88 + (random.NextDouble() * 9) : 4 + (random.NextDouble() * 6), 0, 100)));
        }
    }

    private sealed class Data(DemoDisk disk, DemoStartup startup, DemoApps added, DemoStorePackages packages) : IMachineData
    {
        public const long FreeBytes = DemoDisk.FreeOnC;

        /// <summary>One moment for everything that is some time ago, so that the times between do not drift while the demo is open.</summary>
        private readonly DateTimeOffset _now = DateTimeOffset.Now;

        public MachineProfile ReadProfile() => new()
        {
            OperatingSystem = new OperatingSystemInfo("Windows 11 Home", "25H2", 26200, 7462, "x64", DateTimeOffset.Now.AddDays(-412), DateTimeOffset.Now.AddDays(-3).AddHours(-5)),
            Processor = new ProcessorInfo("Example 8-Core Processor", 8, 16, 3800) { SecondCacheBytes = 8L << 20, ThirdCacheBytes = 32L << 20, IsVirtualizationOn = true },
            MemoryModules = [new MemoryModule("DIMM A2", 16 * GB, 6000, 6000, null), new MemoryModule("DIMM B2", 16 * GB, 6000, 6000, null)],
            MemorySlots = 4,
            TotalMemoryBytes = 32 * GB,
            Graphics = [new GraphicsAdapter("Example Graphics 12 GB", 12 * GB, "32.0.15.9144", DateTimeOffset.Now.AddDays(-38))],
            Displays = [new DisplayInfo("Main display", 2560, 1440, 60, 165, true), new DisplayInfo("Display 2", 1920, 1080, 60, 60, false)],
            Drives = [new PhysicalDrive("Example NVMe 1TB", DriveMedia.SolidState, "NVMe", 1000204886016, DriveHealth.Healthy) { Number = 0 }, new PhysicalDrive("Example HDD 2TB", DriveMedia.HardDisk, "SATA", 2000398934016, DriveHealth.Healthy) { Number = 1 }],
            Volumes = ReadVolumes(),
            Motherboard = "Example B650 Board",
            Firmware = "Example 2.10",
            SystemModel = "Example Desktop",
        };

        public IReadOnlyList<VolumeInfo> ReadVolumes() =>
        [
            new VolumeInfo(@"C:\", "", "NTFS", 930 * GB, disk.FreeBytes(@"C:\"), true),
            new VolumeInfo(@"D:\", "Archive", "NTFS", 1863 * GB, disk.FreeBytes(@"D:\"), false),
            new VolumeInfo(@"E:\", "USB stick", "exFAT", DemoDisk.StickBytes, disk.FreeBytes(@"E:\"), false),
        ];

        public IReadOnlyList<StabilityEvent> ReadStability()
        {
            DateTimeOffset now = _now;
            return
            [
                new StabilityEvent(now.AddHours(-7), StabilityKind.AppCrash, "PhotoStudio.exe", "Failed in rawcodec.dll"),
                new StabilityEvent(now.AddDays(-2).AddHours(-3), StabilityKind.AppCrash, "PhotoStudio.exe", "Failed in rawcodec.dll"),
                new StabilityEvent(now.AddDays(-3).AddHours(-6), StabilityKind.UnexpectedShutdown, null, null),
                new StabilityEvent(now.AddDays(-5), StabilityKind.AppHang, "Launcher.exe", null),
                new StabilityEvent(now.AddDays(-6).AddHours(-1), StabilityKind.AppCrash, "PhotoStudio.exe", "Failed in rawcodec.dll"),
                new StabilityEvent(now.AddDays(-9).AddHours(-4), StabilityKind.AppCrash, "PhotoStudio.exe", "Failed in rawcodec.dll"),
            ];
        }

        /// <summary>Two hours before Photo Studio crashes for the first time.</summary>
        private DateTimeOffset StudioUpdated => _now.AddDays(-9).AddHours(-6);

        public IReadOnlyList<StartupEntry> ReadStartup() => startup.Entries();

        public IReadOnlyList<InstalledApp> ReadApps()
        {
            DateOnly today = DateOnly.FromDateTime(DateTime.Now);
            InstalledApp App(string name, string publisher, string version, long? megabytes, int days, AppKind kind = AppKind.Desktop, bool system = false) =>
                new(name, name, publisher, version, megabytes * MB, today.AddDays(-days), kind, null, system) { Entry = "machine\\" + name };
            InstalledApp[] apps =
            [
                App("Archive Tool", "Example Software", "24.9", 6, 310),

                App("Chat", "Example Social", "1.0.9214", 412, 45),
                App("Cloud Drive", "Example Cloud", "118.0.2", 356, 402),
                App("Code Editor", "Example Dev Tools", "1.107.0", 398, 12),
                App("Game Launcher", "Example Games", "3.42.1", 1240, 220),

                App("Photo Studio", "Example Imaging", "15.1.0", 3890, (today.DayNumber - DateOnly.FromDateTime(StudioUpdated.DateTime).DayNumber)),
                App("Star Courier", "Example Games", "2.1.4", 88400, 20),
                App("Visual C++ 2015-2022 Redistributable (x64)", "Microsoft Corporation", "14.44.35211", 21, 220),
                App("Web Browser", "Example Web", "143.0", 610, 400),
                App("Driver Helper Service", "Example Hardware", "4.1", 18, 400, system: true),
                .. packages.Apps().Select(p => App(p.Name, p.Publisher!, p.Version, null, 412, AppKind.Store) with { Id = p.FamilyName, Entry = p.FamilyName }),
                .. added.Added().Select(a => App(a.Name, a.Publisher, a.Version, null, 0)),
            ];
            return [.. apps.Where(a => a.Kind == AppKind.Store || !added.IsGone(a.Name)).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
        }

        public bool IsRestartPending() => true;

        public IReadOnlyList<DeviceInfo> ReadDevices() => DemoDevices.All(_now);

        public WindowsRecords ReadChanges()
        {
            DateTimeOffset now = _now;
            DateTimeOffset since = now.AddDays(-83);
            IReadOnlyList<StabilityEvent> problems = ReadStability();
            DateTimeOffset studio = StudioUpdated;
            return new WindowsRecords
            {
                Updates = new(
                [
                    .. Enumerable.Range(0, 30).Select(d => new UpdateRecord(now.AddDays(-d).AddHours(-2), "Security Intelligence Update for Microsoft Defender Antivirus - KB2267602 (Version 1.455." + (900 - (d * 7)) + ".0) - Current Channel (Broad)", false)),
                    new UpdateRecord(now.AddDays(-19).AddHours(-3), "2026-12 Cumulative Update for Windows 11 (KB5000001) (26200.7462)", false),
                    new UpdateRecord(now.AddDays(-19).AddHours(-2.8), "2026-12 Cumulative Update for .NET Framework (KB5000002)", false),
                    new UpdateRecord(now.AddDays(-4).AddHours(-1), "9EXAMPLE0002-Microsoft.BingWeather", true),
                ], since),
                Installers = new(
                [
                    new InstallerRecord(studio, InstallerAct.Installed, "Photo Studio", "15.1.0"),
                    new InstallerRecord(studio.AddSeconds(50), InstallerAct.Removed, "Photo Studio", "15.0.4"),
                    new InstallerRecord(now.AddDays(-20), InstallerAct.Installed, "Star Courier", "2.1.4"),
                ], now.AddDays(-61)),
                Apps = new(ReadApps()),
                Drivers = new(
                [
                    new DriverRecord("Example Graphics 12 GB", "oem7.inf", "32.0.15.9144", now.AddDays(-14).AddHours(-2), now.AddDays(-410)),
                    new DriverRecord("Example Graphics Audio", "oem8.inf", "1.4.3.2", now.AddDays(-14).AddHours(-1.95), now.AddDays(-410)),
                    new DriverRecord("Example USB Headset", "oem11.inf", "5.12", now.AddDays(-26), now.AddDays(-26)),
                ]),
                Clock = new([], since),
                AppFailures = new([.. problems.Where(p => p.AppName is not null)], now.AddDays(-61)),
                Shutdowns = new([.. problems.Where(p => p.AppName is null)], since),
            };
        }
    }
}

internal sealed class DemoApps(DemoStorePackages packages) : IAppSource, IDesktopApps
{
    /// <summary>The names of what was uninstalled.</summary>
    private readonly HashSet<string> _gone = [];

    /// <summary>Every app of the demo PC, for looking one up by its entry.</summary>
    public Func<IReadOnlyList<InstalledApp>> OnThisPc { get; set; } = () => [];

    public bool IsGone(string name) => _gone.Contains(name);

    DesktopApp? IDesktopApps.Find(string entry) => OnThisPc().FirstOrDefault(a => a.Entry == entry) is { } app ? new DesktopApp(app.Name, app.Version, null) : null;

    public string? Uninstall(string entry, IProgress<string> activity, CancellationToken cancellation)
    {
        activity.Report("Uninstalling");
        Thread.Sleep(250);
        _gone.Add(OnThisPc().Single(a => a.Entry == entry).Name);
        return null;
    }

    private static readonly PublisherAgreement[] Terms = [new("Terms of use", "", "https://example.com/terms")];

    private static readonly AppCatalogue Catalogue = AppCatalogue.Load();

    private readonly Dictionary<string, AppUpdate> _available = new AppUpdate[]
    {
        new("ExampleSoftware.ArchiveTool", "Archive Tool", "Example Software", "24.9", "25.1") { License = "LGPL-2.1", ReleaseNotesUrl = "https://example.com/archive/25.1", AsksForAdmin = true },
        new("ExampleDevTools.CodeEditor", "Code Editor", "Example Dev Tools", "1.107.0", "1.108.1") { License = "MIT", ReleaseNotesUrl = "https://example.com/editor/1.108" },
        new("ExampleGames.GameLauncher", "Game Launcher", "Example Games", "3.42.1", "3.44.0") { License = "Proprietary", AsksForAdmin = true },
        new("ExampleImaging.PhotoStudio", "Photo Studio", "Example Imaging", "15.1.0", "15.2.3") { License = "Proprietary", AsksForAdmin = true, Agreements = Terms },
    }.ToDictionary(u => u.PackageId);

    private readonly AppOffer[] _catalogue =
    [
        new("ExampleSoftware.NoteTaker", "Note Taker", "Example Software", "8.2.1") { License = "GPL-3.0", HomePage = "https://example.com/notes", Description = "A light text editor for notes and code, with tabs and search across files." },
        new("ExampleOffice.Notebook", "Notebook", "Example Office", "2026.11") { License = "Proprietary", HomePage = "https://example.com/notebook", Description = "Notes with drawings and pictures, shared between your devices through an account.", AsksForAdmin = true },
        new("ExampleAudio.VoiceNotes", "Voice Notes", "Example Audio", "3.0.4") { License = "MIT", HomePage = "https://example.com/voice", Description = "Records your voice and turns it into text on this PC." },
        new("ExampleFinance.NoteReader", "Banknote Reader", "Example Finance", "1.9") { License = "Proprietary", Description = "Checks serial numbers of banknotes for shops.", AsksForAdmin = true, Agreements = Terms },
        new("ExampleDevTools.CodeEditor", "Code Editor", "Example Dev Tools", "1.108.1") { License = "MIT", HomePage = "https://example.com/editor", Description = "An editor for code, notes and settings files." },
        new("ExampleLab.NoteSync", "Note Sync", "Example Lab", "0.4.0") { License = "Apache-2.0", HomePage = "https://example.com/sync", Description = "Copies a folder of notes between two computers on the same network.", FitsThisPc = false },
        new("ExampleMedia.VideoPlayer", "Video Player", "Example Media", "4.0.2") { License = "GPL-2.0", HomePage = "https://example.com/player", Description = "Plays most video and music files.", AsksForAdmin = true },
    ];

    private readonly InstalledPackage[] _others =
    [
        new("ExampleSocial.Chat", "Chat", "1.0.9214", true),
        new("ExampleCloud.CloudDrive", "Cloud Drive", "118.0.2", true),
        new("ExampleWeb.WebBrowser", "Web Browser", "143.0", true),
        new("Microsoft.VCRedist.2015+.x64", "Visual C++ 2015-2022 Redistributable (x64)", "14.44.35211", true),
        new(@"ARP\Machine\X64\Star Courier", "Star Courier", "2.1.4", false),

    ];

    private readonly Dictionary<string, string> _installed = [];

    public IEnumerable<AppOffer> Added() => _installed.Keys.Where(id => !_available.ContainsKey(id)).Select(Offer).OfType<AppOffer>().Where(o => !IsGone(o.Name));

    public AppSearch Find(string words, CancellationToken cancellation)
    {
        cancellation.WaitHandle.WaitOne(200);
        cancellation.ThrowIfCancellationRequested();
        return new AppSearch(AppSearch.Rank(words, _catalogue.Where(o => (o.Name + o.Publisher + o.Description).Contains(words, StringComparison.OrdinalIgnoreCase)).Select(o => new FoundApp(o.PackageId, o.Name, InstalledVersion(o.PackageId)))), false);
    }

    public AppOffer Describe(string packageId, CancellationToken cancellation)
    {
        cancellation.WaitHandle.WaitOne(60);
        cancellation.ThrowIfCancellationRequested();
        return Offer(packageId) ?? throw new AppSourceException("It is not in the WinGet catalogue.") { IsNotFound = true };
    }

    /// <summary>The apps on the page Get apps are real, and what the demo says about their versions is not.</summary>
    private AppOffer? Offer(string packageId) => _catalogue.FirstOrDefault(o => o.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase))
        ?? (Catalogue.Find(packageId) is { } app ? new AppOffer(app.Id, app.Name, "Demo publisher", "1.0") { Description = app.What, AsksForAdmin = app.Id.Length % 2 == 0 } : null);

    public UpdateCheck Check(CancellationToken cancellation)
    {
        cancellation.WaitHandle.WaitOne(300);
        cancellation.ThrowIfCancellationRequested();
        return new UpdateCheck([.. _available.Values.Where(u => !IsGone(u.Name) && InstalledVersion(u.PackageId) != u.NewVersion)], 8, 11, DateTimeOffset.Now);
    }

    public IReadOnlyList<InstalledPackage> Installed(CancellationToken cancellation)
    {
        cancellation.WaitHandle.WaitOne(200);
        cancellation.ThrowIfCancellationRequested();
        return
        [
            .. _available.Values.Where(u => !IsGone(u.Name)).Select(u => new InstalledPackage(u.PackageId, u.Name, InstalledVersion(u.PackageId)!, true)),
            .. _others.Where(o => !IsGone(o.Name)),
            .. packages.Apps().Select(p => new InstalledPackage(@"MSIX\" + p.FullName, p.Name, p.Version, false)),
            .. Added().Select(o => new InstalledPackage(o.PackageId, o.Name, o.Version, true)),
        ];
    }

    public string? InstalledVersion(string packageId) => IsGone(NameOf(packageId)) ? null :
        _installed.GetValueOrDefault(packageId) ?? _available.GetValueOrDefault(packageId)?.InstalledVersion ?? _others.FirstOrDefault(o => o.PackageId == packageId)?.Version;

    private string NameOf(string packageId) => _available.GetValueOrDefault(packageId)?.Name ?? Offer(packageId)?.Name ?? _others.FirstOrDefault(o => o.PackageId == packageId)?.Name ?? packageId;

    public string? Update(string packageId, string version, IReadOnlyList<PublisherAgreement> agreed, IProgress<string> activity, CancellationToken cancellation) => Install(packageId, version, agreed, activity, cancellation);

    public string? Install(string packageId, string version, IReadOnlyList<PublisherAgreement> agreed, IProgress<string> activity, CancellationToken cancellation)
    {
        for (int part = 1; part <= 3; part++)
        {
            activity.Report($"Downloading, {part * 30} MB of 90 MB");
            cancellation.WaitHandle.WaitOne(80);
            cancellation.ThrowIfCancellationRequested();
        }

        activity.Report("Installing");
        Thread.Sleep(100);
        _installed[packageId] = version;
        _gone.Remove(NameOf(packageId));
        return null;
    }
}

/// <summary>Keeps lists in the demo's own folder and offers one that seems to come from another PC.</summary>
internal sealed class DemoListPlaces(string folder) : IListPlaces
{
    public string? ChooseNew(string suggestedName) => Path.Combine(folder, suggestedName);

    public string? ChooseSetup()
    {
        string path = Path.Combine(folder, "My old PC.json");
        File.WriteAllText(path, new Workstation("My old PC", ["Git.Git", "VideoLAN.VLC", "ExampleLab.NoteSync"], [new("explorer-extensions", 0), new("taskbar-search", 0), new("game-mode", 1), new("not-known-here", 1)], [new NotedTool("Python", "3.12")], ["Copy Documents and Pictures.", "Sign in to your accounts again."]).Write());
        return path;
    }

    public string? ChooseExisting()
    {
        string path = Path.Combine(folder, "Apps from my old PC.json");
        File.WriteAllText(path, """
            {
              "$schema": "https://aka.ms/winget-packages.schema.2.0.json",
              "Sources": [
                {
                  "SourceDetails": { "Name": "winget", "Identifier": "Microsoft.Winget.Source_8wekyb3d8bbwe", "Argument": "https://cdn.winget.microsoft.com/cache", "Type": "Microsoft.PreIndexed.Package" },
                  "Packages": [
                    { "PackageIdentifier": "ExampleAudio.VoiceNotes" },
                    { "PackageIdentifier": "ExampleDevTools.CodeEditor" },
                    { "PackageIdentifier": "ExampleFinance.NoteReader" },
                    { "PackageIdentifier": "ExampleLab.NoteSync" },
                    { "PackageIdentifier": "ExampleMedia.VideoPlayer" },
                    { "PackageIdentifier": "ExampleOffice.Notebook" },
                    { "PackageIdentifier": "ExampleOld.PaintBox" },
                    { "PackageIdentifier": "ExampleSoftware.NoteTaker" },
                    { "PackageIdentifier": "ExampleWeb.WebBrowser" }
                  ]
                },
                {
                  "SourceDetails": { "Name": "msstore", "Identifier": "StoreEdgeFD", "Argument": "https://storeedgefd.dsx.mp.microsoft.com/v9.0", "Type": "Microsoft.Rest" },
                  "Packages": [{ "PackageIdentifier": "9EXAMPLE0001" }]
                }
              ]
            }
            """);
        return path;
    }

    public string? ChooseProgram() => @"C:\Games\Tiny Racer\TinyRacer.exe";
}

/// <summary>As on most PCs: an administrator who runs programs without the rights.</summary>
internal sealed class DemoRights : Windows.Machine.IAdminRights
{
    public bool Has => false;
    public bool CanGet => true;
    public Windows.Machine.RightsAnswer StartAgain() => Windows.Machine.RightsAnswer.Failed;
}

internal sealed class DemoStartup : Windows.Machine.IStartupApprovals
{
    private readonly Dictionary<string, byte[]?> _values = new()
    {
        ["Cloud Drive"] = null,
        ["Chat"] = [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        ["Game Launcher"] = null,
        ["Music"] = StartupApproval.Disabled(DateTimeOffset.Now.AddDays(-40)),
        ["Audio Console"] = null,
        ["Old Scanner Tool"] = null,
    };

    public byte[]? Read(StartupSource source, string name) => _values.GetValueOrDefault(name);

    public void Write(StartupSource source, string name, byte[]? value) => _values[name] = value;

    public Windows.Machine.StartupTarget? Find(StartupSource source, string name) =>
        Entries().FirstOrDefault(e => e.Name == name) is { } entry ? new(entry.Command, entry.Command) : null;

    public IReadOnlyList<StartupEntry> Entries()
    {
        StartupEntry Entry(string name, string? publisher, StartupSource source, bool exists = true)
        {
            string path = $@"C:\Program Files\{name}\{name.Replace(" ", "", StringComparison.Ordinal)}.exe";
            return new StartupEntry(name, "\"" + path + "\" --background", path, publisher, source, _values[name]) { TargetExists = exists };
        }

        return
        [
            Entry("Audio Console", "Example Hardware", StartupSource.MachineRegistry),
            Entry("Chat", "Example Social", StartupSource.UserRegistry),
            Entry("Cloud Drive", "Example Cloud", StartupSource.UserRegistry),
            Entry("Game Launcher", "Example Games", StartupSource.UserRegistry),
            Entry("Music", "Example Audio", StartupSource.UserRegistry),
            Entry("Old Scanner Tool", null, StartupSource.UserRegistry, exists: false),
        ];
    }
}

internal sealed class DemoTelemetry : ITelemetrySource
{
    private const long GB = 1L << 30;
    private const long MB = 1L << 20;
    private readonly Random _random = new(5);
    private readonly DateTimeOffset _started = DateTimeOffset.Now;
    private double _t;

    /// <summary>The programs that were ended in the demo.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<int, byte> Ended { get; } = [];
    internal DateTimeOffset ExplorerStarted { get; set; } = DateTimeOffset.Now.AddHours(-3);
    internal IReadOnlyList<ProcessReading> Now => Processes(20, 5);

    public SystemSample Read(bool includeProcesses) => At(DateTimeOffset.UtcNow, includeProcesses);

    public IEnumerable<SystemSample> Past(int seconds)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        for (int i = seconds; i > 0; i--)
        {
            yield return At(now.AddSeconds(-i), i == 1);
        }
    }

    public void Dispose()
    {
    }

    private SystemSample At(DateTimeOffset at, bool processes)
    {
        _t++;
        double noise = _random.NextDouble();
        double cpu = Math.Clamp(16 + (7 * Math.Sin(_t / 9)) + (5 * Math.Sin(_t / 3.1)) + (noise * 6) + (_t % 53 < 4 ? 34 : 0), 2, 100);
        double disk = Math.Clamp((_t % 37 < 6 ? 46 : 3) + (noise * 9), 0, 100);
        double down = (_t % 41 < 14 ? 5.8 * MB : 0.12 * MB) * (0.8 + (noise * 0.4));
        return new SystemSample
        {
            At = at,
            CpuPercent = cpu,
            Memory = new MemoryReading(32 * GB, (long)((16.8 - (0.4 * Math.Sin(_t / 30))) * GB), (long)(21.4 * GB), 38 * GB, (long)(13.1 * GB)),
            DiskActivePercent = disk,
            DiskReadBytesPerSecond = disk * 1.9 * MB,
            DiskWriteBytesPerSecond = disk * 0.8 * MB,
            NetworkReceiveBytesPerSecond = down,
            NetworkSendBytesPerSecond = down * 0.07,
            GpuPercent = Math.Clamp(9 + (4 * Math.Sin(_t / 7)) + (noise * 5), 0, 100),
            BusiestCorePercent = Math.Clamp(cpu * 2.6, 0, 100),
            CpuSpeedPercent = 118 + (6 * noise),
            DiskMilliseconds = disk > 1 ? 0.2 + (disk / 60) : null,
            GpuMemoryBytes = (long)((2.1 + (0.2 * Math.Sin(_t / 11))) * GB),
            Processes = processes ? Processes(cpu, disk) : [],
        };
    }

    private List<ProcessReading> Processes(double cpu, double disk)
    {
        var list = new List<ProcessReading>();
        int id = 1200;
        void Add(string name, int count, double cpuShare, double megabytes, double diskShare = 0, double gpu = 0, double network = 0)
        {
            for (int i = 0; i < count; i++)
            {
                id += 44;
                if (Ended.ContainsKey(id))
                {
                    continue;
                }

                double part = count == 1 ? 1 : i == 0 ? 0.4 : 0.6 / (count - 1);
                list.Add(new ProcessReading(id, 1000, name, name == "explorer.exe" ? ExplorerStarted : _started.AddHours(-3).AddMinutes(-i), cpu * cpuShare * part, (long)(megabytes * part * MB), (long)(megabytes * part * 1.3 * MB), disk * diskShare * 1.8 * MB * part, gpu * part, 24, 610)
                {
                    NetworkBytesPerSecond = network * (0.8 + (cpu / 100)) * MB * part,
                    SessionId = name switch { "GameLauncher.exe" => DemoUsers.Sam, "svchost.exe" or "Memory Compression" or "MsMpEng.exe" or "SearchIndexer.exe" or "Registry" or "System" => 0, _ => DemoUsers.Alex },
                });
            }
        }

        Add("WebBrowser.exe", 14, 0.31, 3420, 0.12, 5, 0.9);
        Add("CodeEditor.exe", 9, 0.17, 2210, 0.2, 1);
        Add("PhotoStudio.exe", 1, 0.11, 1870, 0.35, 3);
        Add("Chat.exe", 6, 0.05, 780, 0.02, 1, 0.03);
        Add("svchost.exe", 78, 0.09, 940, 0.1, 0, 0.02);
        Add("Memory Compression", 1, 0, 612);
        Add("CloudDrive.exe", 2, 0.04, 312, 0.18, 0, 2.6);
        Add("dwm.exe", 1, 0.05, 188, 0, 4);
        Add("explorer.exe", 1, 0.03, 264, 0.01);
        Add("MsMpEng.exe", 1, 0.06, 296, 0.02);
        Add("GameLauncher.exe", 4, 0.02, 498);
        Add("StarCourier.exe", 1, 0.02, 1420, 0, 6);
        Add("SearchIndexer.exe", 1, 0.01, 74);
        Add("Registry", 1, 0, 148);
        Add("System", 1, 0.03, 1);
        Add("SystemLens.exe", 1, 0.01, 96);
        return list;
    }
}

/// <summary>Follows the same rules as the real one, on the made-up drive.</summary>
internal sealed class DemoMoveHandler(DemoDisk disk) : IMoveHandler
{
    private static readonly AppFolder[] Apps = [new("Star Courier", @"C:\Games\Star Courier")];
    private readonly PathGuard _guard = new([@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData", DemoDisk.Profile + @"\AppData"], [DemoDisk.Profile]);

    public Type StepType => typeof(MoveStep);
    public bool Exists(string path) => disk.Exists(path) || path.Length == 3;
    public bool IsOtherDrive(string path, string folder) => char.ToUpperInvariant(path[0]) != char.ToUpperInvariant(folder[0]);
    public long SpaceNeeded(MoveStep step) => step.Bytes;
    public long FreeBytes(string folder) => disk.FreeBytes(folder);
    public bool KeepsDetails(string folder) => !folder.StartsWith('E');
    public string? WhyFixed(string path) => MoveRules.WhyFixed(path, _guard, Apps);

    public StepState Observe(PlanStep step)
    {
        var move = (MoveStep)step;
        return disk.Exists(move.Path, exact: true) ? new StepState("old", Core.Formatting.Format.Bytes(move.Bytes))
            : disk.Exists(move.Destination, exact: true) ? new StepState("new", "In the new place")
            : new StepState("missing", "Not there");
    }

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == "new";

    public string? Refuse(PlanStep step)
    {
        var move = (MoveStep)step;
        string folder = Path.GetDirectoryName(move.Destination) ?? "";
        return MoveRules.Check(move, _guard, Apps)
            ?? (!Exists(folder) ? "The folder " + folder + " is not there."
                : !move.Path.Equals(move.Destination, StringComparison.OrdinalIgnoreCase) && Exists(move.Destination) ? "Something with this name is already there."
                : null);
    }

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var move = (MoveStep)step;
        Work(move, activity, cancellation);
        disk.Move(move.Path, move.Destination, move.Bytes);
        return new StepOutcome("demo");
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        var move = (MoveStep)step;
        Work(move, activity, cancellation);
        disk.Move(move.Destination, move.Path, move.Bytes);
    }

    private static void Work(MoveStep move, IProgress<string> activity, CancellationToken cancellation)
    {
        for (int part = 1; part <= (move.Copies ? 8 : 1); part++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (move.Copies)
            {
                activity.Report($"Copying, {Core.Formatting.Format.Bytes(move.Bytes * part / 8)} of {Core.Formatting.Format.Bytes(move.Bytes)}");
            }

            Thread.Sleep(60);
        }
    }
}

/// <summary>The made-up USB stick has no Recycle Bin, like a real one.</summary>
internal sealed class DemoRecycleHandler(DemoDisk disk) : IRecycleHandler
{
    public static bool HasBin(string path) => !path.StartsWith('E');

    private readonly PathGuard _guard = new([@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData"], [DemoDisk.Profile, DemoDisk.LocalAppData, DemoDisk.LocalAppData + @"\Temp"]);

    public Type StepType => typeof(RecycleStep);

    public bool? GoesToBin(string path) => HasBin(path);

    public StepState Observe(PlanStep step) => disk.Exists(step.Target)
        ? new StepState("there", Core.Formatting.Format.Bytes(((RecycleStep)step).Bytes))
        : new StepState("missing", "Not there");

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == "missing";
    public string? Refuse(PlanStep step) => _guard.Check(step.Target);

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        Thread.Sleep(120);
        disk.Hide(step.Target, true);
        return new StepOutcome("demo");
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) => disk.Hide(step.Target, false);
}

internal sealed class DemoDeleteHandler(DemoDisk disk) : IDeleteHandler
{
    private static readonly PathGuard Guard = new([], []);

    public Type StepType => typeof(DeleteStep);

    public DeleteStep? Look(string path)
    {
        if (!disk.Exists(path))
        {
            return null;
        }

        List<RawEntry> beside = [];
        disk.Read(Path.GetDirectoryName(path)!, beside);
        RawEntry entry = beside.First(e => e.Name.Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase));
        (long files, long bytes) = entry.IsDirectory ? Count(path) : (1, entry.LogicalBytes);
        return new DeleteStep(path, entry.IsDirectory, files, bytes) { Before = new StepState("there", $"{Core.Formatting.Format.Plural(files, "file", "files")}, {Core.Formatting.Format.Bytes(bytes)}") };
    }

    public StepState Observe(PlanStep step) => Look(step.Target)?.Before ?? new StepState("missing", "Not there");
    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == "missing";
    public string? Refuse(PlanStep step) => Guard.Check(step.Target) ?? (DemoRecycleHandler.HasBin(step.Target) ? "Windows can put this in the Recycle Bin, so SystemLens does not delete it for good." : null);

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        Thread.Sleep(120);
        disk.Delete(step.Target, ((DeleteStep)step).Bytes);
        return new StepOutcome(null);
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) => throw new IOException("It was deleted for good.");

    private (long Files, long Bytes) Count(string folder)
    {
        List<RawEntry> entries = [];
        disk.Read(folder, entries);
        (long files, long bytes) = (0, 0);
        foreach (RawEntry entry in entries)
        {
            (long f, long b) = entry.IsDirectory ? Count(Path.Combine(folder, entry.Name)) : (1, entry.LogicalBytes);
            (files, bytes) = (files + f, bytes + b);
        }

        return (files, bytes);
    }
}
