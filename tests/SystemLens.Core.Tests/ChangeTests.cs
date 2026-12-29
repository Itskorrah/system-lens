using SystemLens.Core.Actions;
using SystemLens.Core.Changes;
using SystemLens.Core.History;
using SystemLens.Core.Machine;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Tests;

public class ChangeTimeTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");

    /// <summary>Some places change their clocks at midnight, so one day a year has no midnight and another has two. The real rules of such places change, so this one is made up.</summary>
    private static readonly TimeZoneInfo Midnight = TimeZoneInfo.CreateCustomTimeZone("Midnight", TimeSpan.FromHours(-5), "Midnight", "Midnight", "Midnight summer",
    [
        TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 0, 0, 0), 3, 2, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 1, 0, 0), 11, 1, DayOfWeek.Sunday)),
    ]);

    [Theory]
    [InlineData(2026, 3, 28, 24)]
    [InlineData(2026, 3, 29, 23)]
    [InlineData(2026, 10, 25, 25)]
    public void A_date_lasts_as_long_as_that_day_did(int year, int month, int day, int hours)
    {
        ChangeTime when = ChangeTime.On(new DateOnly(year, month, day), Berlin);
        Assert.Equal(TimeSpan.FromHours(hours), when.To - when.From);
        Assert.Equal(TimePrecision.Day, when.Precision);
    }

    [Fact]
    public void A_day_without_or_with_two_midnights_still_has_a_start()
    {
        ChangeTime skipped = ChangeTime.On(new DateOnly(2026, 3, 8), Midnight);
        Assert.Equal(TimeSpan.FromHours(23), skipped.To - skipped.From);
        ChangeTime twice = ChangeTime.On(new DateOnly(2026, 11, 1), Midnight);
        Assert.Equal(TimeSpan.FromHours(25), twice.To - twice.From);
        Assert.Equal(ChangeTime.On(new DateOnly(2026, 10, 31), Midnight).To, twice.From);
    }

    [Fact]
    public void Two_looks_can_be_given_in_any_order_because_a_clock_can_be_set_back()
    {
        DateTimeOffset one = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(ChangeTime.Between(one, one.AddHours(1)), ChangeTime.Between(one.AddHours(1), one));
    }

    [Fact]
    public void The_order_is_only_known_when_the_whole_time_is_before()
    {
        ChangeTime day = ChangeTime.On(new DateOnly(2026, 6, 10), Berlin);
        DateTimeOffset noon = new(2026, 6, 10, 12, 0, 0, TimeSpan.FromHours(2));
        Assert.False(day.IsBefore(noon));
        Assert.True(day.MayBeBefore(noon));
        Assert.True(day.IsBefore(noon.AddDays(1)));
        Assert.False(ChangeTime.At(noon).IsBefore(noon));
        Assert.True(ChangeTime.At(noon.AddSeconds(-1)).IsBefore(noon));
    }

    [Fact]
    public void Two_sources_narrow_a_time_down()
    {
        ChangeTime day = ChangeTime.On(new DateOnly(2026, 6, 10), Berlin);
        ChangeTime looks = ChangeTime.Between(day.From.AddHours(20), day.To.AddHours(5));
        ChangeTime both = day.Narrow(looks);
        Assert.Equal((looks.From, day.To, TimePrecision.Between), (both.From, both.To, both.Precision));
        ChangeTime exact = ChangeTime.At(day.From.AddHours(3));
        Assert.Equal(exact, day.Narrow(exact));
        Assert.Equal(exact, exact.Narrow(day));
        Assert.Equal(day, day.Narrow(ChangeTime.Between(day.From.AddDays(-3), day.To.AddDays(3))));
    }
}

public class ChangeNameTests
{
    [Theory]
    [InlineData("PhotoStudio.exe", "Photo Studio 15", true)]
    [InlineData("photo studio.EXE", "PhotoStudio", true)]
    [InlineData("Code.exe", "Visual Studio Code", true)]
    [InlineData("Codec.exe", "Visual Studio Code", false)]
    [InlineData("Launcher.exe", "Epic Games Launcher", false)] // Many apps have a launcher.
    [InlineData("vlc.exe", "VLC media player", false)] // Too short to be sure.
    [InlineData("setup.exe", "Photo Studio Setup", false)]
    public void Matches_a_program_with_its_app_only_when_it_is_clear(string program, string app, bool expected) =>
        Assert.Equal(expected, ChangeNames.IsProgramOf(program, app));

    [Theory]
    [InlineData("Photo Studio 15.2 (64-bit)", "Photo Studio 15.3 (64-bit)", true)]
    [InlineData("Photo Studio", "Photo Studio Viewer", false)]
    [InlineData("7-Zip 26.01", "7-Zip 26.02", true)]
    [InlineData("2048", "2049", false)] // A name that is only a number is not a version.
    public void A_new_version_is_still_the_same_app(string one, string other, bool same) =>
        Assert.Equal(same, ChangeNames.AppKey(one) == ChangeNames.AppKey(other));
}

public class SlowPeriodTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);

    /// <summary>Some hours of ordinary use on each day: mostly idle, with short bursts such as opening apps.</summary>
    private static List<MinuteRecord> Normal(int days, int minutes = 180, int seed = 1, double cpu = 8, double memory = 55)
    {
        var random = new Random(seed);
        return [.. Enumerable.Range(0, days).SelectMany(d => Enumerable.Range(0, minutes).Select(m =>
        {
            bool burst = random.NextDouble() < 0.06;
            return new MinuteRecord(Start.AddDays(d).AddMinutes(m), burst ? 60 + (random.NextDouble() * 40) : cpu * (0.5 + random.NextDouble()), memory + (random.NextDouble() * 8), burst ? random.NextDouble() * 100 : random.NextDouble() * 6, null);
        }))];
    }

    private static void Busy(List<MinuteRecord> minutes, int day, int from, int length, Func<MinuteRecord, MinuteRecord> change)
    {
        DateTimeOffset start = Start.AddDays(day).AddMinutes(from);
        for (int i = 0; i < minutes.Count; i++)
        {
            if (minutes[i].Minute >= start && minutes[i].Minute < start.AddMinutes(length))
            {
                minutes[i] = change(minutes[i]);
            }
        }
    }

    [Fact]
    public void A_normal_PC_stays_quiet()
    {
        for (int seed = 0; seed < 40; seed++)
        {
            Assert.Empty(SlowPeriods.Find(Normal(30, 480, seed), TimeZoneInfo.Utc).Periods);
        }
    }

    [Fact]
    public void Finds_an_unusual_busy_time_and_says_what_is_usual()
    {
        List<MinuteRecord> minutes = Normal(6);
        Busy(minutes, 5, 30, 25, m => m with { CpuPercent = 97 });
        SlowPeriod found = Assert.Single(SlowPeriods.Find(minutes, TimeZoneInfo.Utc).Periods);
        Assert.Equal((Measure.Processor, Start.AddDays(5).AddMinutes(30)), (found.Measure, found.From));
        Assert.InRange(found.Length.TotalMinutes, 25, 30);
        Assert.InRange(found.Usual, 10, 87);
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(40, 25)]
    public void A_busy_time_across_midnight_is_one_period(int before, int after)
    {
        DateTimeOffset midnight = new(2026, 6, 7, 0, 0, 0, TimeSpan.Zero);
        List<MinuteRecord> minutes = Normal(5);
        minutes.AddRange(Enumerable.Range(-60, 120).Select(m => new MinuteRecord(midnight.AddMinutes(m), m >= -before && m < after ? 98 : 5, 55, 1, null)));
        SlowPeriod found = Assert.Single(SlowPeriods.Find(minutes, TimeZoneInfo.Utc).Periods);
        Assert.Equal((midnight.AddMinutes(-before), midnight.AddMinutes(after)), (found.From, found.To));
    }

    [Fact]
    public void A_PC_that_works_hard_every_day_is_not_slow()
    {
        List<MinuteRecord> minutes = Normal(10);
        for (int day = 0; day < 10; day++)
        {
            Busy(minutes, day, 30, 60, m => m with { CpuPercent = 98 });
        }

        Assert.Empty(SlowPeriods.Find(minutes, TimeZoneInfo.Utc).Periods);
        Assert.Empty(SlowPeriods.Find(Normal(10, memory: 91), TimeZoneInfo.Utc).Periods);
    }

    [Theory]
    [InlineData(9, 0)]
    [InlineData(10, 1)]
    public void Short_bursts_do_not_count(int length, int expected)
    {
        List<MinuteRecord> minutes = [.. Enumerable.Range(0, 6 * 120).Select(i => new MinuteRecord(Start.AddDays(i / 120).AddMinutes(i % 120), 5, 50, 1, null))];
        Busy(minutes, 5, 30, length, m => m with { DiskActivePercent = 100 });
        Assert.Equal(expected, SlowPeriods.Find(minutes, TimeZoneInfo.Utc).Periods.Count);
    }

    [Fact]
    public void Two_calmer_minutes_do_not_split_a_period_but_a_gap_in_the_record_does()
    {
        List<MinuteRecord> minutes = [.. Enumerable.Range(0, 6 * 120).Select(i => new MinuteRecord(Start.AddDays(i / 120).AddMinutes(i % 120), 5, 50, 1, null))];
        Busy(minutes, 5, 30, 30, m => m with { CpuPercent = 99 });
        Busy(minutes, 5, 40, 2, m => m with { CpuPercent = 60 });
        Assert.Equal(30, Assert.Single(SlowPeriods.Find(minutes, TimeZoneInfo.Utc).Periods).Length.TotalMinutes);
        minutes.RemoveAll(m => m.Minute >= Start.AddDays(5).AddMinutes(38) && m.Minute < Start.AddDays(5).AddMinutes(52));
        Assert.Empty(SlowPeriods.Find(minutes, TimeZoneInfo.Utc).Periods);
    }

    [Fact]
    public void Says_when_there_is_not_enough_to_compare_with()
    {
        List<MinuteRecord> minutes = Normal(3, 90);
        Busy(minutes, 2, 0, 60, m => m with { CpuPercent = 100 });
        SlowCheck check = SlowPeriods.Find(minutes, TimeZoneInfo.Utc);
        Assert.Empty(check.Periods);
        Assert.Null(check.JudgedFrom);
        Assert.Equal((270, 3), (check.RecordedMinutes, check.RecordedDays));
        Assert.Null(SlowPeriods.Find([], TimeZoneInfo.Utc).JudgedFrom);
    }

    [Fact]
    public void A_reading_that_Windows_did_not_give_is_not_counted_as_calm()
    {
        List<MinuteRecord> minutes = [.. Normal(6).Select(m => m with { CpuPercent = null })];
        Busy(minutes, 5, 0, 60, m => m with { CpuPercent = 100 });
        Assert.Empty(SlowPeriods.Find(minutes, TimeZoneInfo.Utc).Periods);
    }
}

public sealed class ChangeMemoryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
    private readonly HistoryStore _store;
    private readonly ChangeMemory _memory;
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    public ChangeMemoryTests()
    {
        _store = new HistoryStore(Path.Combine(_folder, "h.db"));
        _memory = new ChangeMemory(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        Directory.Delete(_folder, true);
    }

    private static InstalledApp App(string id, string name, string version) => new(id, name, null, version, null, null, AppKind.Desktop, null, false);

    private static StartupEntry Entry(string name, bool on = true, string command = @"C:\a.exe") =>
        new(name, command, null, null, StartupSource.UserRegistry, on ? null : StartupApproval.Disabled(Now));

    private void Look(int hour, IEnumerable<InstalledApp>? apps = null, IEnumerable<StartupEntry>? startup = null)
    {
        var parts = new Dictionary<StatePart, IReadOnlyList<SeenItem>>();
        if (apps is not null)
        {
            parts[StatePart.Apps] = ChangeMemory.Apps(apps);
        }

        if (startup is not null)
        {
            parts[StatePart.Startup] = ChangeMemory.Startup(startup);
        }

        _memory.Look(parts, Now.AddHours(hour));
    }

    private IReadOnlyList<NoticedChange> Noticed => _memory.Read(Now.AddDays(-30)).OrEmpty;

    [Fact]
    public void The_first_look_notices_nothing_and_the_next_one_says_between_when()
    {
        Look(0, [App("a", "Alpha", "1.0"), App("b", "Beta", "1.0")]);
        Assert.Empty(Noticed);
        Assert.Equal(Now, _memory.Read(Now).Since);
        Look(5, [App("a", "Alpha", "2.0"), App("c", "Gamma", "1.0")]);
        Assert.Equal([("Alpha", NoticedAct.Updated), ("Gamma", NoticedAct.Added), ("Beta", NoticedAct.Removed)], Noticed.Select(n => (n.Name, n.Act)));
        Assert.All(Noticed, n => Assert.Equal((Now, Now.AddHours(5)), (n.From, n.Until)));
        Assert.Equal(("1.0", "2.0"), (Noticed[0].Before, Noticed[0].After));
    }

    [Fact]
    public void A_new_version_under_a_new_ID_is_an_update()
    {
        Look(0, [App("{1}", "Alpha 1.0", "1.0")]);
        Look(1, [App("{2}", "Alpha 1.1", "1.1")]);
        Assert.Equal((NoticedAct.Updated, "1.0", "1.1"), Noticed.Select(n => (n.Act, n.Before, n.After)).Single());
    }

    [Fact]
    public void Startup_entries_show_on_off_and_another_command_without_keeping_the_command()
    {
        Look(0, startup: [Entry("One"), Entry("Two", on: false), Entry("Three")]);
        Look(1, startup: [Entry("One", on: false), Entry("Two"), Entry("Three", command: @"C:\Users\somebody\b.exe")]);
        Assert.Equal([NoticedAct.TurnedOff, NoticedAct.TurnedOn, NoticedAct.RunsOther], Noticed.Select(n => n.Act));
        Assert.DoesNotContain("somebody", _store.GetSeen("Startup")!.Value.State);
    }

    [Fact]
    public void Only_a_setting_with_another_effect_has_changed()
    {
        SettingsCatalog catalog = SettingsCatalog.Load();
        var windows = new FakeSettings();
        WindowsSetting setting = catalog.Settings.First(s => s.Id == "explorer-extensions");
        void LookAt(int hour) => _memory.Look(new Dictionary<StatePart, IReadOnlyList<SeenItem>> { [StatePart.Settings] = ChangeMemory.Settings(catalog, windows) }, Now.AddHours(hour));
        LookAt(0);
        windows.Stored[setting.Id] = setting.Default!.Value;
        LookAt(1);
        Assert.Empty(Noticed);
        windows.Stored[setting.Id] = 0;
        LookAt(2);
        Assert.Equal(("Hidden", "Shown"), Noticed.Select(n => (n.Before, n.After)).Single());
        Assert.Contains(ChangeMemory.Settings(catalog, windows), s => s.State == "600 300");
    }

    private sealed class FakeSettings : IWindowsSettings
    {
        public Dictionary<string, int> Stored { get; } = [];
        public int Build => 30000;
        public bool HasAdminRights => false;
        public StoredValue Read(WindowsSetting setting) => Stored.TryGetValue(setting.Id, out int number) ? new StoredValue(StoredKind.Number, number) : StoredValue.NotSet;
        public IReadOnlyList<StoredValue> ReadPolicy(SettingPolicy policy) => [];
        public PowerTimes ReadPower(PowerReading reading) => new(600, 300, 600, 300, true, false);
        public IReadOnlyList<string> MissingKeys(WindowsSetting setting) => [];
        public IReadOnlyList<string> Write(WindowsSetting setting, int number) => throw new NotSupportedException();
        public void Clear(WindowsSetting setting, IReadOnlyList<string> madeKeys) => throw new NotSupportedException();
    }

    [Fact]
    public void A_part_that_could_not_be_read_does_not_look_removed()
    {
        Look(0, [App("a", "Alpha", "1")], [Entry("One")]);
        Look(1, startup: [Entry("One")]);
        Look(2, [App("a", "Alpha", "1")], [Entry("One")]);
        Assert.Empty(Noticed);
    }

    [Fact]
    public void Turned_off_it_remembers_nothing_new_and_erasing_leaves_nothing()
    {
        Look(0, [App("a", "Alpha", "1")]);
        Look(1, [App("a", "Alpha", "2")]);
        _memory.IsOn = false;
        Look(2, [App("a", "Alpha", "3")]);
        Assert.Single(Noticed);
        Assert.True(_memory.Read(Now).IsOff);
        _memory.Erase();
        Assert.Null(_store.GetSeen("Apps"));
        Assert.Null(_memory.Since);
        Assert.Null(_memory.Read(Now).Items);
        Assert.False(_memory.IsOn); // Erasing must not turn it on again.
        _memory.IsOn = true;
        Look(3, [App("a", "Alpha", "4")]);
        Assert.Empty(Noticed);
    }

    [Fact]
    public void Old_changes_are_dropped_and_what_is_remembered_stays_small()
    {
        Look(0, Enumerable.Range(0, 300).Select(i => App("id" + i, "An app with a longer name " + i, "1.2.3." + i)));
        Look(1, []);
        Assert.Equal(300, Noticed.Count);
        Assert.InRange(_store.GetSeen("Apps")!.Value.State.Length, 0, 10);
        _store.Prune(Now.AddDays(31));
        Assert.Empty(Noticed);
    }

    [Fact]
    public void A_clock_that_was_set_back_does_not_turn_the_time_around()
    {
        Look(5, [App("a", "Alpha", "1")]);
        Look(0, [App("a", "Alpha", "2")]);
        NoticedChange change = Assert.Single(Noticed);
        Assert.True(change.From < change.Until);
    }
}

public class TimelineTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 28, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    private static WindowsRecords Windows(
        UpdateRecord[]? updates = null,
        InstallerRecord[]? installers = null,
        InstalledApp[]? apps = null,
        DriverRecord[]? drivers = null,
        ClockRecord[]? clock = null,
        StabilityEvent[]? failures = null,
        StabilityEvent[]? shutdowns = null) => new()
        {
            Updates = new(updates ?? [], Now.AddDays(-60)),
            Installers = new(installers ?? [], Now.AddDays(-60)),
            Apps = new(apps ?? []),
            Drivers = new(drivers ?? []),
            Clock = new(clock ?? [], Now.AddDays(-60)),
            AppFailures = new(failures ?? [], Now.AddDays(-60)),
            Shutdowns = new(shutdowns ?? [], Now.AddDays(-60)),
        };

    private static OwnRecords Own(NoticedChange[]? noticed = null, ActionRun[]? runs = null, MinuteRecord[]? minutes = null) => new()
    {
        Runs = new(runs ?? []),
        Minutes = new(minutes ?? []),
        Noticed = new(noticed ?? [], Now.AddDays(-60)),
    };

    private static Timeline Build(WindowsRecords windows, OwnRecords? own = null) => TimelineBuilder.Build(windows, own ?? Own(), Now, Utc);

    private static InstalledApp Desktop(string name, string version, DateOnly? on, string? folder = null) => new(name, name, null, version, null, on, AppKind.Desktop, folder, false);

    private static InstalledApp Store(string package, string name, string version, DateTimeOffset at) => new(package + "_8wekyb3d8bbwe", name, null, version, null, null, AppKind.Store, null, false) { InstalledAt = at };

    private static StabilityEvent Crash(double daysAgo, string app = "PhotoStudio.exe", string? path = null) => new(Now.AddDays(-daysAgo), StabilityKind.AppCrash, app, null) { AppPath = path };

    private static DateOnly Day(int daysAgo) => DateOnly.FromDateTime(Now.AddDays(-daysAgo).UtcDateTime);

    [Fact]
    public void One_update_seen_by_three_sources_is_one_entry_with_the_best_of_each()
    {
        DateTimeOffset at = Now.AddDays(-4);
        Timeline timeline = Build(
            Windows(
                installers: [new(at, InstallerAct.Installed, "Photo Studio 15.2", "15.2"), new(at.AddSeconds(20), InstallerAct.Removed, "Photo Studio 15.1", "15.1")],
                apps: [Desktop("Photo Studio 15.2", "15.2", Day(4))]),
            Own([new(StatePart.Apps, "Desktop/x", "Photo Studio 15.2", NoticedAct.Updated, "15.1", "15.2", at.AddHours(-3), at.AddHours(6))]));
        Change change = Assert.Single(timeline.Changes);
        Assert.Equal("Photo Studio 15.2 was updated from 15.1 to 15.2", change.Title);
        Assert.Equal(ChangeTime.At(at), change.When);
        Assert.Equal([ChangeSource.Installer, ChangeSource.AppRecords, ChangeSource.Memory], change.Sources);
    }

    [Fact]
    public void An_app_tried_for_five_minutes_was_installed_and_removed()
    {
        DateTimeOffset at = Now.AddDays(-4);
        Timeline timeline = Build(Windows(installers: [new(at, InstallerAct.Installed, "Alpha", "1.0"), new(at.AddMinutes(5), InstallerAct.Removed, "Alpha", "1.0")]));
        Assert.Equal(["Alpha was removed", "Alpha was installed, version 1.0"], timeline.Changes.Select(c => c.Title));
    }

    [Fact]
    public void A_Store_app_gets_its_name_and_only_the_first_entry_may_be_an_installation()
    {
        Timeline timeline = Build(Windows(
            updates: [new(Now.AddDays(-9), "9NBLGGH4NNS1-Maker.Notes", true), new(Now.AddDays(-2), "9NBLGGH4NNS1-Maker.Notes", true), new(Now.AddDays(-3), "9NBLGGH4NNS2-Microsoft.VCLibs.140.00", true)],
            apps: [Store("Maker.Notes", "Notes", "2.0", Now.AddDays(-2).AddSeconds(40))]));
        Assert.Equal(["Notes was updated to 2.0", "Notes was installed or updated"], timeline.Changes.Where(c => !c.IsRoutine).Select(c => c.Title));
        Assert.Contains("VCLibs", Assert.Single(timeline.Changes, c => c.IsRoutine).Title);
    }

    [Fact]
    public void An_app_registered_twice_is_listed_once()
    {
        DateTimeOffset at = Now.AddDays(-4);
        Assert.Single(Build(Windows(installers: [new(at, InstallerAct.Installed, "Subsystem", "3.0")], apps: [Store("Maker.Subsystem", "Subsystem", "3.0.0.0", at.AddSeconds(3))])).Changes);
    }

    [Fact]
    public void Virus_definitions_are_one_routine_entry_a_day()
    {
        UpdateRecord[] updates = [.. Enumerable.Range(0, 6).Select(i => new UpdateRecord(Now.AddDays(-2).AddHours(-i), "Security Intelligence Update - KB2267602 (Version 1." + i + ")", false))];
        Change change = Assert.Single(Build(Windows(updates)).Changes);
        Assert.True(change.IsRoutine);
        Assert.Contains("6 times", change.Title);
    }

    [Fact]
    public void Drivers_installed_together_are_one_entry_and_not_repeated_from_Windows_Update()
    {
        DateTimeOffset at = Now.AddDays(-4);
        DriverRecord Driver(string name, int package, int minute, string version) => new(name, $"oem{package}.inf", version, at.AddMinutes(minute), at.AddYears(-1));
        Timeline timeline = Build(Windows(
            updates: [new(at, "Intel - System - 2406.5.5.0", false), new(at.AddDays(-9), "Maker - Net - 1.2.3.4", false)],
            drivers: [Driver("Graphics", 1, 0, "32.0.1.2"), Driver("Sound", 2, 5, "2406.5.5.0"), Driver("Sound 2", 2, 5, "2406.5.5.0")]));
        Assert.Equal(["2 drivers were installed", "Maker - Net - 1.2.3.4 was installed by Windows Update"], timeline.Changes.Select(c => c.Title));
        Assert.All(timeline.Changes, c => Assert.Equal(ChangeKind.Driver, c.Kind));
        Assert.Contains("Sound and 1 more device got a new driver, version 2406.5.5.0", timeline.Changes[0].Parts);
    }

    [Fact]
    public void Only_a_clock_that_was_really_changed_is_listed()
    {
        ClockRecord Jump(double hours, bool bySoftware) => new(Now.AddDays(-3), Now.AddDays(-3).AddHours(hours), bySoftware);
        Assert.Empty(Build(Windows(clock: [Jump(9, false), Jump(0.01, true)])).Changes);
        Assert.Contains("back by 2 hours", Assert.Single(Build(Windows(clock: [Jump(-2, true)])).Changes).Title);
        Assert.Contains("ahead by 1 hour", Assert.Single(Build(Windows(clock: [Jump(1, true)])).Changes).Title);
    }

    [Fact]
    public void Entries_outside_the_period_or_in_the_future_are_left_out()
    {
        Timeline timeline = Build(Windows(apps: [Desktop("Old", "1", Day(40)), Desktop("Today", "1", Day(0)), Desktop("Future", "1", Day(-300))]));
        Assert.Equal("Today", Assert.Single(timeline.Changes).Apps.Single());
    }

    private static ActionRun Run(PlanStep step, StepStatus status, DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(),
        Plan = new ActionPlan { Title = "Do it", Why = "", Steps = [step], ExpectedBenefit = "", SideEffects = [], Reversibility = Reversibility.Full, HowToReverse = "" },
        StartedAt = at,
        FinishedAt = at.AddSeconds(1),
        Status = RunStatus.Completed,
        Steps = [new StepRecord(0, step, new StepResult(status, "") { RestoreData = "x" })],
    };

    [Fact]
    public void Only_a_step_that_changed_the_app_itself_explains_its_update()
    {
        DateTimeOffset at = Now.AddDays(-4);
        WindowsRecords records = Windows(apps: [Desktop("Chat", "2", Day(4))]);
        var was = new StepState("1", "Before");
        Assert.Single(Build(records, Own(runs: [Run(new UpdateStep("Maker.Chat", "Chat", "2") { Before = was }, StepStatus.Succeeded, at)])).Changes);

        // Switching its startup entry, removing it, or an update that did not happen, is not why it was updated.
        Assert.Equal(2, Build(records, Own(runs: [Run(new StartupStep("Chat", StartupSource.UserRegistry, false) { Before = was, Command = "" }, StepStatus.Succeeded, at)])).Changes.Count);
        Assert.Equal(2, Build(records, Own(runs: [Run(new RemoveAppStep("Chat_1", "Chat", "Maker", "") { Before = was }, StepStatus.Succeeded, at)])).Changes.Count);
        Assert.Equal(["Chat"], Build(records, Own(runs: [Run(new UpdateStep("Maker.Chat", "Chat", "2") { Before = was }, StepStatus.Failed, at)])).Changes.Single().Apps);
    }

    [Fact]
    public void What_SystemLens_did_itself_is_listed_once_with_its_way_back()
    {
        DateTimeOffset at = Now.AddDays(-4);
        var step = new SettingStep("theme", "Theme", 0, "Dark", "") { Before = new("1", "Light") };
        NoticedChange Noticed(string before, string after, int hour) => new(StatePart.Settings, "theme", "Theme", NoticedAct.Changed, before, after, at.AddHours(hour - 1), at.AddHours(hour));
        Change change = Assert.Single(Build(Windows(), Own([Noticed("Light", "Dark", 1)], [Run(step, StepStatus.Succeeded, at)])).Changes);
        Assert.Equal((ChangeKind.BySystemLens, "history"), (change.Kind, change.Action!.Destination));

        // Putting it back is not a change by something else either, but a change to a third value is.
        Assert.Single(Build(Windows(), Own([Noticed("Light", "Dark", 1), Noticed("Dark", "Light", 30)], [Run(step, StepStatus.Restored, at)])).Changes);
        Assert.Equal(2, Build(Windows(), Own([Noticed("Dark", "Other", 30)], [Run(step, StepStatus.Succeeded, at)])).Changes.Count);
        Assert.Empty(Build(Windows(), Own(runs: [Run(step, StepStatus.Failed, at)])).Changes);
    }

    [Fact]
    public void A_problem_that_returns_after_a_quiet_week_begins_again()
    {
        Timeline timeline = Build(Windows(failures: [Crash(20), Crash(19), Crash(5), Crash(3), Crash(4, "other.exe")]));
        Assert.Equal([(2, true), (1, false), (2, false)], timeline.Problems.Select(p => (p.Occurrences.Count, p.EarlierAt is not null)));
        Problem again = timeline.Problems[0];
        Assert.Equal((Now.AddDays(-5), Now.AddDays(-19)), (again.First, again.EarlierAt));
    }

    [Fact]
    public void An_update_of_the_failing_app_stands_out_and_is_never_called_the_cause()
    {
        Timeline timeline = Build(Windows(
            installers: [new(Now.AddDays(-5).AddHours(-2), InstallerAct.Installed, "Photo Studio 15.2", "15.2"), new(Now.AddDays(-6), InstallerAct.Installed, "Beta", "1")],
            failures: [Crash(5), Crash(3)]));
        (HappenedBefore before, EarlierChange change) = HappenedBefore.Standout(timeline, Utc)!.Value;
        Assert.Equal((Fit.SameApp, "PhotoStudio.exe crashed"), (change.Fit, before.Problem.Title));
        Assert.Equal("2 hours before", change.Gap);
        Assert.Equal([Fit.SameApp, Fit.OnlyTiming], before.Changes.Select(c => c.Fit));
        Assert.All(before.Changes.Select(c => c.Sureness).Concat(before.Checks).Append(before.Remark!), t => Assert.DoesNotContain("caus", t, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(@"D:\Apps\Mystic\LightKeeper.exe", "Control Center")]
    [InlineData(@"C:\Program Files\WindowsApps\Maker.Notes_2.0.0.0_x64__8wekyb3d8bbwe\n\helper.exe", "Notes")]
    [InlineData(@"D:\Apps2\LightKeeper.exe", null)]
    [InlineData(@"C:\Program Files\Other\LightKeeper.exe", null)]
    public void A_program_belongs_to_the_app_in_whose_folder_it_is(string path, string? owner)
    {
        Timeline timeline = Build(Windows(
            apps: [Desktop("Control Center", "2", Day(8), @"D:\Apps\"), Desktop("Careless", "2", Day(8), @"C:\Program Files"), Store("Maker.Notes", "Notes", "2.0", Now.AddDays(-8))],
            failures: [Crash(6, "helper.exe", path)]));
        Assert.Equal(owner, timeline.Problems.Single().BelongsTo);
        Assert.Equal(owner is null ? 0 : 1, HappenedBefore.Of(timeline.Problems.Single(), timeline, Utc).Changes.Count(c => c.Fit == Fit.SameApp));
    }

    [Fact]
    public void A_date_on_the_day_of_the_problem_leaves_the_order_open()
    {
        Timeline timeline = Build(Windows(apps: [Desktop("Photo Studio", "2", Day(5))], failures: [Crash(5), Crash(4)]));
        EarlierChange change = Assert.Single(HappenedBefore.Of(timeline.Problems.Single(), timeline, Utc).Changes);
        Assert.Equal(Fit.OrderUnknown, change.Fit);
        Assert.Null(HappenedBefore.Standout(timeline, Utc));
    }

    [Fact]
    public void A_problem_in_the_middle_of_several_installations_still_shows_them()
    {
        DateTimeOffset at = Now.AddDays(-5);
        InstallerRecord[] evening = [.. Enumerable.Range(0, 4).Select(i => new InstallerRecord(at.AddMinutes((i * 20) - 30), InstallerAct.Installed, "App " + (char)('A' + i) + "x", "1"))];
        Timeline timeline = Build(Windows(installers: evening, failures: [Crash(5)]));
        EarlierChange change = Assert.Single(HappenedBefore.Of(timeline.Problems.Single(), timeline, Utc).Changes);
        Assert.Equal((Fit.OrderUnknown, 4), (change.Fit, change.Change.Parts.Count));
        Assert.Contains("still going on", change.Sureness);
    }

    [Fact]
    public void A_problem_that_is_older_than_the_change_is_not_blamed_on_it()
    {
        Timeline timeline = Build(Windows(installers: [new(Now.AddDays(-5), InstallerAct.Installed, "Photo Studio", "2")], failures: [Crash(20), Crash(4), Crash(3)]));
        Assert.Equal(Fit.ProblemIsOlder, HappenedBefore.Of(timeline.Problems[0], timeline, Utc).Changes.Single().Fit);
        Assert.Null(HappenedBefore.Standout(timeline, Utc));
    }

    [Fact]
    public void Nothing_stands_out_where_something_changes_all_the_time()
    {
        InstallerRecord[] often = [.. Enumerable.Range(1, 28).Select(d => new InstallerRecord(Now.AddDays(-d), InstallerAct.Installed, "App " + (char)('A' + (d % 26)) + "x", "1"))];
        StabilityEvent[] shutdowns = [new(Now.AddDays(-4.5), StabilityKind.UnexpectedShutdown, null, null), new(Now.AddDays(-2.5), StabilityKind.UnexpectedShutdown, null, null)];
        Timeline busy = Build(Windows(installers: often, shutdowns: shutdowns));
        Assert.Null(HappenedBefore.Standout(busy, Utc));
        Assert.Contains("nearly always", HappenedBefore.Of(busy.Problems.Single(), busy, Utc).Remark);

        // The same shutdowns after the only driver in a month are worth a look.
        Timeline calm = Build(Windows(drivers: [new("Graphics", "oem1.inf", "2", Now.AddDays(-5), null)], shutdowns: shutdowns));
        Assert.Equal(Fit.OnlyTiming, HappenedBefore.Standout(calm, Utc)!.Value.Change.Fit);
        Assert.DoesNotContain("nearly always", HappenedBefore.Of(calm.Problems.Single(), calm, Utc).Remark);
    }

    [Fact]
    public void A_missing_source_is_named_and_never_reads_as_no_change()
    {
        WindowsRecords windows = Windows(failures: [Crash(5)]) with { Updates = Reading.Missing<UpdateRecord>("Windows does not let this account read it."), Installers = new([], Now.AddDays(-6)) };
        Timeline timeline = Build(windows, Own() with { Noticed = Reading.Off<NoticedChange>(null, null, "Turned off in Settings.") });
        Assert.Equal([SourceState.Missing, SourceState.Off, SourceState.Missing], timeline.Missing.Select(s => s.State));
        IReadOnlyList<string> unknown = HappenedBefore.Of(timeline.Problems.Single(), timeline, Utc).Unknown;
        Assert.Contains("Windows Update: Windows does not let this account read it.", unknown);
        Assert.Contains(unknown, u => u.StartsWith("Windows Installer: the record only begins", StringComparison.Ordinal));
        Assert.Contains(unknown, u => u.Contains("Turned off", StringComparison.Ordinal));
        Assert.All(timeline.Sources, s => Assert.All(new[] { s.Name, s.Shows, s.Place, s.Exactness, s.Limits, s.Note }, t => Assert.NotEmpty(t)));
    }

    [Fact]
    public void A_problem_near_the_start_of_the_record_may_be_older()
    {
        WindowsRecords windows = Windows() with { AppFailures = new([Crash(5), Crash(4)], Now.AddDays(-6)) };
        Timeline timeline = Build(windows with { Drivers = new([new("Graphics", "oem1.inf", "2", Now.AddDays(-5.5), null)]) });
        Assert.Contains(HappenedBefore.Of(timeline.Problems.Single(), timeline, Utc).Unknown, u => u.Contains("may be older", StringComparison.Ordinal));
        Assert.Null(HappenedBefore.Standout(timeline, Utc));
    }

    [Fact]
    public void A_changed_clock_is_said_beside_the_problem()
    {
        Timeline timeline = Build(Windows(clock: [new(Now.AddDays(-5), Now.AddDays(-5).AddHours(-3), true)], failures: [Crash(5)]));
        HappenedBefore before = HappenedBefore.Of(timeline.Problems.Single(), timeline, Utc);
        Assert.Empty(before.Changes);
        Assert.Contains(before.Unknown, u => u.Contains("clock", StringComparison.Ordinal));
    }

    [Fact]
    public void A_PC_without_problems_or_records_builds_an_empty_timeline()
    {
        Timeline timeline = Build(Windows());
        Assert.Empty(timeline.Changes);
        Assert.Empty(timeline.Problems);
        Assert.Null(HappenedBefore.Standout(timeline, Utc));
    }
}
