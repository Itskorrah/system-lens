using System.Text;
using SystemLens.Core.Apps;
using SystemLens.Core.History;
using SystemLens.Core.Machine;
using SystemLens.Core.Recovery;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Tests;

public class RecoveryTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 4, 10, 0, 0, TimeSpan.Zero);

    private static Snapshot Of(SnapshotArea[] areas, params IEnumerable<SnapshotItem> items) => new(0, Now, "One", areas, [.. items]);

    private static SnapshotItem Setting(string value, int number) => new(SnapshotArea.Settings, "taskbar-search", "Search", value, number);

    [Fact]
    public void A_changed_setting_can_be_put_back_and_a_changed_app_cannot()
    {
        SnapshotArea[] areas = [SnapshotArea.Settings, SnapshotArea.Apps];
        SnapshotComparison found = SnapshotComparison.Of(
            Of(areas, Setting("Hidden", 0), new SnapshotItem(SnapshotArea.Apps, "Desktop|Editor", "Editor", "1.0")),
            Of(areas, Setting("Shown", 1), new SnapshotItem(SnapshotArea.Apps, "Desktop|Editor", "Editor", "2.0")));
        Assert.Equal([true, false], found.Differences.Select(d => d.CanPutBack));
        Assert.Equal(0, found.Differences[0].Number);
        Assert.NotNull(found.Differences[1].WhyNot);
    }

    [Fact]
    public void What_could_not_be_read_is_unknown_and_not_gone()
    {
        SnapshotComparison found = SnapshotComparison.Of(Of([SnapshotArea.Settings, SnapshotArea.Apps], new SnapshotItem(SnapshotArea.Apps, "a", "Editor", "1.0")), Of([SnapshotArea.Settings]));
        Assert.Empty(found.Differences);
        Assert.Equal([SnapshotArea.Apps], found.Unknown);
    }

    [Fact]
    public void A_startup_entry_that_appeared_cannot_be_switched_from_a_snapshot()
    {
        SnapshotComparison found = SnapshotComparison.Of(Of([SnapshotArea.Startup]), Of([SnapshotArea.Startup], new SnapshotItem(SnapshotArea.Startup, "UserRegistry|Chat", "Chat", "On", 1)));
        SnapshotDifference one = Assert.Single(found.Differences);
        Assert.Equal(DifferenceKind.Added, one.Kind);
        Assert.False(one.CanPutBack);
    }

    [Fact]
    public void A_snapshot_without_a_reading_does_not_claim_that_area() =>
        Assert.Equal([SnapshotArea.Startup], new SnapshotFacts { Startup = [new StartupEntry("Chat", "chat.exe", null, null, StartupSource.UserRegistry, null)] }.Take("  ", Now).Areas);

    [Fact]
    public void A_snapshot_survives_the_history()
    {
        using var store = new HistoryStore(Path.Combine(Directory.CreateTempSubdirectory("systemlens-snapshot").FullName, "h.db"));
        long id = store.AddSnapshot(Of([SnapshotArea.Settings], Setting("Hidden", 0))).Id;
        Snapshot read = Assert.Single(store.Snapshots());
        Assert.Equal(id, read.Id);
        Assert.Equal(Setting("Hidden", 0), Assert.Single(read.Items));
        store.DeleteSnapshot(id);
        Assert.Empty(store.Snapshots());
    }

    [Fact]
    public void A_setup_comes_back_as_it_was_written()
    {
        var setup = new Workstation("Work PC", ["Git.Git"], [new WantedSetting("taskbar-search", 0)], [new NotedTool("Python", "3.12")], ["Back up the photos"]);
        Workstation read = Workstation.Read(Encoding.UTF8.GetBytes(setup.Write()));
        Assert.Equal(setup.Name, read.Name);
        Assert.Equal(setup.Apps, read.Apps);
        Assert.Equal(setup.Settings, read.Settings);
        Assert.Equal(setup.Tools, read.Tools);
        Assert.Equal(setup.Checklist, read.Checklist);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("{\"format\":\"something else\",\"version\":1}")]
    [InlineData("{\"format\":\"systemlens-workstation\",\"version\":9}")]
    [InlineData("{\"format\":\"systemlens-workstation\",\"version\":1,\"apps\":{}}")]
    public void Another_file_is_refused(string text) => Assert.Throws<InvalidDataException>(() => Workstation.Read(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Nothing_dangerous_gets_out_of_a_hostile_file()
    {
        Workstation read = Workstation.Read(Encoding.UTF8.GetBytes("""
            {"format":"systemlens-workstation","version":1,"name":"Nice\u202Egnp.exe\n",
             "apps":["Git.Git","..\\..\\evil","a b.c","--override.x y",null],
             "settings":[{"id":"../run","value":1},{"id":"taskbar-search","value":0},null,{"value":3}],
             "run":"powershell -c calc","checklist":["ok\u0007", null, "   "]}
            """));
        Assert.Equal("Nicegnp.exe", read.Name);
        Assert.Equal(["Git.Git"], read.Apps);
        Assert.Equal([new WantedSetting("taskbar-search", 0)], read.Settings);
        Assert.Equal(["ok"], read.Checklist);
    }

    [Fact]
    public void Every_template_names_only_known_apps_and_choices()
    {
        AppCatalogue catalogue = AppCatalogue.Load();
        SettingsCatalog settings = SettingsCatalog.Load();
        foreach (Workstation setup in WorkstationTemplate.Load().Select(t => t.Setup))
        {
            Assert.All(setup.Apps, id => Assert.NotNull(catalogue.Find(id)));
            Assert.All(setup.Settings, s => Assert.Contains(settings.Find(s.Id)!.Choices, c => c.Data == s.Value && c.OnlyInWindows is null));
            Workstation read = Workstation.Read(Encoding.UTF8.GetBytes(setup.Write()));
            Assert.Equal((setup.Apps.Count, setup.Settings.Count, setup.Checklist.Count), (read.Apps.Count, read.Settings.Count, read.Checklist.Count));
        }
    }

    [Fact]
    public void A_file_with_too_many_entries_is_refused()
    {
        var setup = new Workstation("x", [.. Enumerable.Range(0, Workstation.MostEntries + 1).Select(i => "A.B" + i)], [], [], []);
        Assert.Throws<InvalidDataException>(() => Workstation.Read(Encoding.UTF8.GetBytes(setup.Write())));
    }
}
