using System.Diagnostics;
using SystemLens.Core.Changes;
using SystemLens.Windows.Machine;

namespace SystemLens.Windows.Tests;

public class ChangeReaderTests
{
    private static readonly TimeSpan Month = TimeSpan.FromDays(30);

    /// <summary>Names no entry in a failure, because this also runs on real PCs.</summary>
    [Fact]
    public void Every_source_of_this_pc_is_read_or_says_why_not()
    {
        WindowsRecords records = ChangeReader.Read(Month);
        DateTimeOffset soon = DateTimeOffset.UtcNow.AddMinutes(1);
        void Log<T>(string name, Reading<T> reading, Func<T, DateTimeOffset> at)
        {
            Assert.True(reading.Items is not null || reading.Problem is { Length: > 0 }, name + " says nothing");
            Assert.True(reading.Items is null || reading.Since <= soon, name + " does not say how far back it reaches");
            Assert.True(reading.OrEmpty.All(i => at(i) <= soon && at(i) >= reading.Since && at(i) >= soon - Month - TimeSpan.FromHours(1)), name + " has an entry outside its time");
        }

        Log("Windows Update", records.Updates, u => u.At);
        Log("Windows Installer", records.Installers, i => i.At);
        Log("App failures", records.AppFailures, f => f.At);
        Log("Shutdowns", records.Shutdowns, s => s.At);
        Assert.NotNull(records.Clock.Items);
        Assert.NotNull(records.Shutdowns.Items); // Every user may read the System log.
        Assert.True(records.Updates.OrEmpty.All(u => u.Title.Length > 0));
        Assert.True(records.Installers.OrEmpty.All(i => i.Name.Length > 0));
        Assert.NotEmpty(records.Apps.Items!);
        Assert.True(records.WindowsSetUpAt < soon);
        Assert.NotNull(records.Drivers.Items);
        Assert.True(records.Drivers.Items.All(d => d.Device.Length > 0 && d.Package.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) && d.InstalledAt < soon), "A driver without a name, package or time");
    }

    [Fact]
    public void The_records_of_this_pc_make_a_timeline_in_which_every_source_is_named()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var own = new OwnRecords { Runs = new([]), Minutes = new([]), Noticed = Reading.Missing<NoticedChange>("Not read.") };
        Timeline timeline = TimelineBuilder.Build(ChangeReader.Read(Month), own, now, TimeZoneInfo.Local);
        Assert.Equal(Enum.GetValues<ChangeSource>().Length, timeline.Sources.Select(s => s.Source).Distinct().Count());
        Assert.True(timeline.Changes.All(c => c.Title.Length > 0 && c.Sources.Count > 0), "An entry without a title or source");
        Assert.True(timeline.Problems.All(p => HappenedBefore.Of(p, timeline, TimeZoneInfo.Local).Look.Length > 0));
    }

    [Fact]
    public void A_log_that_cannot_be_read_is_missing_and_not_empty()
    {
        Reading<string> reading = EventLogs.Read("SystemLens-No-Such-Log", "EventID=1", Month, _ => "");
        Assert.Null(reading.Items);
        Assert.NotEmpty(reading.Problem!);
    }

    /// <summary>Writes the entries that Windows Installer writes, because installing something real would say less about the ones that failed.</summary>
    [DisposableMachineFact]
    public void Finished_installer_jobs_are_read_and_cancelled_ones_are_not()
    {
        string name = "SystemLens test " + Guid.NewGuid().ToString("N");
        using var log = new EventLog("Application", ".", "MsiInstaller");
        void Write(int id, params object[] values) => log.WriteEvent(new EventInstance(id, 0, EventLogEntryType.Information), values);
        Write(1033, name, "2.0", "1033", "0", "Maker", "(NULL)");
        Write(1033, name + " cancelled", "2.0", "1033", "1602", "Maker", "(NULL)");
        Write(1034, name, "1.0", "1033", "0", "Maker", "(NULL)");
        Write(1036, name, "2.0", "1033", "A patch", "0", "Maker", "(NULL)");
        Write(1036, name, "2.0", "1033", "A patch", "1603", "Maker", "(NULL)");
        InstallerRecord[] mine = [];
        for (int i = 0; i < 40 && mine.Length < 3; i++)
        {
            Thread.Sleep(250); // The log takes a moment to show new entries.
            mine = [.. ChangeReader.Read(Month).Installers.OrEmpty.Where(r => r.Name.StartsWith(name, StringComparison.Ordinal))];
        }

        Assert.Equal([(InstallerAct.Installed, "2.0"), (InstallerAct.Removed, "1.0"), (InstallerAct.Patched, "2.0")], mine.Select(r => (r.Act, r.Version!)).Order());
        Assert.All(mine, r => Assert.Equal(name, r.Name));
    }
}
