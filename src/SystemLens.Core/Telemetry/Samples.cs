namespace SystemLens.Core.Telemetry;

/// <summary>One reading of the whole machine. A null value means the counter was unavailable, never zero.</summary>
public sealed record SystemSample
{
    public required DateTimeOffset At { get; init; }
    public double? CpuPercent { get; init; }
    public required MemoryReading Memory { get; init; }
    public double? DiskActivePercent { get; init; }
    public double? DiskReadBytesPerSecond { get; init; }
    public double? DiskWriteBytesPerSecond { get; init; }
    public double? NetworkReceiveBytesPerSecond { get; init; }
    public double? NetworkSendBytesPerSecond { get; init; }
    public double? GpuPercent { get; init; }

    /// <summary>The processor thread that was busiest since the last reading.</summary>
    public double? BusiestCorePercent { get; init; }

    /// <summary>The speed of the processor as a share of its base speed. Above 100 while it boosts.</summary>
    public double? CpuSpeedPercent { get; init; }

    /// <summary>How long one request to a drive took on average. Null when there was none.</summary>
    public double? DiskMilliseconds { get; init; }

    /// <summary>What is in use of the memory of the graphics cards, by all programs together.</summary>
    public long? GpuMemoryBytes { get; init; }
    public IReadOnlyList<ProcessReading> Processes { get; init; } = [];
}

public readonly record struct MemoryReading(long TotalBytes, long AvailableBytes, long CommittedBytes, long CommitLimitBytes, long CachedBytes)
{
    public long InUseBytes => Math.Max(0, TotalBytes - AvailableBytes);
    public double InUsePercent => TotalBytes > 0 ? 100.0 * InUseBytes / TotalBytes : 0;
    public double CommitPercent => CommitLimitBytes > 0 ? 100.0 * CommittedBytes / CommitLimitBytes : 0;
}

/// <summary>CPU is a share of the whole machine, so all processes together add up to at most 100.</summary>
public sealed record ProcessReading(
    int Id,
    int ParentId,
    string Name,
    DateTimeOffset? StartedAt,
    double CpuPercent,
    long PrivateWorkingSetBytes,
    long CommitBytes,
    double IoBytesPerSecond,
    double GpuPercent,
    int ThreadCount,
    int HandleCount)
{
    /// <summary>Received and sent over the network, without what stays inside this PC. Null when it is not measured.</summary>
    public double? NetworkBytesPerSecond { get; init; }

    /// <summary>The number of the sign-in it belongs to. Services of Windows have zero.</summary>
    public int SessionId { get; init; }

    /// <summary>All processor time since its start, in steps of 100 nanoseconds.</summary>
    public long ProcessorTicks { get; init; }

    /// <summary>Everything it has read and written since its start.</summary>
    public long IoBytes { get; init; }
}

public interface ITelemetrySource : IDisposable
{
    /// <summary>Reads the machine. Rates cover the time since the previous call, so the first call has none.</summary>
    SystemSample Read(bool includeProcesses);

    /// <summary>Whether the next readings should also say what each process does on the network. Windows may refuse, and then nothing is said.</summary>
    void MeasureNetwork(bool isWanted)
    {
    }
}
