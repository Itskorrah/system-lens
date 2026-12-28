using Microsoft.Win32;
using SystemLens.Core.Actions;
using SystemLens.Core.History;
using SystemLens.Core.Profiles;
using SystemLens.Core.Settings;
using SystemLens.Windows.Settings;

namespace SystemLens.Windows.Tests;

/// <summary>Tests that change the settings of the account take turns, or one would see what another just wrote.</summary>
public static class AccountSettings
{
    public const string Name = "Settings of this account";
}

[Collection(AccountSettings.Name)]
public class ProfileTests
{
    private static readonly SettingsCatalog Catalog = SettingsCatalog.Load();
    private static readonly ProfileCatalog Profiles = ProfileCatalog.Load();
    private static readonly WindowsSetting[] Used = [.. Profiles.Profiles.SelectMany(p => p.Items).Select(i => Catalog.Find(i.Setting)!).Distinct()];

    /// <summary>Also runs on real PCs, so it only reads and names nothing but the setting.</summary>
    [Fact]
    public void Every_part_of_a_profile_is_read_or_has_a_reason()
    {
        var windows = new WindowsSettings();
        foreach (ProfileItemState item in Profiles.Profiles.SelectMany(p => ProfileItemState.Of(p, Catalog, windows)))
        {
            Assert.True(item.State.Now.Length > 0, item.Item.Setting);
            Assert.True(item.Status != ProfileItemStatus.LeftAlone || item.State.Reason is not null, item.Item.Setting);
        }
    }

    /// <summary>From nothing stored, and from everything stored the other way round.</summary>
    [DisposableMachineFact]
    public async Task Every_profile_goes_on_and_off_and_leaves_exactly_what_was_there()
    {
        using var pc = new Account();
        foreach (bool stored in new[] { false, true })
        {
            foreach (Profile profile in Profiles.Profiles)
            {
                pc.Reset(stored ? profile : null);
                string before = pc.Everything();
                ActionRun on = await pc.SwitchOn(profile);
                Assert.True(on.Status == RunStatus.Completed, profile.Id + ": " + string.Join(" ", on.Steps.Select(s => s.Result.Message)));
                Assert.True(!stored || on.Steps.Count == profile.Items.Count, profile.Id);
                foreach (ProfileItem item in profile.Items)
                {
                    Assert.Equal(item.Value, SettingsCheck.Of(Catalog.Find(item.Setting)!, pc.Windows).Current?.Data);
                }

                pc.Restart();
                ActiveProfile active = pc.Switch.Read()!;
                Assert.Equal(profile.Id, active.Id);
                Assert.All(active.Items, i => Assert.Equal(ActiveItemStatus.On, i.Status));
                ActionRun off = await pc.Switch.EndAsync(active.Run, null, default);
                Assert.All(off.Steps, s => Assert.Equal(StepStatus.Restored, s.Result.Status));
                Assert.Equal(before, pc.Everything());
                Assert.Null(pc.Switch.Read());
            }
        }
    }

    [DisposableMachineFact]
    public async Task Through_all_profiles_in_a_row_the_first_state_comes_back()
    {
        using var pc = new Account();
        pc.Reset(null);
        string before = pc.Everything();
        foreach (Profile profile in Profiles.Profiles.Concat(Profiles.Profiles.Reverse().Skip(1)))
        {
            if (ProfileItemState.Of(profile, Catalog, pc.Windows, pc.Switch.Read()).Any(i => i.Status == ProfileItemStatus.Offered))
            {
                Assert.Equal(RunStatus.Completed, (await pc.SwitchOn(profile)).Status);
                Assert.Equal(profile.Id, pc.Switch.Read()!.Id);
            }
        }

        await pc.Switch.EndAsync(pc.Switch.Read()!.Run, null, default);
        Assert.Equal(before, pc.Everything());
    }

    [DisposableMachineFact]
    public async Task A_newer_choice_and_a_new_policy_are_respected()
    {
        using var pc = new Account();
        pc.Reset(null);
        WindowsSetting labels = Catalog.Find("taskbar-labels")!;
        WindowsSetting extensions = Catalog.Find("explorer-extensions")!;
        StoredValue shown = pc.Windows.Read(extensions);
        await pc.SwitchOn(Profiles.Find("work")!);
        pc.Windows.Write(labels, 2);
        SettingPolicy policy = extensions.Policies[0];
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(policy.Key!, writable: true))
        {
            key.SetValue(policy.Value!, 1, RegistryValueKind.DWord);
            try
            {
                Assert.Equal([ActiveItemStatus.Changed, ActiveItemStatus.Blocked], pc.Switch.Read()!.Items.Take(2).Select(i => i.Status));
                ActionRun partly = await pc.Switch.EndAsync(pc.Switch.Read()!.Run, null, default);
                Assert.StartsWith(ActionExecutor.LeftAlone, partly.Steps[0].Result.Message, StringComparison.Ordinal);
                Assert.Equal(new StoredValue(StoredKind.Number, 2), pc.Windows.Read(labels));
                Assert.Equal(new StoredValue(StoredKind.Number, 0), pc.Windows.Read(extensions));
            }
            finally
            {
                key.DeleteValue(policy.Value!);
            }
        }

        await pc.Switch.EndAsync(pc.Switch.Read()!.Run, null, default);
        Assert.Equal(shown, pc.Windows.Read(extensions));
        Assert.Null(pc.Switch.Read());
    }

    /// <summary>What is written down before a change must be what the change itself reports, or a crash would lose something.</summary>
    [DisposableMachineFact]
    public void What_is_noted_before_a_change_is_enough_to_undo_it()
    {
        using var pc = new Account();
        foreach (WindowsSetting setting in Used)
        {
            pc.Windows.Clear(setting, []);
            string before = pc.Everything();
            var handler = new SettingStepHandler(pc.Windows, Catalog);
            SettingChoice other = setting.Choices.First(c => c.Data != setting.Default);
            var step = (SettingStep)new PlanFactory([handler]).ChangeSettings([new SettingRequest(setting, other)]).Plan.Steps[0];
            string prepared = handler.Prepare(step)!;
            Assert.Equal(prepared, handler.Execute(step, new Progress<string>(), default).RestoreData);
            handler.Restore(step, prepared, new Progress<string>(), default);
            Assert.Equal(before, pc.Everything());
        }
    }

    /// <summary>The settings of the account that the test runs as, and a history file of its own. Everything is as before afterwards.</summary>
    private sealed class Account : IDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        private readonly (WindowsSetting Setting, StoredValue Value)[] _original;
        private HistoryStore _history;
        private ActionExecutor _executor;

        public Account()
        {
            _original = [.. Used.Select(s => (s, Windows.Read(s)))];
            (_history, _executor, Switch) = Open();
        }

        public WindowsSettings Windows { get; } = new();
        public ProfileSwitch Switch { get; private set; }

        /// <summary>Nothing stored, or each setting of a profile stored as something else than it wants.</summary>
        public void Reset(Profile? opposite)
        {
            foreach (WindowsSetting setting in Used)
            {
                Windows.Clear(setting, []);
            }

            foreach (ProfileItem item in opposite?.Items ?? [])
            {
                WindowsSetting setting = Catalog.Find(item.Setting)!;
                Windows.Write(setting, setting.Choices.First(c => c.Data != item.Value).Data);
            }
        }

        public async Task<ActionRun> SwitchOn(Profile profile)
        {
            ActiveProfile? ending = Switch.Read();
            ProfileItemState[] chosen = [.. ProfileItemState.Of(profile, Catalog, Windows, ending).Where(i => i.Status == ProfileItemStatus.Offered)];
            Assert.True(chosen.Length > 0, profile.Id + " has nothing to change.");
            ActionPlan plan = new PlanFactory([new SettingStepHandler(Windows, Catalog)]).SwitchOn(profile, chosen, ending).Plan;
            return (await Switch.SwitchOnAsync(profile, plan.Approve(plan.Fingerprint), null, default)).Started;
        }

        public void Restart()
        {
            _executor.Dispose();
            _history.Dispose();
            (_history, _executor, Switch) = Open();
            _history.MarkInterruptedRuns();
        }

        /// <summary>Every value of every key involved, and which of the keys exist.</summary>
        public string Everything() => string.Join('\n', Used.Select(s => s.Key!).Distinct().Order(StringComparer.Ordinal).Select(path =>
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(path);
            return path + (key is null ? " missing" : ": " + string.Join('|', key.GetValueNames().Order(StringComparer.Ordinal).Where(n => Used.Any(s => s.Key == path && s.Value == n)).Select(n => $"{n}={key.GetValue(n)} {key.GetValueKind(n)}")));
        }));

        public void Dispose()
        {
            _executor.Dispose();
            _history.Dispose();
            foreach ((WindowsSetting setting, StoredValue value) in _original)
            {
                if (value.Kind == StoredKind.Number)
                {
                    Windows.Write(setting, value.Number);
                }
                else
                {
                    Windows.Clear(setting, []);
                }
            }

            Directory.Delete(_folder, recursive: true);
        }

        private (HistoryStore, ActionExecutor, ProfileSwitch) Open()
        {
            var history = new HistoryStore(Path.Combine(_folder, "h.db"));
            var executor = new ActionExecutor([new SettingStepHandler(Windows, Catalog)], history);
            return (history, executor, new ProfileSwitch(history, executor, Catalog, Windows));
        }
    }
}
