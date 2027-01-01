using SystemLens.Core.Actions;
using SystemLens.Core.Changes;
using SystemLens.Core.History;
using SystemLens.Core.Profiles;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Tests;

public sealed class ProfileTests : IDisposable
{
    private static readonly SettingsCatalog Catalog = SettingsCatalog.Load();
    private static readonly ProfileCatalog Profiles = ProfileCatalog.Load();
    private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
    private readonly FakeWindows _windows = new();
    private HistoryStore _store;
    private ActionExecutor _executor;
    private ProfileSwitch _switch;

    public ProfileTests() => (_store, _executor, _switch) = Open(Catalog);

    public void Dispose()
    {
        _executor.Dispose();
        _store.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private (HistoryStore Store, ActionExecutor Executor, ProfileSwitch Switch) Open(SettingsCatalog catalog)
    {
        var store = new HistoryStore(Path.Combine(_folder, "h.db"));
        var executor = new ActionExecutor([new SettingStepHandler(_windows, catalog)], store);
        return (store, executor, new ProfileSwitch(store, executor, catalog, _windows));
    }

    /// <summary>What a start after a crash, a restart or an update does.</summary>
    private void Restart(SettingsCatalog? catalog = null)
    {
        _executor.Dispose();
        _store.Dispose();
        (_store, _executor, _switch) = Open(catalog ?? Catalog);
        _store.MarkInterruptedRuns();
    }

    private ActionPlan Plan(string id, params string[] without)
    {
        Profile profile = Profiles.Find(id)!;
        ActiveProfile? ending = _switch.Read();
        ProfileItemState[] chosen = [.. ProfileItemState.Of(profile, Catalog, _windows, ending).Where(i => i.Status == ProfileItemStatus.Offered && !without.Contains(i.Item.Setting))];
        return new PlanFactory([new SettingStepHandler(_windows, Catalog)]).SwitchOn(profile, chosen, ending).Plan;
    }

    private async Task<ActionRun> SwitchOn(string id, params string[] without)
    {
        ActionPlan plan = Plan(id, without);
        return (await _switch.SwitchOnAsync(Profiles.Find(id)!, plan.Approve(plan.Fingerprint), null, default)).Started;
    }

    private Task<ActionRun> End() => _switch.EndAsync(_switch.Read()!.Run, null, default);

    [Fact]
    public void Every_profile_names_documented_settings_and_can_be_put_back_completely()
    {
        Assert.Equal(["gaming", "work", "battery", "quiet"], Profiles.Profiles.Select(p => p.Id));
        Assert.All(Profiles.Profiles, p =>
        {
            Assert.NotEmpty(p.Items);
            Assert.Equal(p.Items.Count, p.Items.DistinctBy(i => i.Setting).Count());
            Assert.All(p.Links, l => Assert.StartsWith("ms-settings:", l.Page, StringComparison.Ordinal));
            Assert.All(p.Items, i =>
            {
                WindowsSetting setting = Catalog.Find(i.Setting)!;
                Assert.True(setting is { Key: not null, UndoNote: null }, i.Setting + " must be changeable and leave nothing behind.");
                Assert.True(setting.Choice(i.Value) is { OnlyInWindows: null }, i.Setting);
            });
            foreach (string text in p.Items.SelectMany(i => new[] { i.Gain, i.Loss }).Concat(p.Links.Select(l => l.Why)).Append(p.What).Append(p.Limits))
            {
                Assert.EndsWith(".", text);
                Assert.DoesNotMatch("(?i)boost|optimi[sz]e|registry|—", text);
            }
        });
    }

    [Fact]
    public async Task Ending_brings_back_every_number_and_not_set()
    {
        _windows.Put("notifications-badges", 1);
        ActionRun run = await SwitchOn("quiet");
        Assert.Equal((RunStatus.Completed, 3), (run.Status, run.Steps.Count));
        ActiveProfile on = _switch.Read()!;
        Assert.Equal(("quiet", "Quiet", run.StartedAt.ToUnixTimeMilliseconds()), (on.Id, on.Name, on.Since.ToUnixTimeMilliseconds()));
        Assert.All(on.Items, i => Assert.Equal(ActiveItemStatus.On, i.Status));

        Restart();
        Assert.Equal("quiet", _switch.Read()!.Id);
        ActionRun ended = await End();
        Assert.All(ended.Steps, s => Assert.Equal(StepStatus.Restored, s.Result.Status));
        Assert.Equal(new Dictionary<string, int> { ["notifications-badges"] = 1 }, _windows.Stored);
        Assert.Null(_switch.Read());
        Assert.Null(_store.GetSetting(ProfileSwitch.OnSetting));
    }

    [Fact]
    public async Task Parts_that_were_taken_out_or_are_so_already_are_not_touched()
    {
        _windows.Put("notifications-flashing", 0);
        ActionRun run = await SwitchOn("quiet", without: "notifications-badges");
        Assert.Equal(["notifications-start-tips"], run.Plan.Steps.OfType<SettingStep>().Select(s => s.SettingId));
        await End();
        Assert.Equal(new Dictionary<string, int> { ["notifications-flashing"] = 0 }, _windows.Stored);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(null)]
    public async Task A_newer_choice_stays_is_named_and_does_not_hold_up_the_rest(int? newer)
    {
        _windows.Put("taskbar-labels", 0);
        await SwitchOn("work");
        _windows.Put("taskbar-labels", newer); // Clearing it is a choice as well.
        ActiveItem changed = Assert.Single(_switch.Read()!.Items, i => i.Status == ActiveItemStatus.Changed);
        Assert.Equal(("taskbar-labels", "Stays"), (changed.Step.SettingId, changed.Afterwards));

        ActionRun ended = await End();
        Assert.StartsWith(ActionExecutor.LeftAlone, ended.Steps[0].Result.Message, StringComparison.Ordinal);
        Assert.Equal([StepStatus.Succeeded, StepStatus.Restored, StepStatus.Restored], ended.Steps.Select(s => s.Result.Status));
        Assert.Equal(newer is { } n ? new Dictionary<string, int> { ["taskbar-labels"] = n } : [], _windows.Stored);
        Assert.Null(_switch.Read());

        // Later it happens to be what the profile had set. That must not bring the profile back, or an undo of the choice.
        _windows.Put("taskbar-labels", 1);
        Restart();
        Assert.Null(_switch.Read());
        Assert.False(_store.Recent(1)[0].CanRestore);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public async Task A_crash_while_switching_on_leaves_a_profile_that_can_be_ended(int step, bool afterTheWrite)
    {
        _windows.Put("notifications-badges", 1);
        _windows.CrashAt = (step, afterTheWrite);
        await Assert.ThrowsAsync<OutOfMemoryException>(() => SwitchOn("quiet"));
        _windows.CrashAt = null;
        Restart();

        ActiveProfile on = _switch.Read()!;
        Assert.True(on.WasInterrupted);
        Assert.Equal(step + 1, on.Items.Count);
        Assert.Equal(afterTheWrite ? 0 : 1, on.Items.Count(i => i.Status == ActiveItemStatus.AsBefore));
        await End();
        Assert.Equal(new Dictionary<string, int> { ["notifications-badges"] = 1 }, _windows.Stored);
        Assert.Null(_switch.Read());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public async Task A_crash_while_ending_leaves_the_rest_to_be_ended(int step, bool afterTheWrite)
    {
        _windows.Put("notifications-badges", 1);
        await SwitchOn("quiet");
        _windows.CrashAt = (step, afterTheWrite);
        await Assert.ThrowsAsync<OutOfMemoryException>(End);
        _windows.CrashAt = null;
        Restart();

        ActiveProfile on = _switch.Read()!;
        Assert.Equal((step > 0, 3 - step), (on.IsPartlyEnded, on.Items.Count));
        await End();
        Assert.Equal(new Dictionary<string, int> { ["notifications-badges"] = 1 }, _windows.Stored);
        Assert.Null(_switch.Read());
    }

    [Fact]
    public async Task From_one_profile_to_another_the_original_state_is_never_lost()
    {
        _windows.Put("notifications-start-tips", 1);
        await SwitchOn("work");
        ActionPlan plan = Plan("quiet");
        Assert.Contains("Work ends first", plan.Why);

        // Work turned the tips off. Quiet wants the same, and the review starts from how it was before Work.
        Assert.Equal("On", plan.Steps.OfType<SettingStep>().Single(s => s.SettingId == "notifications-start-tips").Before.Description);
        ActionRun quiet = await SwitchOn("quiet");
        Assert.Equal(RunStatus.Completed, quiet.Status);
        Assert.Equal("quiet", _switch.Read()!.Id);
        Assert.Equal(["notifications-badges", "notifications-flashing", "notifications-start-tips"], _windows.Stored.Keys.Order());
        Assert.False(_store.Recent(2)[1].CanRestore);

        await SwitchOn("gaming");
        await End();
        Assert.Equal(new Dictionary<string, int> { ["notifications-start-tips"] = 1 }, _windows.Stored);
    }

    [Fact]
    public async Task The_second_profile_does_not_start_when_the_first_cannot_end()
    {
        await SwitchOn("work");
        ActionPlan plan = Plan("gaming", "game-mode");
        _windows.Managed.Add("NoTaskGrouping");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _switch.SwitchOnAsync(Profiles.Find("gaming")!, plan.Approve(plan.Fingerprint), null, default));
        Assert.Contains("Work did not end completely", ex.Message);
        ActiveProfile on = _switch.Read()!;
        Assert.Equal(("work", true, "taskbar-labels"), (on.Id, on.IsPartlyEnded, Assert.Single(on.Items).Step.SettingId));
        Assert.Equal(["taskbar-labels"], _windows.Stored.Keys);
    }

    [Fact]
    public async Task A_policy_that_appears_holds_back_one_setting_and_it_can_be_ended_later_or_left()
    {
        await SwitchOn("work");
        _windows.Managed.Add("NoTaskGrouping");
        ActiveItem blocked = Assert.Single(_switch.Read()!.Items, i => i.Status == ActiveItemStatus.Blocked);
        Assert.Equal(SettingsCheck.Managed, blocked.Reason);
        await End();
        Assert.Equal(["taskbar-labels"], _windows.Stored.Keys);
        Assert.Equal("work", _switch.Read()!.Id);

        Restart();
        _windows.Managed.Clear();
        await End();
        Assert.Empty(_windows.Stored);
        Assert.Null(_switch.Read());

        await SwitchOn("work");
        _windows.Managed.Add("NoTaskGrouping");
        await End();
        _switch.LetGo();
        Assert.Null(_switch.Read());
        Assert.True(_store.Recent(1)[0].CanRestore); // History can still undo it.
    }

    [Fact]
    public async Task A_setting_that_is_gone_from_the_list_is_named_and_the_others_go_back()
    {
        await SwitchOn("work");
        Restart(new SettingsCatalog(Catalog.Settings.Where(s => s.Id != "explorer-extensions")));
        Assert.Contains("does not know the setting", Assert.Single(_switch.Read()!.Items, i => i.Status == ActiveItemStatus.Blocked).Reason);
        await End();
        Assert.Equal(["explorer-extensions"], _windows.Stored.Keys);
        Restart();
        await End();
        Assert.Empty(_windows.Stored);
    }

    [Fact]
    public async Task A_profile_that_changed_nothing_is_not_on()
    {
        ActionPlan plan = Plan("gaming", "game-mode");
        _windows.Put("notifications-flashing", 1); // Changed since the review, so the only step is skipped.
        ActionRun run = (await _switch.SwitchOnAsync(Profiles.Find("gaming")!, plan.Approve(plan.Fingerprint), null, default)).Started;
        Assert.Equal(RunStatus.Failed, run.Status);
        Assert.Null(_switch.Read());
        Assert.Null(_store.GetSetting(ProfileSwitch.OnSetting));

        _store.SetSetting(ProfileSwitch.OnSetting, "{ damaged");
        Assert.Null(_switch.Read());
    }

    [Fact]
    public async Task Undoing_it_in_history_ends_the_profile_as_well()
    {
        await SwitchOn("battery");
        await _executor.RestoreAsync(_store.Recent(1)[0], null, default);
        Assert.Null(_switch.Read());
        Assert.Empty(_windows.Stored);
    }

    [Fact]
    public async Task A_profile_is_one_change_on_the_timeline()
    {
        _windows.Put("look-windows", 1);
        _windows.Put("look-transparency", 1);
        await SwitchOn("battery");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        NoticedChange noticed = new(StatePart.Settings, "look-apps", "Colours of apps", NoticedAct.Changed, "Light", "Dark", now.AddHours(-1), now.AddMinutes(1));
        Timeline timeline = TimelineBuilder.Build(new WindowsRecords { Apps = new([]), Installers = new([]), Updates = new([]), Drivers = new([]), Clock = new([]), Shutdowns = new([]), AppFailures = new([]) }, new OwnRecords { Runs = new(_store.Recent(5)), Minutes = new([]), Noticed = new([noticed]) }, now.AddMinutes(2), TimeZoneInfo.Utc);
        Change change = Assert.Single(timeline.Changes);
        Assert.Equal("SystemLens: Switch on the profile Battery", change.Title);
        Assert.Equal(3, change.Parts.Count);
    }

    internal sealed class FakeWindows : IWindowsSettings
    {
        private int _writes;

        public int Build => 26200;
        public bool HasAdminRights => false;
        public Dictionary<string, int> Stored { get; } = [];
        public HashSet<string> Managed { get; } = [];

        /// <summary>Ends the program at the given write, before or after it. The executor lets this kind of failure through, as a crash would.</summary>
        public (int Write, bool After)? CrashAt
        {
            get;
            set
            {
                field = value;
                _writes = 0;
            }
        }

        public void Put(string id, int? value)
        {
            if (value is { } number)
            {
                Stored[id] = number;
            }
            else
            {
                Stored.Remove(id);
            }
        }

        public StoredValue Read(WindowsSetting setting) => Stored.TryGetValue(setting.Id, out int number) ? new StoredValue(StoredKind.Number, number) : StoredValue.NotSet;

        public IReadOnlyList<StoredValue> ReadPolicy(SettingPolicy policy) => Managed.Contains(policy.Value ?? policy.Mdm!) ? [new StoredValue(StoredKind.Number, 1)] : [];

        public PowerTimes ReadPower(PowerReading reading) => new(null, null, null, null, false, false);

        public IReadOnlyList<string> MissingKeys(WindowsSetting setting) => [];

        public IReadOnlyList<string> Write(WindowsSetting setting, int number)
        {
            Store(() => Put(setting.Id, number));
            return [];
        }

        public void Clear(WindowsSetting setting, IReadOnlyList<string> madeKeys) => Store(() => Put(setting.Id, null));

        private void Store(Action write)
        {
            bool now = CrashAt?.Write == _writes++;
            if (!now || CrashAt!.Value.After)
            {
                write();
            }

            if (now)
            {
                throw new OutOfMemoryException("The program ended here.");
            }
        }
    }
}
