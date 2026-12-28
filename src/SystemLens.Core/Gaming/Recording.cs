using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Gaming;

/// <summary>Which part of Windows reported a frame.</summary>
public enum FrameSource { Dxgi, Direct3D9, GraphicsKernel }

/// <summary>One picture that an app handed to Windows. It says nothing about whether that picture reached the screen.</summary>
/// <param name="At">Seconds since the recording began.</param>
/// <param name="Surface">What the picture was drawn for. An app can have several at once.</param>
/// <param name="SyncInterval">How many screen refreshes the app asked to wait for. 0 means none, null means not reported.</param>
public readonly record struct Frame(double At, int ProcessId, ulong Surface, FrameSource Source, byte? SyncInterval);

/// <summary>How busy the PC was at one moment of a recording. A null value could not be read.</summary>
public sealed record LoadReading
{
    public required double At { get; init; }

    /// <summary>The busiest part of the graphics card, whichever app uses it.</summary>
    public double? GraphicsPercent { get; init; }

    /// <summary>The busiest part of the graphics card, counting only the recorded app.</summary>
    public double? AppGraphicsPercent { get; init; }

    public double? ProcessorPercent { get; init; }

    /// <summary>The app's busiest thread as a share of one processor thread, so 100 means that it never paused.</summary>
    public double? BusiestThreadPercent { get; init; }

    public long? MemoryAvailableBytes { get; init; }
    public long? MemoryTotalBytes { get; init; }

    /// <summary>Memory pages that had to be fetched from the drive each second.</summary>
    public double? PagesReadPerSecond { get; init; }

    public long? VideoMemoryUsedBytes { get; init; }
    public int? RefreshHertz { get; init; }
}

/// <summary>A stretch of time, in seconds since the recording began, in which the app was in front.</summary>
public readonly record struct Stretch(double From, double To);

/// <summary>Everything one recording saw, before anything is worked out from it.</summary>
public sealed record RawSession
{
    public required string App { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public required double Seconds { get; init; }

    /// <summary>Null when frames could not be read. FramesProblem then says why.</summary>
    public IReadOnlyList<Frame>? Frames { get; init; }
    public string? FramesProblem { get; init; }

    /// <summary>Frame records that Windows dropped because they were not fetched in time.</summary>
    public long LostRecords { get; init; }

    public IReadOnlyList<Stretch> InFront { get; init; } = [];
    public IReadOnlyList<LoadReading> Load { get; init; } = [];
    public long? VideoMemoryTotalBytes { get; init; }
}

/// <summary>An app with a window, which may have several processes.</summary>
public sealed record RunningApp(string Name, IReadOnlyList<int> ProcessIds, double GraphicsPercent)
{
    /// <summary>Parts of Windows that own windows but are not something to record.</summary>
    private static readonly HashSet<string> PartsOfWindows = new(["explorer.exe", "ApplicationFrameHost.exe", "TextInputHost.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe", "SearchHost.exe", "LockApp.exe"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Apps with a window, the one that uses the graphics card most first. Processes of one app share a name.</summary>
    public static IReadOnlyList<RunningApp> From(IReadOnlySet<int> withWindow, IEnumerable<ProcessReading> processes) =>
        [.. processes
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => !PartsOfWindows.Contains(g.Key) && g.Any(p => withWindow.Contains(p.Id)))
            .Select(g => new RunningApp(g.First().Name, [.. g.Select(p => p.Id)], Math.Min(100, g.Sum(p => p.GpuPercent))))
            .OrderByDescending(a => Math.Round(a.GraphicsPercent))
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
}

/// <summary>Whether this account may read frames.</summary>
/// <param name="Problem">Why not, in plain words, or null when it may.</param>
public sealed record FrameAccess(bool IsAllowed, string? Problem = null);

/// <param name="InFrontSeconds">Only this time counts.</param>
/// <param name="Frames">Null when frames cannot be read.</param>
/// <param name="AppHasEnded">True when the recorded app was closed.</param>
public sealed record RecordingProgress(double Seconds, double InFrontSeconds, long? Frames, bool AppHasEnded, string? FramesProblem);

/// <summary>A recording that is running. Disposing it without Stop throws the data away.</summary>
public interface IRecording : IDisposable
{
    RecordingProgress Progress { get; }

    RawSession Stop();
}

/// <summary>Records one app without touching it.</summary>
public interface IGameRecorder
{
    FrameAccess CheckAccess();

    IReadOnlySet<int> ProcessesWithWindow();

    IRecording Start(RunningApp app, long? videoMemoryTotalBytes);
}
