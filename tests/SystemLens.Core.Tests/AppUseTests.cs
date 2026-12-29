using SystemLens.Core.History;
using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Tests;

public class AppUseTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static ProcessReading One(int id, string name, DateTimeOffset started, double seconds, long bytes) =>
        new(id, 1, name, started, 0, 0, 0, 0, 0, 1, 1) { ProcessorTicks = TimeSpan.FromSeconds(seconds).Ticks, IoBytes = bytes };

    [Fact]
    public void Counts_only_what_was_used_while_it_watched()
    {
        var counter = new AppUseCounter();
        counter.Add([One(1, "old.exe", Start.AddHours(-1), 500, 5000)], Start);
        Assert.Empty(counter.Take(_ => null)); // Its hour before that is not ours to tell.

        counter.Add([One(1, "old.exe", Start.AddHours(-1), 503, 5100), One(2, "new.exe", Start.AddSeconds(20), 2, 40), One(3, "NEW.exe", Start.AddSeconds(30), 1, 2)], Start.AddMinutes(1));
        AppUse[] uses = [.. counter.Take(p => p.ToLowerInvariant() + "!").OrderBy(u => u.Program, StringComparer.Ordinal)];
        Assert.Equal([("new.exe", "new.exe!", 3d, 42L), ("old.exe", "old.exe!", 3d, 100L)], uses.Select(u => (u.Program, u.Title!, u.ProcessorTime.TotalSeconds, u.DiskBytes)));
        Assert.Empty(counter.Take(_ => null));
    }

    [Fact]
    public void Another_process_with_the_same_number_starts_from_zero()
    {
        var counter = new AppUseCounter();
        counter.Add([One(1, "a.exe", Start.AddHours(-1), 500, 0)], Start);
        counter.Add([One(1, "b.exe", Start.AddSeconds(5), 4, 0)], Start.AddMinutes(1));
        Assert.Equal(("b.exe", 4d), Assert.Single(counter.Take(_ => null)) is var use ? (use.Program, use.ProcessorTime.TotalSeconds) : default);
    }

    [Fact]
    public void Days_add_up_and_are_forgotten()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory("systemlens-test-").FullName, "history.db");
        using (var history = new HistoryStore(file))
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            history.AddAppUses(today, [new AppUse("app.exe", "App", TimeSpan.FromSeconds(5), 10)]);
            history.AddAppUses(today, [new AppUse("APP.exe", null, TimeSpan.FromSeconds(1), 1)]);
            history.AddAppUses(today.AddDays(-3), [new AppUse("app.exe", "App", TimeSpan.FromSeconds(2), 5)]);
            history.AddAppUses(today.AddDays(-40), [new AppUse("app.exe", "App", TimeSpan.FromSeconds(100), 5)]);
            Assert.Equal(new AppUse("app.exe", "App", TimeSpan.FromSeconds(6), 11, 1), Assert.Single(history.AppUses(today)));
            Assert.Equal(3, Assert.Single(history.AppUses(today.AddDays(-60))).Days);
            history.Prune(DateTimeOffset.Now);
            Assert.Equal(new AppUse("app.exe", "App", TimeSpan.FromSeconds(8), 16, 2), Assert.Single(history.AppUses(today.AddDays(-60))));
            history.ClearMeasurements();
            Assert.Empty(history.AppUses(today.AddDays(-60)));
        }

        Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
    }
}
