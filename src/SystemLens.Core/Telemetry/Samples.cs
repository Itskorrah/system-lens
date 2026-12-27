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
    int HandleCount);

public interface ITelemetrySource : IDisposable
{
    /// <summary>Reads the machine. Rates cover the time since the previous call, so the first call has none.</summary>
    SystemSample Read(bool includeProcesses);
}
