using SystemLens.Core.History;
using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Tests;

public class LoadRecordTests
{
    private static readonly DateTimeOffset Minute = new(2026, 5, 4, 10, 0, 0, TimeSpan.Zero);

    private static SystemSample Sample(double? cpu, double? core, double? disk = null) =>
        new() { At = Minute, CpuPercent = cpu, Memory = new MemoryReading(100, 40, 50, 100, 10), BusiestCorePercent = core, DiskMilliseconds = disk };

    [Fact]
    public void Counts_how_often_one_thread_was_full_while_the_rest_was_idle()
    {
        LoadRecord load = LoadRecord.Of(Minute, [Sample(12, 99), Sample(98, 100), Sample(10, 40), Sample(15, 97)], 4);
        Assert.Equal(0.5, load.OneCoreFullShare);
    }

    [Fact]
    public void What_was_never_reported_stays_unknown()
    {
        LoadRecord load = LoadRecord.Of(Minute, [Sample(null, null)], 60);
        Assert.Null(load.CpuPercent);
        Assert.Null(load.OneCoreFullShare);
        Assert.Null(load.DiskMilliseconds);
        Assert.Null(load.GpuMemoryHighest);
        Assert.Null(load.NetworkBytesPerSecond);
    }

    [Fact]
    public void The_reading_that_saw_more_of_a_minute_stays()
    {
        string folder = Directory.CreateTempSubdirectory("systemlens-load").FullName;
        using var store = new HistoryStore(Path.Combine(folder, "h.db"));
        LoadRecord window = LoadRecord.Of(Minute, [Sample(50, 90, 3)], 1), background = LoadRecord.Of(Minute, [Sample(10, 20)], 12);
        store.AddLoad(background);
        store.AddLoad(window);
        store.AddLoad(background);
        Assert.Equal(window, Assert.Single(store.Loads(Minute)));
    }
}
