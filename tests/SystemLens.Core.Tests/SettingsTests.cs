using System.Text.Json;
using SystemLens.Core.Actions;
using SystemLens.Core.History;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private static readonly SettingsCatalog Catalog = SettingsCatalog.Load();
    private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
    private readonly HistoryStore _store;
    private readonly FakeSettings _windows = new();
    private readonly SettingStepHandler _handler;
    private readonly ActionExecutor _executor;

    public SettingsTests()
    {
        _store = new HistoryStore(Path.Combine(_folder, "h.db"));
        _handler = new SettingStepHandler(_windows, Catalog);
        _executor = new ActionExecutor([_handler], _store);
    }

    public void Dispose()
    {
        _executor.Dispose();
        _store.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static WindowsSetting Get(string id) => Catalog.Find(id)!;

    private ProposedPlan Plan(params (string Id, int Data)[] wanted) =>
        new PlanFactory([_handler]).ChangeSettings([.. wanted.Select(w => new SettingRequest(Get(w.Id), Get(w.Id).Choice(w.Data)!))]);

    private Task<ActionRun> Run(ActionPlan plan) => _executor.RunAsync(plan.Approve(plan.Fingerprint), null, default);

    [Fact]
    public void Every_setting_is_fully_described_or_says_why_it_is_left_to_windows()
    {
        Assert.Equal(Catalog.Settings.Count, Catalog.Settings.DistinctBy(s => s.Name).Count());
        Assert.Equal(Enum.GetValues<SettingGroup>(), Catalog.Settings.Select(s => s.Group).Distinct());
        Assert.All(Catalog.Settings, s =>
        {
            Assert.Matches("^[a-z]+(-[a-z]+)+$", s.Id);
            Assert.Matches(s.Undocumented ? "^https://" : "^https://(learn\\.microsoft\\.com|support\\.microsoft\\.com|github\\.com/microsoft)/", s.Source);
            Assert.True(s.Page is null || s.Page.StartsWith("ms-settings:", StringComparison.Ordinal), s.Id);
            Assert.True(s.Group != SettingGroup.Privacy || s.Limits is not null, s.Id + " must say what it does not stop.");
            bool changeable = s.IsKept;
            Assert.True(new object?[] { s.Key, s.Parameter, s.Service }.Count(k => k is not null) <= 1, s.Id);
            Assert.True(s.IsTweak == (s.Downside is not null && s.Speed is not null), s.Id + " must say what it costs and what is known about speed.");
            Assert.All(s.Choices, c => Assert.True(!c.IsUnset || (c.Data == s.Default && s.Key is not null), s.Id));
            Assert.True(changeable ^ (s.OnlyInWindows is not null), s.Id);
            if (changeable)
            {
                Assert.True((s.Key is null) == (s.Value is null) && s.Choices.Count >= 2 && s.Choice(s.Default) is not null, s.Id);
                Assert.Equal(s.Choices.Count, s.Choices.DistinctBy(c => c.Data).Count());
                Assert.Contains(s.Choices, c => c.OnlyInWindows is null);
            }
            else
            {
                Assert.True(s.Page is not null && s.Choices.Count == 0 && (s.DefaultText is not null || s.Reads is not null), s.Id);
            }

            Assert.All(s.Policies, p => Assert.True(p is { Key: not null, Value: not null, Mdm: null } || (p is { Key: null, Value: null } && p.Mdm!.Split('/').Length == 2), s.Id));
            foreach (string text in new[] { s.What, s.Limits, s.UndoNote, s.OnlyInWindows, s.Downside, s.Speed }.Concat(s.Choices.SelectMany(c => new[] { c.Effect, c.OnlyInWindows })).OfType<string>())
            {
                Assert.EndsWith(".", text);
                Assert.DoesNotMatch("(?i)recommended (setting|choice)|you should|registry|spyware|—", text);
            }
        });
    }

    /// <summary>Everything that can ever be written, spelled out. A new line here needs a source and a look at what it does to security.</summary>
    [Fact]
    public void Only_these_values_can_be_written()
    {
        Assert.Equal(
            [
                "Control Panel\\Accessibility\\DynamicScrollbars",
                "Control Panel\\International\\User Profile\\HttpAcceptLanguageOptOut",
                "Control Panel\\Keyboard\\InitialKeyboardIndicators",
                "PC SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer\\SettingsPageVisibility",
                "PC SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System\\VerboseStatus",
                "PC SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\TextInput\\AllowLinguisticDataCollection",
                "PC SOFTWARE\\Microsoft\\Windows\\Dwm\\OverlayTestMode",
                "PC SOFTWARE\\Policies\\Microsoft\\Edge\\BackgroundModeEnabled",
                "PC SOFTWARE\\Policies\\Microsoft\\Edge\\EdgeShoppingAssistantEnabled",
                "PC SOFTWARE\\Policies\\Microsoft\\Edge\\PersonalizationReportingEnabled",
                "PC SOFTWARE\\Policies\\Microsoft\\Edge\\ShowRecommendationsEnabled",
                "PC SOFTWARE\\Policies\\Microsoft\\Edge\\StartupBoostEnabled",
                "PC SOFTWARE\\Policies\\Microsoft\\Power\\PowerSettings\\f15576e8-98b7-4186-b944-eafa664402d9\\DCSettingIndex",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\AdvertisingInfo\\DisabledByGroupPolicy",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\AppPrivacy\\LetAppsRunInBackground",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection\\AllowTelemetry",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection\\DoNotShowFeedbackNotifications",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\DeliveryOptimization\\DODownloadMode",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\Device Metadata\\PreventDeviceMetadataFromNetwork",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\Explorer\\HideRecommendedSection",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\LocationAndSensors\\DisableLocation",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\System\\DisableAcrylicBackgroundOnLogon",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\System\\PublishUserActivities",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsAI\\DisableAIDataAnalysis",
                "PC SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsAI\\DisableClickToDo",
                "PC SOFTWARE\\Policies\\WindowsNotepad\\DisableAIFeatures",
                "PC SYSTEM\\CurrentControlSet\\Control\\CrashControl\\DisplayParameters",
                "PC SYSTEM\\CurrentControlSet\\Control\\FileSystem\\LongPathsEnabled",
                "PC SYSTEM\\CurrentControlSet\\Control\\Session Manager\\DisableWpbtExecution",
                "PC SYSTEM\\CurrentControlSet\\Control\\TimeZoneInformation\\RealTimeIsUniversal",
                "PC SYSTEM\\CurrentControlSet\\Services\\Tcpip6\\Parameters\\DisabledComponents",
                "Software\\Classes\\CLSID\\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\\InprocServer32\\",
                "Software\\Classes\\CLSID\\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}\\System.IsPinnedToNameSpaceTree",
                "Software\\Classes\\CLSID\\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}\\System.IsPinnedToNameSpaceTree",
                "Software\\Classes\\Local Settings\\Software\\Microsoft\\Windows\\Shell\\Bags\\AllFolders\\Shell\\FolderType",
                "Software\\Microsoft\\GameBar\\AutoGameModeEnabled",
                "Software\\Microsoft\\Shell\\USB\\NotifyOnUsbErrors",
                "Software\\Microsoft\\Shell\\USB\\NotifyOnWeakCharger",
                "Software\\Microsoft\\Speech_OneCore\\Settings\\OnlineSpeechPrivacy\\HasAccepted",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\Hidden",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\HideFileExt",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\IsBatteryPercentageEnabled",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\LaunchTo",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\ShowCompColor",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\ShowSecondsInSystemClock",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\ShowTaskViewButton",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\Start_IrisRecommendations",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\Start_Layout",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\Start_TrackDocs",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\Start_TrackProgs",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\TaskbarAl",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\TaskbarBadges",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\TaskbarDeveloperSettings\\TaskbarEndTask",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\TaskbarFlashing",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\TaskbarGlomLevel",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\TaskbarSd",
                "Software\\Microsoft\\Windows\\CurrentVersion\\SearchSettings\\IsDynamicSearchBoxEnabled",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Search\\BingSearchEnabled",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Search\\SearchboxTaskbarMode",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Start\\ShowRecentList",
                "Software\\Microsoft\\Windows\\CurrentVersion\\StorageSense\\Parameters\\StoragePolicy\\01",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize\\AppsUseLightTheme",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize\\EnableTransparency",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize\\SystemUsesLightTheme",
                "[DiagTrack]",
                "[MapsBroker]",
                "[WSearch]",
                "{animations}",
                "{hibernation}",
                "{menuDelay}",
                "{pointer}",
                "{snap}",
                "{stickyKeys}",
                "{windowContents}",
            ],
            Catalog.Settings.Where(s => s.IsKept).Select(s => s.Parameter is { } p ? "{" + JsonNamingPolicy.CamelCase.ConvertName(p.ToString()) + "}" : s.Service is { } service ? "[" + service + "]" : (s.Scope == SettingScope.Pc ? "PC " : "") + s.Key + "\\" + s.Value).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Not_set_shows_the_default_and_says_that_nothing_is_stored()
    {
        SettingState state = SettingsCheck.Of(Get("taskbar-alignment"), _windows);
        Assert.Equal(("Centre (not set)", "Centre", true), (state.Now, state.DefaultText, state.CanChange));
        Assert.Equal(["Left"], state.Offered.Select(c => c.Name));
        _windows.Values["taskbar-alignment"] = new StoredValue(StoredKind.Number, 0);
        Assert.Equal("Left", SettingsCheck.Of(Get("taskbar-alignment"), _windows).Now);
    }

    [Fact]
    public void An_unknown_value_is_called_unknown_and_left_alone()
    {
        _windows.Values["taskbar-alignment"] = new StoredValue(StoredKind.Number, 7);
        _windows.Values["taskbar-labels"] = new StoredValue(StoredKind.Other);
        _windows.Unreadable.Add("taskbar-search");
        SettingState[] states = [.. new[] { "taskbar-alignment", "taskbar-labels", "taskbar-search" }.Select(id => SettingsCheck.Of(Get(id), _windows))];
        Assert.All(states, s => Assert.True(s is { CanChange: false, Current: null } && !s.Offered.Any()));
        Assert.Equal(["Unknown value 7", "Unknown value", "Could not be read"], states.Select(s => s.Now));
        ProposedPlan plan = Plan(("taskbar-alignment", 0), ("taskbar-labels", 1), ("taskbar-search", 0));
        Assert.Empty(plan.Plan.Steps);
        Assert.Equal(3, plan.LeftOut.Count);
    }

    [Theory]
    [InlineData("taskbar-labels", "NoTaskGrouping", 1, true)]
    [InlineData("taskbar-labels", "NoTaskGrouping", 0, false)]
    [InlineData("privacy-online-speech", "AllowInputPersonalization", 0, true)]
    [InlineData("privacy-online-speech", "AllowInputPersonalization", 1, false)]
    [InlineData("privacy-online-speech", "Privacy/AllowInputPersonalization", 0, true)]
    [InlineData("taskbar-search", "Search/ConfigureSearchOnTaskbarMode", 0, true)]
    [InlineData("taskbar-search", "SearchOnTaskbarMode", 2, true)]
    public void A_policy_that_decides_takes_the_choice_away_and_one_that_does_not_leaves_it(string id, string policy, int data, bool managed)
    {
        _windows.Values[id] = new StoredValue(StoredKind.Number, 1);
        _windows.PolicyValues[policy] = [StoredValue.NotSet, new StoredValue(StoredKind.Number, data)];
        SettingState state = SettingsCheck.Of(Get(id), _windows);
        Assert.Equal(managed, state.Reason == SettingsCheck.Managed);
        Assert.Equal(managed, state.Now == "Set by a policy");
        Assert.Equal(managed, !state.CanChange);
    }

    [Fact]
    public void A_policy_that_cannot_be_read_counts_as_unknown()
    {
        _windows.UnreadablePolicies = true;
        Assert.False(SettingsCheck.Of(Get("taskbar-alignment"), _windows).CanChange);
    }

    [Fact]
    public void An_older_windows_is_left_alone()
    {
        _windows.Build = 22621;
        SettingState labels = SettingsCheck.Of(Get("taskbar-labels"), _windows);
        Assert.Contains("version 23H2", labels.Reason);
        Assert.True(SettingsCheck.Of(Get("taskbar-search"), _windows).CanChange);
        _windows.Build = 19045;
        Assert.Contains("Windows 11 or later", SettingsCheck.Of(Get("taskbar-alignment"), _windows).Reason);
        Assert.True(SettingsCheck.Of(Get("explorer-extensions"), _windows).CanChange);
    }

    [Fact]
    public void Times_are_shown_and_a_missing_one_is_not_never()
    {
        _windows.Power = new PowerTimes(600, null, 0, 5400, HasBattery: true, IsManaged: false);
        SettingState state = SettingsCheck.Of(Get("power-screen"), _windows);
        Assert.Equal(("10 minutes plugged in, not known on battery", "Never plugged in, 90 minutes on battery", false), (state.Now, state.DefaultText, state.CanChange));
        _windows.Power = new PowerTimes(3600, null, 45, null, HasBattery: false, IsManaged: true);
        state = SettingsCheck.Of(Get("power-sleep"), _windows);
        Assert.Equal(("1 hour", "45 seconds", SettingsCheck.Managed), (state.Now, state.DefaultText, state.Reason));
    }

    [Fact]
    public void Turning_online_speech_on_is_left_to_windows_and_turning_it_off_is_not()
    {
        Assert.Empty(SettingsCheck.Of(Get("privacy-online-speech"), _windows).Offered);
        Assert.Contains("agreeing", Assert.Single(Plan(("privacy-online-speech", 1)).LeftOut).Reason);
        _windows.Values["privacy-online-speech"] = new StoredValue(StoredKind.Number, 1);
        Assert.Equal(["Off"], SettingsCheck.Of(Get("privacy-online-speech"), _windows).Offered.Select(c => c.Name));
    }

    [Fact]
    public void The_review_shows_the_change_and_leaves_out_what_is_already_so()
    {
        ProposedPlan proposed = Plan(("taskbar-alignment", 0), ("taskbar-task-view", 1), ("privacy-recent-items", 0));
        Assert.Equal([("Task view button", "It is already set to that.")], proposed.LeftOut);
        ActionPlan plan = proposed.Plan;
        Assert.Equal([("Centre (not set)", "Left"), ("Shown (not set)", "Not shown")], plan.Steps.Select(s => (s.Before.Description, s.ProposedState)));
        Assert.True(plan is { RequiresAdmin: false, UsesInternet: false, Reversibility: Reversibility.Conditional });
        Assert.Contains("does not bring old entries back", plan.HowToReverse);
        Assert.Contains("looks at the setting: Recently opened files. If", plan.SideEffects[0]);
        Assert.Equal(plan.Steps[0], JsonSerializer.Deserialize<PlanStep>(JsonSerializer.Serialize(plan.Steps[0])));

        plan = Plan(("taskbar-alignment", 0)).Plan;
        Assert.Equal((Reversibility.Full, "You see the change straight away."), (plan.Reversibility, plan.SideEffects[0]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_change_is_checked_recorded_and_undone_to_exactly_what_was_stored(int? before)
    {
        StoredValue stored = before is { } number ? new StoredValue(StoredKind.Number, number) : StoredValue.NotSet;
        _windows.Values["taskbar-labels"] = stored;
        _windows.MakesKeys = before is null ? ["Software\\Microsoft"] : [];
        ActionRun run = await Run(Plan(("taskbar-labels", 2)).Plan);
        Assert.Equal((RunStatus.Completed, "Never combine"), (run.Status, run.Steps[0].Result.After!.Description));

        ActionRun recorded = Assert.Single(_store.Recent(5));
        Assert.True(recorded.CanRestore);
        ActionRun back = await _executor.RestoreAsync(recorded, null, default);
        Assert.Equal(StepStatus.Restored, back.Steps[0].Result.Status);
        Assert.Equal(stored, _windows.Values["taskbar-labels"]);
        Assert.Equal(before is null ? ["Software\\Microsoft"] : [], _windows.RemovedKeys);
        Assert.False(_store.Recent(5)[0].CanRestore);
    }

    /// <summary>A policy, text, a service and a parameter go the same way as an ordinary number.</summary>
    [Theory]
    [InlineData("tweak-diagnostics", null, 1)]
    [InlineData("tweak-diagnostics", 1, -1)]
    [InlineData("explorer-full-menu", null, 1)]
    [InlineData("explorer-full-menu", 1, -1)]
    [InlineData("input-num-lock", -2, 2)]
    [InlineData("tweak-service-search", 12, 4)]
    [InlineData("tweak-hibernation", 1, 0)]
    public async Task Every_kind_of_setting_is_changed_and_undone_exactly(string id, int? before, int wanted)
    {
        StoredValue stored = before is { } number ? new StoredValue(StoredKind.Number, number) : StoredValue.NotSet;
        _windows.Values[id] = stored;
        ActionPlan plan = Plan((id, wanted)).Plan;
        Assert.Equal(Get(id).Scope == SettingScope.Pc, plan.RequiresAdmin);
        ActionRun run = await Run(plan);
        Assert.Equal((RunStatus.Completed, Get(id).Choice(wanted)!.IsUnset ? StoredKind.NotSet : StoredKind.Number), (run.Status, _windows.Values[id].Kind));
        Assert.Equal(StepStatus.Restored, (await _executor.RestoreAsync(_store.Recent(1)[0], null, default)).Steps[0].Result.Status);
        Assert.Equal(stored, _windows.Values[id]);
    }

    [Fact]
    public async Task A_setting_of_the_whole_pc_needs_the_rights_when_reviewed_when_run_and_when_undone()
    {
        ActionPlan plan = Plan(("tweak-location", 1)).Plan;
        _windows.HasAdminRights = false;
        SettingState state = SettingsCheck.Of(Get("tweak-location"), _windows);
        Assert.True(state is { LacksRights: true, CanChange: false, Current.IsUnset: true } && !state.Offered.Any());
        Assert.Equal(SettingsCheck.NeedsRights, Assert.Single(Plan(("tweak-location", 1)).LeftOut).Reason);
        Assert.Equal(StepStatus.SkippedChanged, (await Run(plan)).Steps[0].Result.Status);
        Assert.Equal(0, _windows.Writes);

        _windows.HasAdminRights = true;
        ActionRun run = await Run(plan with { Id = Guid.NewGuid() });
        _windows.HasAdminRights = false;
        ActionRun tried = await _executor.RestoreAsync(run, null, default);
        Assert.EndsWith(SettingsCheck.NeedsRights, tried.Steps[0].Result.Message);
        Assert.True(tried.CanRestore);
    }

    [Fact]
    public void What_a_pc_lacks_and_a_number_that_only_stands_for_nothing_are_not_offered()
    {
        _windows.Values["tweak-hibernation"] = new StoredValue(StoredKind.NotHere);
        _windows.Values["tweak-location"] = new StoredValue(StoredKind.Number, -1);
        SettingState missing = SettingsCheck.Of(Get("tweak-hibernation"), _windows), odd = SettingsCheck.Of(Get("tweak-location"), _windows);
        Assert.Equal(("Not on this PC", SettingsCheck.NotOnThisPc), (missing.Now, missing.Reason));
        Assert.Equal(("Unknown value -1", false), (odd.Now, odd.CanChange));
    }

    [Fact]
    public void The_review_of_a_tweak_says_what_it_costs_and_who_it_affects()
    {
        ActionPlan plan = Plan(("tweak-animations", 0), ("tweak-location", 1), ("explorer-gallery", 0), ("tweak-overlays", 5)).Plan;
        string effects = string.Join("\n", plan.SideEffects);
        Assert.True(plan is { RequiresAdmin: true, RequiresRestart: true });
        Assert.Contains("Location: Find my device", effects);
        Assert.Contains("after the next restart: Multiplane overlay.", effects);
        Assert.Contains("restart Windows Explorer on the page Activity: Gallery in File Explorer.", effects);
        Assert.Contains("your organisation manages some settings: Location.", effects);
        Assert.Contains("change or ignore it: Gallery in File Explorer, Multiplane overlay.", effects);
        Assert.Contains("everyone who uses this PC: Location, Multiplane overlay.", effects);
        _windows.Values["tweak-animations"] = new StoredValue(StoredKind.Number, 0);
        Assert.DoesNotContain("abruptly", string.Join("\n", Plan(("tweak-animations", 1)).Plan.SideEffects)); // Going back to normal costs nothing.
    }

    [Fact]
    public async Task A_change_that_windows_ignores_is_not_a_success()
    {
        ActionPlan plan = Plan(("taskbar-alignment", 0)).Plan;
        _windows.IgnoresWrites = true;
        Assert.Equal(StepStatus.Unverified, (await Run(plan)).Steps[0].Result.Status);
    }

    [Fact]
    public async Task Nothing_is_written_when_the_setting_changed_or_became_managed_since_the_review()
    {
        ActionPlan plan = Plan(("taskbar-alignment", 0), ("taskbar-labels", 1)).Plan;
        _windows.Values["taskbar-alignment"] = new StoredValue(StoredKind.Number, 1);
        _windows.PolicyValues["NoTaskGrouping"] = [new StoredValue(StoredKind.Number, 1)];
        ActionRun run = await Run(plan);
        Assert.All(run.Steps, s => Assert.Equal(StepStatus.SkippedChanged, s.Result.Status));
        Assert.Equal(0, _windows.Writes);
    }

    [Theory]
    [InlineData("taskbar-auto-hide", 0, "Off")]
    [InlineData("something-else", 0, "Off")]
    [InlineData("taskbar-alignment", 5, "Left")]
    [InlineData("taskbar-alignment", 0, "Centre")]
    [InlineData("privacy-online-speech", 1, "On")]
    public async Task A_plan_that_names_anything_else_is_refused_when_it_runs(string id, int data, string choice)
    {
        var step = new SettingStep(id, "x", data, choice, "x") { Before = new StepState("", "") };
        step = step with { Before = _handler.Observe(step) };
        ActionRun run = await Run(Plan().Plan with { Steps = [step] });
        Assert.Equal(StepStatus.SkippedChanged, run.Steps[0].Result.Status);
        Assert.Equal(0, _windows.Writes);
    }

    [Fact]
    public async Task Undo_does_not_overwrite_a_later_change_or_a_policy()
    {
        ActionRun run = await Run(Plan(("taskbar-labels", 1)).Plan);
        _windows.Values["taskbar-labels"] = new StoredValue(StoredKind.Number, 2);
        ActionRun tried = await _executor.RestoreAsync(run, null, default);
        Assert.Contains("It is now: Never combine", tried.Steps[0].Result.Message);

        _windows.Values["taskbar-labels"] = new StoredValue(StoredKind.Number, 1);
        _windows.PolicyValues["NoTaskGrouping"] = [new StoredValue(StoredKind.Number, 1)];
        tried = await _executor.RestoreAsync(tried, null, default);
        Assert.Contains("policy", tried.Steps[0].Result.Message);
        Assert.True(tried.CanRestore);

        // The user puts it back by hand. That settles the record without another write.
        _windows.PolicyValues.Clear();
        _windows.Values.Remove("taskbar-labels");
        int writes = _windows.Writes;
        Assert.Equal(StepStatus.Restored, (await _executor.RestoreAsync(tried, null, default)).Steps[0].Result.Status);
        Assert.Equal(writes, _windows.Writes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("9")]
    [InlineData("-1")]
    [InlineData("other")]
    [InlineData("none|Software\\Somewhere")]
    [InlineData("none|Soft")]
    [InlineData("none|")]
    [InlineData("0|Software")]
    public async Task A_damaged_record_is_never_used(string restoreData)
    {
        ActionRun run = await Run(Plan(("taskbar-labels", 1)).Plan);
        int writes = _windows.Writes;
        Assert.Throws<InvalidOperationException>(() => _handler.Restore(run.Steps[0].Step, restoreData, new Progress<string>(), default));
        Assert.Equal(writes, _windows.Writes);
    }

    internal sealed class FakeSettings : IWindowsSettings
    {
        public int Build { get; set; } = 26200;
        public bool HasAdminRights { get; set; } = true;
        public Dictionary<string, StoredValue> Values { get; } = [];
        public Dictionary<string, StoredValue[]> PolicyValues { get; } = [];
        public HashSet<string> Unreadable { get; } = [];
        public bool UnreadablePolicies { get; set; }
        public bool IgnoresWrites { get; set; }
        public IReadOnlyList<string> MakesKeys { get; set; } = [];
        public List<string> RemovedKeys { get; } = [];
        public int Writes { get; private set; }
        public PowerTimes Power { get; set; } = new(null, null, null, null, false, false);

        public StoredValue Read(WindowsSetting setting) =>
            Unreadable.Contains(setting.Id) ? throw new UnauthorizedAccessException("No access.") : Values.GetValueOrDefault(setting.Id);

        public IReadOnlyList<StoredValue> ReadPolicy(SettingPolicy policy) =>
            UnreadablePolicies ? throw new System.Security.SecurityException("No access.") : PolicyValues.GetValueOrDefault(policy.Mdm ?? policy.Value!, []);

        public PowerTimes ReadPower(PowerReading reading) => Power;

        public IReadOnlyList<string> MissingKeys(WindowsSetting setting) => MakesKeys;

        public IReadOnlyList<string> Write(WindowsSetting setting, int number)
        {
            Writes++;
            if (!IgnoresWrites)
            {
                Values[setting.Id] = new StoredValue(StoredKind.Number, number);
            }

            return MakesKeys;
        }

        public void Clear(WindowsSetting setting, IReadOnlyList<string> madeKeys)
        {
            Writes++;
            Values[setting.Id] = StoredValue.NotSet;
            RemovedKeys.AddRange(madeKeys);
        }
    }
}
