namespace SystemLens.Core.Telemetry;

public sealed record ProcessGroup(string Name, IReadOnlyList<ProcessReading> Members)
{
    public double CpuPercent { get; } = Members.Sum(m => m.CpuPercent);
    public long MemoryBytes { get; } = Members.Sum(m => m.PrivateWorkingSetBytes);
    public double IoBytesPerSecond { get; } = Members.Sum(m => m.IoBytesPerSecond);
    public double? NetworkBytesPerSecond { get; } = Members.Any(m => m.NetworkBytesPerSecond is not null) ? Members.Sum(m => m.NetworkBytesPerSecond ?? 0) : null;
    public double GpuPercent { get; } = Math.Min(100, Members.Sum(m => m.GpuPercent));
}

public static class ProcessGroups
{
    /// <summary>Groups by executable name, which is what people recognise as "an app". The pseudo Idle process is not a consumer.</summary>
    public static IReadOnlyList<ProcessGroup> ByName(IEnumerable<ProcessReading> processes) =>
        [.. processes
            .Where(p => p.Id != 0)
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProcessGroup(g.First().Name, [.. g.OrderByDescending(p => p.PrivateWorkingSetBytes)]))];
}
