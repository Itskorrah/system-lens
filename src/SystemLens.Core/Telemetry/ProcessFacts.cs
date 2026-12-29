using SystemLens.Core.Actions;

namespace SystemLens.Core.Telemetry;

/// <summary>What a process is, apart from how busy it is.</summary>
/// <param name="Path">Its program file. Null when Windows does not say, as for parts of Windows itself.</param>
/// <param name="Title">What its maker calls it, from the program file.</param>
/// <param name="HasWindow">It has a window on screen or in the taskbar.</param>
/// <param name="IsOfWindows">Its program is in the folder of Windows, or it has none.</param>
public sealed record ProcessFacts(string? Path, string? Title, string? Maker, bool HasWindow, bool IsOfWindows);

public interface IProcessReader
{
    /// <summary>By process number. Opens program files the first time, so call it away from the interface.</summary>
    IReadOnlyDictionary<int, ProcessFacts> Describe(IEnumerable<ProcessReading> processes);

    /// <summary>Null when it is gone.</summary>
    ProcessDetails? Read(RunningProcess process);
}

public enum ProcessPriority { Idle, BelowNormal, Normal, AboveNormal, High, Realtime }

/// <summary>What one process was started with. A null value was not told, which is usual for programs of Windows and of other accounts.</summary>
/// <param name="CommandLine">May hold anything that was typed, so it is shown and never kept.</param>
/// <param name="IsElevated">It has administrator rights.</param>
/// <param name="Architecture">Such as "x64".</param>
public sealed record ProcessDetails(string? CommandLine, string? User, bool? IsElevated, string? Architecture, ProcessPriority? Priority, TimeSpan? ProcessorTime, long? ReadBytes, long? WrittenBytes);
