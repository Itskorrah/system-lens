using System.ComponentModel;
using System.Runtime.InteropServices;
using SystemLens.Core.Settings;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Settings;

/// <summary>Settings that Windows changes through functions of its own. Each is read as one number, and anything else is reported as unknown.</summary>
internal static class SystemParameters
{
    private const uint HotkeyActive = 4; // SKF_HOTKEYACTIVE
    private static readonly int[] Steady = [0, 0, 0];
    private static readonly int[] Quickening = [6, 10, 1]; // Two thresholds and the switch, as Windows Settings writes them.

    public static unsafe StoredValue Read(SystemParameter parameter)
    {
        switch (parameter)
        {
            case SystemParameter.Pointer:
                int[] mouse = Mouse();
                return mouse.SequenceEqual(Quickening) ? Number(1) : mouse.SequenceEqual(Steady) ? Number(0) : new StoredValue(StoredKind.Other);
            case SystemParameter.StickyKeys:
                return Number((Keys().Flags & HotkeyActive) != 0 ? 1 : 0);
            case SystemParameter.Hibernation:
                SettingsNative.PowerCapabilities able = Power();
                return able.HasHibernation == 0 ? new StoredValue(StoredKind.NotHere) : Number(able.HasHibernationFile != 0 ? 1 : 0);
            default:
                (uint get, _, bool isSwitch) = Actions(parameter);
                int value = 0;
                Check(SettingsNative.SystemParametersInfo(get, 0, (nint)(&value), 0));
                return Number(isSwitch ? (value != 0 ? 1 : 0) : value);
        }
    }

    public static unsafe void Write(SystemParameter parameter, int number)
    {
        const uint KeepAndTell = 3; // SPIF_UPDATEINIFILE and SPIF_SENDCHANGE
        switch (parameter)
        {
            case SystemParameter.Pointer:
                fixed (int* values = number == 1 ? Quickening : Steady)
                {
                    Check(SettingsNative.SystemParametersInfo(SettingsNative.SetMouse, 0, (nint)values, KeepAndTell));
                }

                break;
            case SystemParameter.StickyKeys:
                SettingsNative.StickyKeys keys = Keys(); // Everything else that is stored there stays.
                keys.Flags = number == 1 ? keys.Flags | HotkeyActive : keys.Flags & ~HotkeyActive;
                Check(SettingsNative.SystemParametersInfo(SettingsNative.SetStickyKeys, keys.Size, (nint)(&keys), KeepAndTell));
                break;
            case SystemParameter.Hibernation:
                Privilege.Enable("SeCreatePagefilePrivilege");
                byte isOn = (byte)number;
                if (SettingsNative.CallNtPowerInformation(SettingsNative.ReserveHibernationFile, &isOn, 1, null, 0) is var status and not 0)
                {
                    throw new Win32Exception(SettingsNative.ErrorOf(status));
                }

                break;
            default:
                // Newer ones take the number in the third place, and Windows refuses anything but zero in the second.
                // Microsoft's page says the third for snapping (0x0083) as well, but Windows 11 and Windows Server follow the second. A test on both checks it.
                uint set = Actions(parameter).Set;
                Check(set >= 0x1000 ? SettingsNative.SystemParametersInfo(set, 0, number, KeepAndTell) : SettingsNative.SystemParametersInfo(set, (uint)number, 0, KeepAndTell));
                break;
        }
    }

    private static (uint Get, uint Set, bool IsSwitch) Actions(SystemParameter parameter) => parameter switch
    {
        SystemParameter.Snap => (0x0082, 0x0083, true),
        SystemParameter.Animations => (0x1042, 0x1043, true),
        SystemParameter.WindowContents => (0x0026, 0x0025, true),
        SystemParameter.MenuDelay => (0x006A, 0x006B, false),
        _ => throw new ArgumentOutOfRangeException(nameof(parameter)),
    };

    private static unsafe int[] Mouse()
    {
        int[] mouse = new int[3];
        fixed (int* values = mouse)
        {
            Check(SettingsNative.SystemParametersInfo(SettingsNative.GetMouse, 0, (nint)values, 0));
        }

        return mouse;
    }

    private static unsafe SettingsNative.StickyKeys Keys()
    {
        var keys = new SettingsNative.StickyKeys { Size = (uint)sizeof(SettingsNative.StickyKeys) };
        Check(SettingsNative.SystemParametersInfo(SettingsNative.GetStickyKeys, keys.Size, (nint)(&keys), 0));
        return keys;
    }

    private static unsafe SettingsNative.PowerCapabilities Power()
    {
        SettingsNative.PowerCapabilities able;
        return SettingsNative.GetPwrCapabilities(&able) != 0 ? able : throw new IOException("Windows did not say whether this PC can hibernate.");
    }

    private static StoredValue Number(int number) => new(StoredKind.Number, number);

    private static void Check(bool worked)
    {
        if (!worked)
        {
            throw new IOException(new Win32Exception(Marshal.GetLastPInvokeError()).Message);
        }
    }
}
