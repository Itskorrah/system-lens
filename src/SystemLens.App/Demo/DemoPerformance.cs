using SystemLens.Core.Telemetry;

namespace SystemLens.App.Demo;

/// <summary>Made-up drives, adapters and cards that move as the demo's overall readings do.</summary>
internal sealed class DemoPerformance : IPerformanceSource
{
    private const long GB = 1L << 30;
    private const double MB = 1 << 20;
    private readonly Random _random = new(9);
    private double _t;

    public PerformanceReading Read() => At(DateTimeOffset.UtcNow);

    public IReadOnlyList<PerformanceReading> Before()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return [.. Enumerable.Range(1, 120).Reverse().Select(i => At(now.AddSeconds(-i)))];
    }

    public void Dispose()
    {
    }

    private PerformanceReading At(DateTimeOffset at)
    {
        _t++;
        double Wave(double middle, double height, double pace) => Math.Clamp(middle + (height * Math.Sin(_t / pace)) + (_random.NextDouble() * height * 0.6), 0, 100);
        double busy = _t % 37 < 6 ? 46 : 3;
        double down = _t % 41 < 14 ? 5.8 * MB : 0.12 * MB;
        return new PerformanceReading
        {
            At = at,
            Cores = [.. Enumerable.Range(0, 16).Select(i => Wave(i % 5 == 0 ? 34 : 12, 9, 5 + (i % 7)))],
            Megahertz = 4350 + (250 * Math.Sin(_t / 6)),
            Processes = 123,
            Threads = 2952,
            Handles = 75_030,
            PagedPoolBytes = 612L << 20,
            NonpagedPoolBytes = 488L << 20,
            Drives =
            [
                new DriveLoad(0, "C:", Wave(busy, 4, 8), busy * 1.9 * MB, busy * 0.8 * MB, busy > 10 ? 0.4 : 0.1),
                new DriveLoad(1, "D:", _t % 60 < 5 ? 21 : 0, _t % 60 < 5 ? 31 * MB : 0, 0, _t % 60 < 5 ? 9.2 : null),
            ],
            Adapters = [new AdapterLoad("1", "Ethernet", "Example 2.5G Network Adapter", AdapterKind.Ethernet, 1_000_000_000, down, down * 0.07) { Addresses = ["192.168.1.24"] }],
            Cards =
            [
                new CardLoad("luid_1", "Example Graphics 12 GB", new Dictionary<string, double> { ["3D"] = Wave(11, 5, 7), ["Copy"] = Wave(1, 1, 5), ["VideoDecode"] = Wave(6, 3, 9), ["VideoEncode"] = 0 }, (long)(2.6 * GB), (long)(0.3 * GB))
                {
                    Megahertz = 1240 + (300 * Math.Sin(_t / 7)),
                    MemoryMegahertz = 2250,
                    Temperature = 47 + (2 * Math.Sin(_t / 30)),
                    Watts = 38 + (9 * Math.Sin(_t / 7)),
                },
            ],
        };
    }
}
