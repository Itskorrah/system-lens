using System.Diagnostics;
using Microsoft.Win32;
using SystemLens.Core.Gaming;
using SystemLens.Core.Machine;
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

    public IRecording Start(RunningApp app, MachineProfile? machine) => new Recording(app, machine, WindowNative.Foreground);

    /// <param name="foreground">Which window is in front. Tests answer this themselves.</param>
    internal static IRecording Start(RunningApp app, Func<nint> foreground) => new Recording(app, null, foreground);
}

internal sealed class Recording : IRecording
{
    private const int LooksPerReading = 4;
    private const double LongestGap = 10;

    /// <summary>A rate over less time than this says too little, and over almost none it would be a made-up zero.</summary>
    private const double ShortestReading = 0.5;
    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(1000.0 / LooksPerReading);
    private readonly RunningApp _app;
    private readonly MachineProfile? _machine;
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
    private readonly PowerModeWatch _power = new();
    private readonly Task<string?> _version;
    private GraphicsSensors? _sensors;
    private string? _card;
    private WindowPlace? _place;
    private double[]? _cores;
    private int _coreReadings;
    private Kernel32.SystemPowerStatus? _powerAtStart;
    private Kernel32.SystemPowerStatus? _powerNow;
    private bool _hasEnded;
    private double? _endedAt;

    public Recording(RunningApp app, MachineProfile? machine, Func<nint> foreground)
    {
        _app = app;
        _machine = machine;
        _foreground = foreground;
        _processes = [.. app.ProcessIds];
        _telemetry.AlsoReadGameDetails();
        try
        {
            _trace = FrameTrace.Start(_processes, _start);
        }
        catch (FrameTraceException ex)
        {
            _framesProblem = ex.Message;
        }

        _version = Task.Run(() => app.ProcessIds.Select(ProgramNative.PathOf).OfType<string>().FirstOrDefault() is { } path ? GameFile.VersionOf(path) : null);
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
            VideoMemoryTotalBytes = Card()?.DedicatedMemoryBytes,
            Context = Context(),
        };
    }

    public void Dispose()
    {
        EndWatch();
        _trace?.Dispose();
        _telemetry.Dispose();
        _sensors?.Dispose();
        _power.Dispose();
        _stop.Dispose();
    }

    /// <summary>The card that the app used, as Windows lists it.</summary>
    private GraphicsAdapter? Card() => _machine?.Graphics is { } cards ? cards.FirstOrDefault(g => g.Name == _sensors?.Name) ?? (cards.Count == 1 ? cards[0] : null) : null;

    private SessionContext Context()
    {
        static int? Charge(Kernel32.SystemPowerStatus? status) => status is { BatteryFlag: not (128 or 255), BatteryLifePercent: <= 100 and var percent } ? percent : null;
        OperatingSystemInfo? windows = _machine?.OperatingSystem;
        return new SessionContext
        {
            WindowWidth = _place?.Width,
            WindowHeight = _place?.Height,
            DisplayWidth = _place?.DisplayWidth,
            DisplayHeight = _place?.DisplayHeight,
            FillsScreen = _place?.FillsDisplay,
            Hdr = _place?.Hdr,
            GraphicsCard = _sensors?.Name ?? Card()?.Name,
            DriverVersion = Card()?.DriverVersion,
            GameVersion = _version.Wait(TimeSpan.FromSeconds(5)) ? _version.Result : null,
            Windows = windows is null ? null : $"{windows.DisplayVersion} ({windows.Build}.{windows.Revision})".Trim(),
            PowerMode = _power.Mode,
            OnMains = _powerNow?.AcLineStatus switch { 0 => false, 1 => true, _ => null },
            BatteryAtStart = Charge(_powerAtStart),
            BatteryAtEnd = Charge(_powerNow),
            GameMode = ReadGameMode(),
            Cores = _cores is { } cores ? [.. cores.Select(c => Math.Round(c / _coreReadings, 1))] : null,
            Threads = _telemetry.ThreadShares(8) is { Count: > 0 } threads ? threads : null,
        };
    }

    /// <summary>The switch in Windows Settings. It is on as delivered, and Windows then stores nothing.</summary>
    private static bool? ReadGameMode()
    {
        try
        {
            using RegistryKey? bar = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar");
            return bar?.GetValue("AutoGameModeEnabled") is not 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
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
        (long Second, double At) reading = (-1, -1);
        nint window = 0;
        for (long look = 0; ; look++)
        {
            double now = Now;
            nint front = _foreground();
            bool isInFront = front != 0 && _processes.Contains(WindowNative.OwnerOf(front));
            window = isInFront ? front : window;
            lock (_gate)
            {
                if (now - last > LongestGap)
                {
                    since = null; // The PC slept, and nobody played then.
                }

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
            if (look / LooksPerReading > reading.Second && now - reading.At >= ShortestReading)
            {
                reading = (look / LooksPerReading, now);
                if (!ReadLoad(now, window))
                {
                    return;
                }
            }

            // Keeps to the clock, so that slow readings do not add up. What was missed, such as while the PC slept, is not made up for.
            look = Math.Max(look, (long)(Now / LookEvery.TotalSeconds) - 1);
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

        LoadDetail detail = ReadDetail(sample, mine, window, sample.CpuPercent is null);
        (double? busiestThread, double? secondThread) = _telemetry.BusiestThreads(_processes);

        // Rates need two readings, so the first one has none. The processor says so with a null, the graphics card with a zero.
        double? graphics = sample.CpuPercent is null ? null : sample.GpuPercent;
        var reading = new LoadReading
        {
            At = at,
            GraphicsPercent = graphics,
            AppGraphicsPercent = graphics is null ? null : Math.Min(100, mine.Sum(p => p.GpuPercent)),
            ProcessorPercent = sample.CpuPercent,
            BusiestThreadPercent = busiestThread,
            MemoryAvailableBytes = sample.Memory.AvailableBytes,
            MemoryTotalBytes = sample.Memory.TotalBytes,
            PagesReadPerSecond = _telemetry.PagesReadPerSecond(),
            VideoMemoryUsedBytes = (long?)(detail.VideoMemoryMegabytes * (1 << 20)), // Of the same card as the total.
            RefreshHertz = WindowNative.RefreshRate(window),
            Detail = detail with { SecondThreadPercent = secondThread },
            Others = sample.CpuPercent is null ? null : OtherUse.Busy(sample.Processes, _app.Name),
        };
        lock (_gate)
        {
            _load.Add(reading);
        }

        return true;
    }

    private LoadDetail ReadDetail(SystemSample sample, ProcessReading[] mine, nint window, bool isFirst)
    {
        if (WindowNative.PlaceOf(window) is { } place && (_place is null || place != _place with { Source = null, Hdr = null }))
        {
            _place = SetupNative.WithDisplay(place);
            if (_trace is not null)
            {
                _trace.Display = _place.Source ?? -1;
            }
        }

        if (Kernel32.GetSystemPowerStatus(out Kernel32.SystemPowerStatus power))
        {
            _powerNow = power;
            _powerAtStart ??= power;
        }

        if (_telemetry.CardOf(_processes) is { } card && card != _card)
        {
            _card = card;
            _sensors?.Dispose();
            _sensors = GraphicsSensors.Open(card);
        }

        double[]? cores = _telemetry.Cores();
        if (cores is not null)
        {
            _cores = _cores is null ? cores : [.. _cores.Zip(cores, (sum, now) => sum + now)];
            _coreReadings++;
        }

        LoadDetail detail = _telemetry.Details(_processes, _card) with
        {
            AppMemoryMegabytes = mine.Sum(p => p.PrivateWorkingSetBytes) / (double)(1 << 20),
            AvailableMegabytes = sample.Memory.AvailableBytes / (double)(1 << 20),
            CommitPercent = sample.Memory.CommitPercent,
            AppProcessorPercent = isFirst ? null : Math.Min(100, mine.Sum(p => p.CpuPercent)),
            AppDiskMegabytes = isFirst ? null : mine.Sum(p => p.IoBytesPerSecond) / (1 << 20),
            BusiestCorePercent = cores?.Max(),
            BusyCores = cores?.Count(c => c >= 90),
            ReceivedKilobytes = sample.NetworkReceiveBytesPerSecond / 1024,
            SentKilobytes = sample.NetworkSendBytesPerSecond / 1024,
        };
        return _sensors?.Read(detail) ?? detail;
    }
}
