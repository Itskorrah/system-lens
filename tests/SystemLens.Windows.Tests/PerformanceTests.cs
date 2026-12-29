using System.Diagnostics;
using SystemLens.Core.Actions;
using SystemLens.Core.Telemetry;
using SystemLens.Windows.Actions;
using SystemLens.Windows.Telemetry;

namespace SystemLens.Windows.Tests;

/// <summary>Only reads.</summary>
public class PerformanceTests
{
    [Fact]
    public async Task Each_part_of_this_PC_is_read()
    {
        using var source = new WindowsPerformanceSource();
        PerformanceReading first = source.Read();
        Assert.Empty(first.Cores); // There is nothing to compare with yet, which is not the same as doing nothing.
        Assert.All(first.Adapters, a => Assert.Null(a.ReceivedBytesPerSecond));
        await Task.Delay(1100, TestContext.Current.CancellationToken);
        PerformanceReading now = source.Read();

        Assert.Equal(Environment.ProcessorCount, now.Cores.Count);
        Assert.All(now.Cores, c => Assert.InRange(c, 0, 100));
        Assert.True(now.Processes > 10 && now.Threads > now.Processes && now.Handles > now.Threads);
        Assert.InRange(now.PagedPoolBytes!.Value, 1L << 20, 1L << 40);
        Assert.True(now.Megahertz is null or > 100);
        Assert.All(now.Drives, d => Assert.True(d.ActivePercent is null or (>= 0 and <= 100)));
        Assert.All(now.Adapters, a => Assert.True(a.Name.Length > 0 && a.Device.Length > 0 && a.ReceivedBytesPerSecond >= 0));
        Assert.All(now.Cards, c => Assert.True(c.Name.Length > 0 && c.BusyPercent is null or (>= 0 and <= 100)));

        source.Dispose();
        Assert.Empty(source.Read().Drives); // SystemLens closes while a reading waits.
    }

    [Fact]
    public void A_process_tells_what_it_was_started_with()
    {
        using Process self = Process.GetCurrentProcess();
        var process = new RunningProcess(self.Id, self.StartTime.ToFileTime(), "test");
        var tasks = new WindowsTasks();
        ProcessDetails details = tasks.Read(process)!;
        Assert.Contains("SystemLens.Windows.Tests", details.CommandLine, StringComparison.Ordinal);
        Assert.EndsWith("\\" + Environment.UserName, details.User, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Environment.IsPrivilegedProcess, details.IsElevated);
        Assert.NotNull(details.Architecture);
        Assert.NotNull(details.Priority);
        Assert.True(details.ProcessorTime > TimeSpan.Zero);
        Assert.True(details.ReadBytes >= 0 && details.WrittenBytes >= 0); // Programs that map their files read nothing in this sense.

        Assert.Null(tasks.Read(process with { StartedAt = process.StartedAt - 1 })); // The number was given out again.
    }
}
