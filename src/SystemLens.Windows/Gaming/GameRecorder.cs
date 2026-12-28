using System.Diagnostics;
using SystemLens.Core.Gaming;
using SystemLens.Core.Telemetry;
using SystemLens.Windows.Native;
using SystemLens.Windows.Telemetry;

namespace SystemLens.Windows.Gaming;

/// <summary>Records frames and load of one app from the outside. It only reads what Windows offers every program.</summary>
public sealed class GameRecorder : IGameRecorder
{
    public FrameAccess CheckAccess() => FrameTrace.HasRight() ? new FrameAccess(true) : new FrameAccess(false, FrameTrace.NeedsRight);

    public IReadOnlySet<int> ProcessesWithWindow()
    {
        HashSet<int> owners = WindowNative.Owners();
        owners.Remove(Environment.ProcessId);
        owners.Remove(0);
        return owners;
    }

    public IRecording Start(RunningApp app, long? videoMemoryTotalBytes) => new Recording(app, videoMemoryTotalBytes, WindowNative.Foreground);

    /// <param name="foreground">Which window is in front. Tests answer this themselves.</param>
    internal static IRecording Start(RunningApp app, Func<nint> foreground) => new Recording(app, null, foreground);
}

internal sealed class Recording : IRecording
{
    private const int LooksPerReading = 4;
    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(1000.0 / LooksPerReading);
    private readonly RunningApp _app;
    private readonly long? _videoMemoryTotal;
    private readonly Func<nint> _foreground;
    private readonly HashSet<int> _processes;
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private readonly long _start = Stopwatch.GetTimestamp();
    private readonly WindowsTelemetrySource _telemetry = new();
    private readonly ManualResetEventSlim _stop = new();
    private readonly Lock _gate = new();
    private readonly List<LoadReading> _load = [];
    private readonly List<Stretch> _inFront = [];
    private readonly FrameTrace? _trace;
    private readonly string? _framesProblem;
    private readonly Thread _thread;
    private bool _hasEnded;
    private double? _endedAt;

    public Recording(RunningApp app, long? videoMemoryTotal, Func<nint> foreground)
    {
        _app = app;
        _videoMemoryTotal = videoMemoryTotal;
        _foreground = foreground;
        _processes = [.. app.ProcessIds];
        _telemetry.AlsoReadMemoryDetails();
        try
        {
            _trace = FrameTrace.Start(_processes, _start);
        }
        catch (FrameTraceException ex)
        {
            _framesProblem = ex.Message;
        }

        _thread = new Thread(Watch) { IsBackground = true, Name = "Recording" };
        _thread.Start();
    }

    public RecordingProgress Progress
    {
        get
        {
            lock (_gate)
            {
                return new RecordingProgress(_endedAt ?? Now, _inFront.Sum(s => s.To - s.From), _trace?.Count, _hasEnded, _framesProblem);
            }
        }
    }

    private double Now => Stopwatch.GetElapsedTime(_start).TotalSeconds;

    public RawSession Stop()
    {
        double seconds = _endedAt ?? Now;
        EndWatch();
        (IReadOnlyList<Frame> Frames, long Lost)? traced = _trace?.Stop();
        return new RawSession
        {
            App = _app.Name,
            StartedAt = _startedAt,
            Seconds = seconds,
            Frames = traced?.Frames,
            FramesProblem = _framesProblem,
            LostRecords = traced?.Lost ?? 0,
            InFront = [.. _inFront],
            Load = [.. _load],
            VideoMemoryTotalBytes = _videoMemoryTotal,
        };
    }

    public void Dispose()
    {
        EndWatch();
        _trace?.Dispose();
        _telemetry.Dispose();
        _stop.Dispose();
    }

    private void EndWatch()
    {
        if (_thread.IsAlive)
        {
            _stop.Set();
            _thread.Join();
        }
    }

    /// <summary>Looks four times a second whether the app is in front, and once a second at everything else.</summary>
    private void Watch()
    {
        double? since = null;
        double last = 0;
        nint window = 0;
        for (int look = 0; ; look++)
        {
            double now = Now;
            nint front = _foreground();
            bool isInFront = front != 0 && _processes.Contains(WindowNative.OwnerOf(front));
            window = isInFront ? front : window;
            lock (_gate)
            {
                if (isInFront && since is not null)
                {
                    _inFront[^1] = new Stretch(since.Value, now);
                }
                else if (isInFront)
                {
                    since = now;
                    _inFront.Add(new Stretch(now, now));
                }
                else if (since is not null)
                {
                    // It left the front somewhere between the last look and this one.
                    _inFront[^1] = new Stretch(since.Value, last);
                    since = null;
                }
            }

            last = now;
            if (look % LooksPerReading == 0 && !ReadLoad(now, window))
            {
                return;
            }

            // Keeps to the clock, so that slow readings do not add up.
            double wait = ((look + 1) * LookEvery.TotalSeconds) - Now;
            if (_stop.Wait(TimeSpan.FromSeconds(Math.Max(0, wait))))
            {
                return;
            }
        }
    }

    /// <summary>False when the app was closed.</summary>
    private bool ReadLoad(double at, nint window)
    {
        SystemSample sample;
        try
        {
            sample = _telemetry.Read(includeProcesses: true);
        }
        catch (InvalidOperationException)
        {
            return true; // Without this reading. A gap is honest, and the next one may work.
        }

        ProcessReading[] mine = [.. sample.Processes.Where(p => _processes.Contains(p.Id))];
        if (mine.Length == 0)
        {
            lock (_gate)
            {
                _hasEnded = true;
                _endedAt = at;
            }

            return false;
        }

        // Rates need two readings, so the first one has none. The processor says so with a null, the graphics card with a zero.
        double? graphics = sample.CpuPercent is null ? null : sample.GpuPercent;
        var reading = new LoadReading
        {
            At = at,
            GraphicsPercent = graphics,
            AppGraphicsPercent = graphics is null ? null : Math.Min(100, mine.Sum(p => p.GpuPercent)),
            ProcessorPercent = sample.CpuPercent,
            BusiestThreadPercent = _telemetry.BusiestThread(_processes),
            MemoryAvailableBytes = sample.Memory.AvailableBytes,
            MemoryTotalBytes = sample.Memory.TotalBytes,
            PagesReadPerSecond = _telemetry.PagesReadPerSecond(),
            VideoMemoryUsedBytes = _telemetry.VideoMemoryUsed(),
            RefreshHertz = WindowNative.RefreshRate(window),
        };
        lock (_gate)
        {
            _load.Add(reading);
        }

        return true;
    }
}
