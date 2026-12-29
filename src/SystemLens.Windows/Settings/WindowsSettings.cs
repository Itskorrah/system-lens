using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using SystemLens.Core.Settings;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Settings;

/// <summary>Reads settings and policies, and writes single numbers for the current user. What may be written is decided in Core.</summary>
public sealed class WindowsSettings : IWindowsSettings
{
    private const string DeviceManagement = @"SOFTWARE\Microsoft\PolicyManager\current\";
    private static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid PowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    private static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly (Guid Group, Guid Setting) Screen = (new("7516b95f-f776-4464-8c53-06167f40cc99"), new("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e"));
    private static readonly (Guid Group, Guid Setting) Sleep = (new("238c9fa8-0aad-41ed-83f4-97be242c8f20"), new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da"));

    public int Build => Environment.OSVersion.Version.Build;

    public bool HasAdminRights { get; } = Environment.IsPrivilegedProcess;

    public StoredValue Read(WindowsSetting setting)
    {
        if (setting.Parameter is { } parameter)
        {
            return SystemParameters.Read(parameter);
        }

        if (setting.Service is { } service)
        {
            return ServiceStarts.Read(service);
        }

        if (!setting.IsText)
        {
            return Read(Hive(setting), setting.Key!, setting.Value!);
        }

        using RegistryKey? key = Hive(setting).OpenSubKey(setting.Key!);
        return key?.GetValue(setting.Value) switch
        {
            null => key is null || !setting.KeyCounts ? StoredValue.NotSet : new StoredValue(StoredKind.Other),
            string text when key.GetValueKind(setting.Value) == RegistryValueKind.String && setting.Choices.FirstOrDefault(c => !c.IsUnset && setting.TextOf(c.Data) == text) is { } choice => new StoredValue(StoredKind.Number, choice.Data),
            _ => new StoredValue(StoredKind.Other),
        };
    }

    private static RegistryKey Hive(WindowsSetting setting) => setting.Scope == SettingScope.Pc ? Registry.LocalMachine : Registry.CurrentUser;

    public IReadOnlyList<StoredValue> ReadPolicy(SettingPolicy policy)
    {
        if (policy.Mdm is null)
        {
            return [Read(Registry.LocalMachine, policy.Key!, policy.Value!), Read(Registry.CurrentUser, policy.Key!, policy.Value!)];
        }

        string[] parts = policy.Mdm.Split('/');
        using var user = WindowsIdentity.GetCurrent();
        return
        [
            Read(Registry.LocalMachine, DeviceManagement + @"device\" + parts[0], parts[1]),
            Read(Registry.LocalMachine, DeviceManagement + user.User!.Value + @"\" + parts[0], parts[1]),
        ];
    }

    public IReadOnlyList<string> MissingKeys(WindowsSetting setting) => setting.Key is null ? [] : [.. Ancestors(setting.Key).Where(k => !Exists(Hive(setting), k))];

    public IReadOnlyList<string> Write(WindowsSetting setting, int number)
    {
        if (setting.Parameter is { } parameter)
        {
            SystemParameters.Write(parameter, number);
            return [];
        }

        if (setting.Service is { } service)
        {
            ServiceStarts.Write(service, number);
            return [];
        }

        IReadOnlyList<string> made = MissingKeys(setting);
        using (RegistryKey key = Hive(setting).CreateSubKey(setting.Key!, writable: true))
        {
            if (setting.IsText)
            {
                key.SetValue(setting.Value, setting.TextOf(number), RegistryValueKind.String);
            }
            else
            {
                key.SetValue(setting.Value, number, RegistryValueKind.DWord);
            }
        }

        Tell(setting.Tells);
        return made;
    }

    public void Clear(WindowsSetting setting, IReadOnlyList<string> madeKeys)
    {
        if (setting.Key is null)
        {
            throw new InvalidOperationException("This setting always has a value.");
        }

        RegistryKey hive = Hive(setting);
        using (RegistryKey? key = hive.OpenSubKey(setting.Key, writable: true))
        {
            key?.DeleteValue(setting.Value!, throwOnMissingValue: false);
        }

        // A key that counts by itself would keep its effect, so it goes with the value. It holds nothing else then.
        string[] own = setting.KeyCounts ? [setting.Key, Path.GetDirectoryName(setting.Key)!] : [];
        foreach (string made in madeKeys.Union(own).OrderByDescending(k => k.Length))
        {
            using (RegistryKey? key = hive.OpenSubKey(made))
            {
                if (key is null || key.ValueCount > 0 || key.SubKeyCount > 0)
                {
                    break; // Something else uses it by now.
                }
            }

            hive.DeleteSubKey(made, throwOnMissingSubKey: false);
        }

        Tell(setting.Tells);
    }

    public PowerTimes ReadPower(PowerReading reading)
    {
        (Guid group, Guid setting) = reading == PowerReading.Screen ? Screen : Sleep;
        Guid? scheme = ActiveScheme();
        Guid? standard = scheme == Balanced || scheme == PowerSaver || scheme == HighPerformance ? scheme : null; // Only these have defaults.
        bool hasBattery = SettingsNative.GetSystemPowerStatus(out SettingsNative.PowerStatus power) && power.BatteryFlag != 255 && (power.BatteryFlag & 128) == 0;
        return new PowerTimes(
            scheme is { } a && SettingsNative.PowerReadACValueIndex(0, a, group, setting, out uint value) == 0 ? Seconds(value) : null,
            hasBattery && scheme is { } b && SettingsNative.PowerReadDCValueIndex(0, b, group, setting, out value) == 0 ? Seconds(value) : null,
            standard is { } c && SettingsNative.PowerReadACDefaultIndex(0, c, group, setting, out value) == 0 ? Seconds(value) : null,
            hasBattery && standard is { } d && SettingsNative.PowerReadDCDefaultIndex(0, d, group, setting, out value) == 0 ? Seconds(value) : null,
            hasBattery,
            Enumerable.Range(0, 2).Any(access => SettingsNative.PowerSettingAccessCheck(access, setting) == SettingsNative.DisabledByPolicy));
    }

    private static int? Seconds(uint value) => value <= int.MaxValue ? (int)value : null;

    private static Guid? ActiveScheme()
    {
        if (SettingsNative.PowerGetActiveScheme(0, out nint scheme) != 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStructure<Guid>(scheme);
        }
        finally
        {
            Marshal.FreeHGlobal(scheme);
        }
    }

    private static StoredValue Read(RegistryKey hive, string path, string name)
    {
        using RegistryKey? key = hive.OpenSubKey(path);
        return key?.GetValue(name) switch
        {
            null => StoredValue.NotSet,
            int number when key.GetValueKind(name) == RegistryValueKind.DWord => new StoredValue(StoredKind.Number, number),
            _ => new StoredValue(StoredKind.Other),
        };
    }

    private static bool Exists(RegistryKey hive, string path)
    {
        using RegistryKey? key = hive.OpenSubKey(path);
        return key is not null;
    }

    /// <summary>The key and every key above it, outermost first.</summary>
    private static IEnumerable<string> Ancestors(string path)
    {
        string[] parts = path.Split('\\');
        return Enumerable.Range(1, parts.Length).Select(n => string.Join('\\', parts[..n]));
    }

    private static void Tell(SettingListener listener)
    {
        if (listener != SettingListener.None)
        {
            SettingsNative.TellPrograms(listener switch
            {
                SettingListener.Taskbar => "TraySettings",
                SettingListener.Explorer => "ShellState",
                _ => "ImmersiveColorSet",
            });
        }
    }
}
