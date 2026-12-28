using System.Diagnostics;
using SystemLens.Core.Gaming;
using SystemLens.Core.History;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.Demo;

/// <summary>How a made-up game behaves.</summary>
/// <param name="Rate">What it could reach on average.</param>
/// <param name="Cap">It never goes above this, or null.</param>
/// <param name="StuttersPerMinute">How often a frame takes several times as long.</param>
internal sealed record DemoScene(double Rate, double Graphics, double Thread, double? Cap = null, bool WaitsForDisplay = false, double StuttersPerMinute = 1, double? AwayFrom = null);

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

    public IRecording Start(RunningApp app, long? videoMemoryTotalBytes) => new Running(app.Name, Access);

    /// <summary>Sessions from the last weeks. The graphics driver of the demo PC was updated between the first two pairs.</summary>
    public static void Fill(HistoryStore history, DateTimeOffset now)
    {
        void Add(string app, string name, double daysAgo, int seconds, DemoScene scene, string? problem = null)
        {
            RawSession raw = Make(app, now.AddDays(-daysAgo), seconds, scene, (int)(daysAgo * 100));
            history.AddSession(SessionBuilder.Build(problem is null ? raw : raw with { Frames = null, FramesProblem = problem }) with { Name = name });
        }

        Add("StarCourier.exe", "", 19.1, 95, NewDriver, "Windows already ran as many recordings of this kind as it allows.");
        Add("StarCourier.exe", "Old driver", 15.2, 184, new DemoScene(84.2, 98, 52, StuttersPerMinute: 2));
        Add("StarCourier.exe", "Old driver", 15.18, 178, new DemoScene(83.5, 98, 52, StuttersPerMinute: 2));
        Add("StarCourier.exe", "New driver", 13.1, 181, NewDriver);
        Add("StarCourier.exe", "New driver", 13.08, 190, NewDriver with { Rate = 91.8 });
        Add("OldQuest.exe", "", 8.3, 312, new DemoScene(71, 48, 97, StuttersPerMinute: 7, AwayFrom: 140));
        Add("StarCourier.exe", "Fine textures", 5.2, 176, NewDriver with { Rate = 90.4 });
        Add("StarCourier.exe", "Vertical sync on", 2.1, 183, new DemoScene(91, 66, 41, RefreshHertz, WaitsForDisplay: true, StuttersPerMinute: 0.4));
    }

    internal static RawSession Make(string app, DateTimeOffset startedAt, double seconds, DemoScene scene, int seed)
    {
        var random = new Random(seed);
        var frames = new List<Frame>();
        var load = new List<LoadReading>();
        for (double at = 0; at < seconds;)
        {
            frames.Add(new Frame(at, 1, 1, FrameSource.Dxgi, scene.WaitsForDisplay ? (byte)1 : (byte)0));
            double rate = scene.Rate * (1 + (0.07 * Math.Sin(at / 17)) + (0.04 * Math.Sin(at / 5.3)));
            double length = (1 + ((random.NextDouble() - 0.5) * 0.16) + (random.NextDouble() < 0.012 ? 0.45 : 0)) / rate;
            length = scene.Cap is { } cap ? Math.Max(1 / cap, length) : length;
            at += random.NextDouble() < scene.StuttersPerMinute / 60 * length ? length * (3 + (random.NextDouble() * 5)) : length;
        }

        for (int second = 0; second < seconds; second++)
        {
            double Near(double percent, double spread) => Math.Clamp(percent + ((random.NextDouble() - 0.5) * spread), 0, 100);
            double graphics = Near(scene.Graphics, 3);
            load.Add(new LoadReading
            {
                At = second,
                GraphicsPercent = graphics,
                AppGraphicsPercent = Math.Max(0, graphics - 2),
                ProcessorPercent = Near((scene.Thread / 3) + 6, 6),
                BusiestThreadPercent = Near(scene.Thread, 5),
                MemoryAvailableBytes = 12L << 30,
                MemoryTotalBytes = 32L << 30,
                PagesReadPerSecond = random.NextDouble() * 20,
                VideoMemoryUsedBytes = (long)(8.1 * (1L << 30)),
                RefreshHertz = RefreshHertz,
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
