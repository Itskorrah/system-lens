using System.Diagnostics;
using SystemLens.Core.Gaming;
using SystemLens.Core.History;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.Demo;

/// <summary>How a made-up game behaves.</summary>
/// <param name="Rate">What it could reach on average.</param>
/// <param name="Cap">It never goes above this, or null.</param>
/// <param name="StuttersPerMinute">How often a frame takes several times as long.</param>
/// <param name="Beside">Another app that is busy during most stutters and seldom otherwise.</param>
internal sealed record DemoScene(double Rate, double Graphics, double Thread, double? Cap = null, bool WaitsForDisplay = false, double StuttersPerMinute = 1, double? AwayFrom = null, string Driver = "32.0.15.9144", string Build = "25H2 (26200.7462)", double Temperature = 64, string? Beside = null);

/// <summary>Makes up recordings. A minute of demo recording takes two seconds, so that trying it is not a wait.</summary>
internal sealed class DemoGameRecorder(ITelemetrySource telemetry) : IGameRecorder
{
    private const double Speed = 30;
    private const int RefreshHertz = 60;
    private static readonly string[] WithoutWindow = ["svchost.exe", "Memory Compression", "dwm.exe", "MsMpEng.exe", "SearchIndexer.exe", "Registry", "System", "SystemLens.exe"];
    private static readonly DemoScene NewDriver = new(91, 98, 54);

    /// <summary>Tests and screenshots change this to show an account without the right.</summary>
    public FrameAccess Access { get; set; } = new(true);

    public FrameAccess CheckAccess() => Access;

    public IReadOnlySet<int> ProcessesWithWindow() => telemetry.Read(includeProcesses: true).Processes.Where(p => !WithoutWindow.Contains(p.Name)).Select(p => p.Id).ToHashSet();

    public IRecording Start(RunningApp app, Core.Machine.MachineProfile? machine) => new Running(app.Name, Access);

    /// <summary>Sessions from the last weeks. The graphics driver of the demo PC was updated between the first two pairs.</summary>
    public static void Fill(HistoryStore history, DateTimeOffset now)
    {
        void Add(string app, string name, double daysAgo, int seconds, DemoScene scene, string? problem = null)
        {
            RawSession raw = Make(app, now.AddDays(-daysAgo), seconds, daysAgo > 14 ? scene with { Driver = "32.0.15.9117" } : scene, (int)(daysAgo * 100));
            GameSession session = SessionBuilder.Build(problem is null ? raw : raw with { Frames = null, FramesProblem = problem });
            history.AddSession(app != "StarCourier.exe" ? session with { Name = name, Game = "Old Quest" }
                : session with { Name = name, Game = "Star Courier", Context = session.Context! with { GameBuild = daysAgo > 8 ? "1039871" : DemoGames.All[0].Build } });
        }

        void AddPlayTime(double daysAgo, int minutes) => history.AddSession(new GameSession
        {
            App = "ArenaRivals.exe",
            Game = "Arena Rivals",
            StartedAt = now.AddDays(-daysAgo),
            Seconds = (minutes * 60) + 95,
            CountedSeconds = minutes * 60,
            FramesProblem = "Only the play time of this game is recorded.",
            Timeline = [],
            IsPlayTimeOnly = true,
        });

        Add("StarCourier.exe", "", 52.3, 1260, new DemoScene(82.5, 98, 52, StuttersPerMinute: 2));
        foreach ((double daysAgo, double rate) in new[] { (24.3, 83.1), (21.2, 85.0), (17.6, 84.1), (11.4, 91.6), (9.2, 90.2), (7.1, 92.1) })
        {
            Add("StarCourier.exe", "", daysAgo, 240 + (int)(daysAgo * 7), (daysAgo > 14 ? new DemoScene(rate, 98, 52, StuttersPerMinute: 2) : NewDriver) with { Rate = rate });
        }

        AddPlayTime(17.2, 96);
        AddPlayTime(9.4, 143);
        AddPlayTime(3.1, 71);
        Add("StarCourier.exe", "", 19.1, 95, NewDriver, "Windows already ran as many recordings of this kind as it allows.");
        Add("StarCourier.exe", "Old driver", 15.2, 184, new DemoScene(84.2, 98, 52, StuttersPerMinute: 2));
        Add("StarCourier.exe", "Old driver", 15.18, 178, new DemoScene(83.5, 98, 52, StuttersPerMinute: 2));
        Add("StarCourier.exe", "New driver", 13.1, 181, NewDriver);
        Add("StarCourier.exe", "New driver", 13.08, 190, NewDriver with { Rate = 91.8 });
        Add("OldQuest.exe", "", 8.3, 312, new DemoScene(71, 48, 97, StuttersPerMinute: 7, AwayFrom: 140, Beside: "CloudDrive.exe"));
        Add("StarCourier.exe", "Fine textures", 5.2, 176, NewDriver with { Rate = 90.4 });
        Add("StarCourier.exe", "Vertical sync on", 2.1, 183, new DemoScene(91, 66, 41, RefreshHertz, WaitsForDisplay: true, StuttersPerMinute: 0.4));
        history.ReduceSessions(now);
        history.SetGameChoice(new Core.Gaming.Automatic.GameChoice(@"D:\Games\PuzzleBox\PuzzleBox.exe", "PuzzleBox", null));
    }

    internal static RawSession Make(string app, DateTimeOffset startedAt, double seconds, DemoScene scene, int seed)
    {
        var random = new Random(seed);
        var beside = new Random(seed);
        var stutters = new HashSet<int>();
        var frames = new List<Frame>();
        var load = new List<LoadReading>();
        for (double at = 0; at < seconds;)
        {
            double rate = scene.Rate * (1 + (0.07 * Math.Sin(at / 17)) + (0.04 * Math.Sin(at / 5.3)));
            double length = (1 + ((random.NextDouble() - 0.5) * 0.16) + (random.NextDouble() < 0.012 ? 0.45 : 0)) / rate;
            length = scene.Cap is { } cap ? Math.Max(1 / cap, length) : length;
            if (random.NextDouble() < scene.StuttersPerMinute / 60 * length)
            {
                length *= 3 + (random.NextDouble() * 5);
                stutters.Add((int)at);
            }

            // Without waiting for the display, a frame that comes less than a refresh before the next one is never seen.
            bool isDropped = !scene.WaitsForDisplay && length * RefreshHertz < random.NextDouble();
            double toNextRefresh = random.NextDouble() * 1000 / RefreshHertz;
            frames.Add(new Frame(at, 1, 1, FrameSource.Dxgi, scene.WaitsForDisplay ? (byte)1 : (byte)0)
            {
                CallMilliseconds = scene.WaitsForDisplay ? length * 1000 * 0.4 : scene.Graphics > 90 ? length * 1000 * 0.35 : 0.2,
                Fate = isDropped ? FrameFate.Dropped : FrameFate.Shown,
                Path = isDropped ? ScreenPath.Unknown : ScreenPath.Direct,
                DelayMilliseconds = isDropped ? null : toNextRefresh + (scene.Graphics > 90 ? 9 : 3) + (scene.WaitsForDisplay ? 1000.0 / RefreshHertz : 0),
            });
            at += length;
        }

        for (int second = 0; second < seconds; second++)
        {
            double Near(double percent, double spread) => Math.Clamp(percent + ((random.NextDouble() - 0.5) * spread), 0, 100);
            double graphics = Near(scene.Graphics, 3);
            double thread = Near(scene.Thread, 5);
            double warm = 1 - Math.Exp(-second / 45.0);
            double Around(double value, double spread) => value + ((random.NextDouble() - 0.5) * spread);
            bool loads = random.NextDouble() < 0.06;
            List<OtherUse> others = beside.NextDouble() < 0.02 ? [new("WebBrowser.exe", 6 + (beside.NextDouble() * 4), 2, 1)] : [];
            if (scene.Beside is { } busy && beside.NextDouble() < (stutters.Contains(second - 1) ? 0.7 : 0.05))
            {
                others.Add(new(busy, 9 + (beside.NextDouble() * 9), 0, 60 + (beside.NextDouble() * 90)));
            }

            load.Add(new LoadReading
            {
                At = second,
                GraphicsPercent = graphics,
                AppGraphicsPercent = Math.Max(0, graphics - 2),
                ProcessorPercent = Near((scene.Thread / 3) + 6, 6),
                BusiestThreadPercent = thread,
                MemoryAvailableBytes = 12L << 30,
                MemoryTotalBytes = 32L << 30,
                PagesReadPerSecond = random.NextDouble() * 20,
                VideoMemoryUsedBytes = (long)(8.1 * (1L << 30)),
                RefreshHertz = RefreshHertz,
                Others = second == 0 ? null : others,
                Detail = new LoadDetail
                {
                    GraphicsMegahertz = Around(2100 + (scene.Graphics * 5), 40),
                    GraphicsMemoryMegahertz = 2250,
                    Temperature = 42 + ((scene.Temperature - 42) * warm),
                    HotSpot = 50 + ((scene.Temperature - 37) * warm),
                    MemoryTemperature = 48 + ((scene.Temperature - 34) * warm),
                    FanRpm = Around(700 + (900 * warm), 30),
                    FanPercent = Around(20 + (28 * warm), 1),
                    Watts = Around(scene.Graphics * 2.1, 9),
                    PowerPercent = Around(scene.Graphics * 0.98, 3),
                    Slowdown = graphics > 97 ? Slowdown.Power : Slowdown.None,
                    VideoMemoryMegabytes = Around(8300, 60),
                    SharedMemoryMegabytes = Around(420, 10),
                    AppVideoMemoryMegabytes = Around(7100, 60),
                    AppSharedMemoryMegabytes = Around(180, 6),
                    AppProcessorPercent = Around(scene.Thread / 3, 3),
                    ProcessorMegahertz = Around(4650, 120),
                    BusiestCorePercent = Math.Min(100, thread + Around(4, 6)),
                    BusyCores = thread > SessionMetrics.Full ? 1 : 0,
                    SecondThreadPercent = Around(scene.Thread * 0.45, 6),
                    AppMemoryMegabytes = 6900 + (second * 1.5),
                    AvailableMegabytes = Around(12300, 80),
                    CommitPercent = 58,
                    DiskActivePercent = loads ? Around(38, 30) : Around(1.5, 2),
                    DiskReadMegabytes = loads ? Around(180, 160) : random.NextDouble(),
                    DiskWriteMegabytes = random.NextDouble() * 0.6,
                    DiskReadMilliseconds = loads ? Around(0.5, 0.4) : null,
                    AppDiskMegabytes = loads ? Around(90, 30) : random.NextDouble(),
                    ReceivedKilobytes = Around(38, 30),
                    SentKilobytes = Around(11, 8),
                },
            });
        }

        return new RawSession
        {
            App = app,
            StartedAt = startedAt,
            Seconds = seconds,
            Frames = frames,
            InFront = scene.AwayFrom is { } away ? [new Stretch(0, away), new Stretch(away + 26, seconds)] : [new Stretch(0, seconds)],
            Load = load,
            VideoMemoryTotalBytes = 12L << 30,
            Context = new SessionContext
            {
                WindowWidth = 2560,
                WindowHeight = 1440,
                DisplayWidth = 2560,
                DisplayHeight = 1440,
                FillsScreen = true,
                Hdr = false,
                GraphicsCard = "Example Graphics 12 GB",
                DriverVersion = scene.Driver,
                GameVersion = app == "StarCourier.exe" ? "1.8.2.0" : null,
                Windows = scene.Build,
                PowerMode = PowerMode.Balanced,
                OnMains = true,
                GameMode = true,
                Cores = [.. Enumerable.Range(0, 16).Select(i => Math.Round(Math.Max(3, (scene.Thread * 0.8) - (i * 5)), 0))],
                Threads = [.. new[] { 1, 0.45, 0.31, 0.12, 0.05 }.Select(s => Math.Round(scene.Thread * s, 0))],
            },
        };
    }

    private sealed class Running(string app, FrameAccess access) : IRecording
    {
        private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
        private readonly long _start = Stopwatch.GetTimestamp();

        public RecordingProgress Progress => new(Seconds, Seconds, access.IsAllowed ? (long)(Seconds * NewDriver.Rate) : null, false, access.Problem);

        private double Seconds => Stopwatch.GetElapsedTime(_start).TotalSeconds * Speed;

        public RawSession Stop()
        {
            RawSession session = Make(app, _startedAt, Seconds, NewDriver, 1);
            return access.IsAllowed ? session : session with { Frames = null, FramesProblem = access.Problem };
        }

        public void Dispose()
        {
        }
    }
}
