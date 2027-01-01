using SystemLens.Core.Telemetry;

namespace SystemLens.Core.History;

/// <summary>
/// How hard the parts of the PC worked during one minute, in more detail than <see cref="MinuteRecord"/>. The hardware advisor and the
/// flight recorder both read it. A null value was not reported in that minute, and is never zero.
/// </summary>
public sealed record LoadRecord(DateTimeOffset Minute)
{
    /// <summary>The share of this minute that was really looked at, from 0 to 1. The rest of the PC's minute is unknown.</summary>
    public double Covered { get; init; } = 1;
    public double? CpuPercent { get; init; }
    public double? CpuHighest { get; init; }

    /// <summary>The average of whichever processor thread was busiest at each reading.</summary>
    public double? BusiestCorePercent { get; init; }

    /// <summary>The share of readings, from 0 to 1, in which one thread was full while most of the processor was idle.</summary>
    public double? OneCoreFullShare { get; init; }

    /// <summary>The speed as a share of the base speed. Below 100 under load, something holds the processor back.</summary>
    public double? CpuSpeedPercent { get; init; }
    public double MemoryPercent { get; init; }
    public long MemoryLeastAvailable { get; init; }
    public double CommitHighest { get; init; }
    public double? DiskPercent { get; init; }

    /// <summary>The average time of one request in the slowest reading of this minute.</summary>
    public double? DiskMilliseconds { get; init; }
    public double? DiskBytesPerSecond { get; init; }
    public double? GpuPercent { get; init; }
    public double? GpuHighest { get; init; }

    /// <summary>The most memory of the graphics card that was in use.</summary>
    public long? GpuMemoryHighest { get; init; }
    public double? NetworkBytesPerSecond { get; init; }

    /// <summary>One thread is called full from here on.</summary>
    public const double FullCore = 95;

    /// <summary>"Most of the processor was idle" means that it was less busy than this.</summary>
    public const double IdleRest = 60;

    /// <param name="expected">How many readings a fully watched minute has at the current pace.</param>
    public static LoadRecord Of(DateTimeOffset minute, IReadOnlyList<SystemSample> samples, int expected)
    {
        SystemSample[] cores = [.. samples.Where(s => s is { BusiestCorePercent: not null, CpuPercent: not null })];
        return new LoadRecord(minute)
        {
            Covered = expected > 0 ? Math.Clamp((double)samples.Count / expected, 0, 1) : 1,
            CpuPercent = samples.Average(s => s.CpuPercent),
            CpuHighest = samples.Max(s => s.CpuPercent),
            BusiestCorePercent = samples.Average(s => s.BusiestCorePercent),
            OneCoreFullShare = cores.Length == 0 ? null : (double)cores.Count(s => s.BusiestCorePercent >= FullCore && s.CpuPercent < IdleRest) / cores.Length,
            CpuSpeedPercent = samples.Average(s => s.CpuSpeedPercent),
            MemoryPercent = samples.Average(s => s.Memory.InUsePercent),
            MemoryLeastAvailable = samples.Min(s => s.Memory.AvailableBytes),
            CommitHighest = samples.Max(s => s.Memory.CommitPercent),
            DiskPercent = samples.Average(s => s.DiskActivePercent),
            DiskMilliseconds = samples.Max(s => s.DiskMilliseconds),
            DiskBytesPerSecond = samples.Average(s => s.DiskReadBytesPerSecond + s.DiskWriteBytesPerSecond),
            GpuPercent = samples.Average(s => s.GpuPercent),
            GpuHighest = samples.Max(s => s.GpuPercent),
            GpuMemoryHighest = samples.Max(s => s.GpuMemoryBytes),
            NetworkBytesPerSecond = samples.Average(s => s.NetworkReceiveBytesPerSecond + s.NetworkSendBytesPerSecond),
        };
    }
}
