using System.Globalization;
using SystemLens.Core.Formatting;
using SystemLens.Core.History;
using SystemLens.Core.Machine;
using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Tests;

public class FormatTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1.00 KB")]
    [InlineData(1048575, "1.00 MB")] // Must not read "1024 KB".
    [InlineData(-1536, "-1.50 KB")]
    [InlineData(long.MaxValue, "8192 PB")]
    public void Bytes(long value, string expected) => Assert.Equal(expected, Format.Bytes(value, CultureInfo.InvariantCulture));

    [Fact]
    public void Small_shares_are_not_rounded_to_nothing()
    {
        Assert.Equal("<1%", Format.Percent(0.2, CultureInfo.InvariantCulture));
        Assert.Equal("0%", Format.Percent(0, CultureInfo.InvariantCulture));
    }
}

public class StartupTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("020000000000000000000000", true)]
    [InlineData("060000000000000000000000", true)]
    [InlineData("040000000000000000000000", true)]
    [InlineData("030000000102030405060708", false)]
    [InlineData("010000000102030405060708", false)]
    public void Approval_state_is_the_lowest_bit(string? hex, bool enabled) =>
        Assert.Equal(enabled, StartupApproval.IsEnabled(hex is null ? null : Convert.FromHexString(hex)));

    [Fact]
    public void Written_values_read_back_as_intended()
    {
        var at = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        byte[] off = StartupApproval.Disabled(at);
        Assert.Equal(StartupApproval.Length, off.Length);
        Assert.False(StartupApproval.IsEnabled(off));
        Assert.Equal(at, DateTimeOffset.FromFileTime(BitConverter.ToInt64(off, 4)));
        Assert.True(StartupApproval.IsEnabled(StartupApproval.Enabled()));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" --quiet", @"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\Program Files\App\app.exe --quiet", @"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\Program Files\App\app --quiet", @"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\Missing Dir\gone.exe -x", @"C:\Missing Dir\gone.exe")]
    [InlineData("rundll32 thing.dll,Run", "rundll32")]
    [InlineData("  ", null)]
    public void Finds_the_program_in_a_command(string command, string? expected) =>
        Assert.Equal(expected, CommandLine.ExecutablePath(command, p => p == @"C:\Program Files\App\app.exe"));
}

public sealed class HistoryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
    private readonly HistoryStore _store;
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 30, TimeSpan.Zero);

    public HistoryTests() => _store = new HistoryStore(Path.Combine(_folder, "h.db"));

    public void Dispose()
    {
        _store.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Missing_readings_stay_missing()
    {
        _store.AddMinute(new MinuteRecord(Now, null, 40, 5, null));
        MinuteRecord read = Assert.Single(_store.Minutes(Now.AddHours(-1)));
        Assert.Null(read.CpuPercent);
        Assert.Null(read.GpuPercent);
        Assert.Equal(5, read.DiskActivePercent);
    }

    [Fact]
    public void A_batch_is_kept_whole_or_not_at_all()
    {
        Assert.Throws<FormatException>(() => _store.Batch(() =>
        {
            _store.AddMinute(new MinuteRecord(Now, 1, 1, 1, 1));
            throw new FormatException();
        }));
        Assert.Empty(_store.Minutes(Now.AddDays(-1)));
        _store.Batch(() => _store.AddMinute(new MinuteRecord(Now, 1, 1, 1, 1)));
        Assert.Single(_store.Minutes(Now.AddDays(-1)));
    }

    [Fact]
    public void Pruning_removes_only_what_is_past_its_limit()
    {
        _store.AddMinute(new MinuteRecord(Now.AddDays(-31), 1, 1, 1, 1));
        _store.AddMinute(new MinuteRecord(Now.AddDays(-29), 1, 1, 1, 1));
        _store.Prune(Now);
        Assert.Single(_store.Minutes(DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void Scan_history_is_bounded_and_finds_the_one_before()
    {
        for (int i = 0; i < 30; i++)
        {
            _store.AddScan(@"C:\", Now.AddDays(i), [(@"C:\Users", i)]);
        }

        _store.AddScan(@"D:\", Now, [(@"D:\x", 99)]);
        Assert.Equal(28, Assert.Single(_store.PreviousScan(@"C:\", Now.AddDays(29))).Bytes);
        Assert.Empty(_store.PreviousScan(@"C:\", Now.AddDays(10)));
        Assert.Single(_store.PreviousScan(@"D:\", Now.AddDays(1)));
    }

    [Fact]
    public void A_newer_database_is_refused_instead_of_damaged()
    {
        string path = Path.Combine(_folder, "future.db");
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + path + ";Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99";
            command.ExecuteNonQuery();
        }

        Assert.Throws<InvalidOperationException>(() => new HistoryStore(path));
    }

    [Fact]
    public void Minutes_are_averaged_and_emitted_once()
    {
        SystemSample At(int second, double? cpu) => new() { At = Now.AddSeconds(second), CpuPercent = cpu, Memory = new MemoryReading(100, 50, 0, 0, 0) };
        var aggregator = new MinuteAggregator();
        Assert.Null(aggregator.Add(At(0, null)));
        Assert.Null(aggregator.Add(At(10, 20)));
        Assert.Null(aggregator.Add(At(20, 40)));
        MinuteRecord? minute = aggregator.Add(At(40, 100));
        Assert.Equal(30, minute!.CpuPercent);
        Assert.Equal(0, minute.Minute.Second);
        Assert.Null(aggregator.Add(At(41, 1)));
    }

    [Fact]
    public void Sample_window_drops_the_oldest_and_keeps_process_lists_only_on_the_latest()
    {
        var history = new SampleHistory(3);
        for (int i = 0; i < 5; i++)
        {
            history.Add(new SystemSample { At = Now.AddSeconds(i), CpuPercent = i, Memory = default, Processes = [new ProcessReading(1, 0, "a", null, 0, 0, 0, 0, 0, 0, 0)] });
        }

        Assert.Equal([2d, 3d, 4d], history.Snapshot().Select(s => s.CpuPercent!.Value));
        Assert.All(history.Snapshot(), s => Assert.Empty(s.Processes));
        Assert.Single(history.Latest!.Processes);
    }
}
