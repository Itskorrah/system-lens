using Microsoft.Win32;
using SystemLens.Core.Actions;
using SystemLens.Core.History;
using SystemLens.Core.Settings;
using SystemLens.Windows.Settings;

namespace SystemLens.Windows.Tests;

[Collection(AccountSettings.Name)]
public class SettingsTests
{
    private static readonly SettingsCatalog Catalog = SettingsCatalog.Load();

    /// <summary>Says only which setting is odd, because this also runs on real PCs.</summary>
    [Fact]
    public void Every_setting_of_this_pc_is_read_or_has_a_reason()
    {
        var windows = new WindowsSettings();
        foreach (SettingState state in SettingsCheck.Of(Catalog, windows))
        {
            Assert.True(state.Now.Length > 0 && state.DefaultText.Length > 0, state.Setting.Id);
            Assert.True(state.Reason is null || !state.Offered.Any(), state.Setting.Id);
            Assert.True(state.Now != "Could not be read", state.Setting.Id);
        }

        PowerTimes screen = windows.ReadPower(PowerReading.Screen);
        Assert.True(screen.PluggedIn is >= 0, "Windows did not say when the screen turns off.");
        Assert.True(screen.HasBattery || (screen.OnBattery is null && screen.DefaultOnBattery is null));
    }

    /// <summary>The whole way for every setting and choice, from "not set" and from every other choice.</summary>
    [DisposableMachineFact]
    public async Task Every_choice_is_set_checked_and_undone_to_exactly_what_was_there()
    {
        var windows = new WindowsSettings();
        var handler = new SettingStepHandler(windows, Catalog);
        var factory = new PlanFactory([handler]);
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        int changes = 0;
        var missing = new HashSet<string>(); // A virtual machine cannot hibernate, and Windows Server lacks some services.
        using (var history = new HistoryStore(Path.Combine(folder, "h.db")))
        using (var executor = new ActionExecutor([handler], history))
        {
            foreach (WindowsSetting setting in Catalog.Settings.Where(s => s.IsKept))
            {
                StoredValue original = windows.Read(setting);
                if (original.Kind == StoredKind.NotHere)
                {
                    missing.Add(setting.Id);
                    continue;
                }

                foreach (int? before in setting.Choices.Where(c => !c.IsUnset).Select(c => (int?)c.Data).Concat(setting.Key is null ? [] : new int?[] { null }))
                {
                    if (before is { } number)
                    {
                        windows.Write(setting, number);
                    }
                    else
                    {
                        windows.Clear(setting, []);
                    }

                    StoredValue stored = windows.Read(setting);
                    string keys = Keys(setting);
                    SettingState state = SettingsCheck.Of(setting, windows);
                    Assert.True(state.CanChange, $"{setting.Id} from {before}: {state.Now}, {state.Reason}");
                    foreach (SettingChoice choice in state.Offered)
                    {
                        ActionPlan plan = Assert.Single(new[] { factory.ChangeSettings([new SettingRequest(setting, choice)]) }, p => p.LeftOut.Count == 0).Plan;
                        ActionRun run = await executor.RunAsync(plan.Approve(plan.Fingerprint), null, default);
                        Assert.True(run.Status == RunStatus.Completed, setting.Id + ": " + run.Steps[0].Result.Message);
                        Assert.Equal(choice.IsUnset ? StoredValue.NotSet : new StoredValue(StoredKind.Number, choice.Data), windows.Read(setting));
                        Assert.Equal(choice, SettingsCheck.Of(setting, windows).Current);

                        run = await executor.RestoreAsync(history.Recent(1)[0], null, default);
                        Assert.True(run.Steps[0].Result.Status == StepStatus.Restored, setting.Id + ": " + run.Steps[0].Result.Message);
                        Assert.Equal((stored, keys), (windows.Read(setting), Keys(setting)));
                        changes++;
                    }
                }

                // Several settings decide about others, so each one is put back before the next. The last round left nothing stored.
                if (original.Kind == StoredKind.Number)
                {
                    windows.Write(setting, original.Number);
                }
            }
        }

        Directory.Delete(folder, true);
        Assert.InRange(changes, 200, 500);
        Assert.Subset(new HashSet<string>(["tweak-hibernation", "tweak-service-diagnostics", "tweak-service-maps", "tweak-service-search"]), missing);
    }

    [DisposableMachineFact]
    public void A_key_that_was_made_for_a_setting_goes_again_unless_something_else_uses_it()
    {
        var windows = new WindowsSettings();
        WindowsSetting usb = Catalog.Find("notifications-usb")!;
        var handler = new SettingStepHandler(windows, Catalog);
        Registry.CurrentUser.DeleteSubKeyTree(usb.Key!, throwOnMissingSubKey: false);
        foreach (bool used in new[] { false, true })
        {
            string[] missing = [.. new[] { @"Software\Microsoft\Shell", usb.Key! }.Where(k => !Exists(k))]; // A new profile lacks both.
            SettingStep step = (SettingStep)new PlanFactory([handler]).ChangeSettings([new SettingRequest(usb, usb.Choice(0)!)]).Plan.Steps[0];
            StepOutcome outcome = handler.Execute(step, new Progress<string>(), default);
            Assert.Equal(string.Join('|', missing.Prepend("none")), outcome.RestoreData);
            if (used)
            {
                windows.Write(Catalog.Find("power-weak-charger")!, 0);
            }

            handler.Restore(step, outcome.RestoreData!, new Progress<string>(), default);
            Assert.All(missing, k => Assert.Equal(used, Exists(k)));
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(usb.Key!);
            Assert.Null(key?.GetValue(usb.Value));
        }

        Registry.CurrentUser.DeleteSubKeyTree(usb.Key!, throwOnMissingSubKey: false);
    }

    [DisposableMachineFact]
    public void Another_kind_of_value_and_a_policy_are_noticed()
    {
        var windows = new WindowsSettings();
        WindowsSetting labels = Catalog.Find("taskbar-labels")!;
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(labels.Key!, writable: true))
        {
            foreach ((object value, RegistryValueKind kind) in new (object, RegistryValueKind)[] { ("1", RegistryValueKind.String), (1L, RegistryValueKind.QWord), (9, RegistryValueKind.DWord) })
            {
                key.SetValue(labels.Value!, value, kind);
                Assert.True(SettingsCheck.Of(labels, windows) is { CanChange: false, Current: null }, kind.ToString());
                key.DeleteValue(labels.Value!);
            }
        }

        Assert.True(SettingsCheck.Of(labels, windows).CanChange);
        foreach ((string id, RegistryKey hive) in new[] { ("taskbar-labels", Registry.CurrentUser), ("taskbar-task-view", Registry.LocalMachine), ("privacy-online-speech", Registry.LocalMachine) })
        {
            WindowsSetting setting = Catalog.Find(id)!;
            SettingPolicy policy = setting.Policies[0];
            using RegistryKey key = hive.CreateSubKey(policy.Key!, writable: true);
            try
            {
                key.SetValue(policy.Value!, 1 - policy.Free!.Value, RegistryValueKind.DWord);
                Assert.Equal(SettingsCheck.Managed, SettingsCheck.Of(setting, windows).Reason);
                key.SetValue(policy.Value!, policy.Free!.Value, RegistryValueKind.DWord);
                Assert.True(SettingsCheck.Of(setting, windows).CanChange, id);
            }
            finally
            {
                key.DeleteValue(policy.Value!);
            }
        }
    }

    private static bool Exists(string path)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(path);
        return key is not null;
    }

    private static string Keys(WindowsSetting setting)
    {
        if (setting.Key is null)
        {
            return "";
        }

        using RegistryKey? key = (setting.Scope == SettingScope.Pc ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(setting.Key);
        return key is null ? "no key" : string.Join('|', key.GetValueNames().Order(StringComparer.Ordinal));
    }
}
