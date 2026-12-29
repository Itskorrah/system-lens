using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

internal static partial class SettingsNative
{
    public const uint GetMouse = 0x0003;
    public const uint SetMouse = 0x0004;
    public const uint GetStickyKeys = 0x003A;
    public const uint SetStickyKeys = 0x003B;
    public const int ReserveHibernationFile = 10;

    [LibraryImport("user32", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SystemParametersInfo(uint action, uint number, nint value, uint flags);

    [LibraryImport("powrprof")]
    public static unsafe partial byte GetPwrCapabilities(PowerCapabilities* able);

    [LibraryImport("powrprof")]
    public static unsafe partial int CallNtPowerInformation(int level, void* into, uint size, void* from, uint fromSize);

    /// <summary>The usual error number for a status of the kernel.</summary>
    [LibraryImport("ntdll", EntryPoint = "RtlNtStatusToDosError")]
    public static partial int ErrorOf(int status);

    [StructLayout(LayoutKind.Sequential)]
    public struct StickyKeys
    {
        public uint Size;
        public uint Flags;
    }

    /// <summary>SYSTEM_POWER_CAPABILITIES, of which only two parts are used.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 128)]
    public struct PowerCapabilities
    {
        [FieldOffset(6)]
        public byte HasHibernation;
        [FieldOffset(8)]
        public byte HasHibernationFile;
    }

    public const int DisabledByPolicy = 1260;
    private const uint SettingChange = 0x001A;
    private const uint AbortIfHung = 0x0002;
    private const nint Broadcast = 0xFFFF;

    /// <summary>Tells running programs that a setting changed. A program that hangs is passed over.</summary>
    public static void TellPrograms(string area) => SendMessageTimeout(Broadcast, SettingChange, 0, area, AbortIfHung, 1000, out _);

    [LibraryImport("user32", EntryPoint = "SendMessageTimeoutW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SendMessageTimeout(nint window, uint message, nint wParam, string lParam, uint flags, uint timeout, out nint result);

    /// <summary>The caller frees the scheme with LocalFree.</summary>
    [LibraryImport("powrprof")]
    public static partial uint PowerGetActiveScheme(nint root, out nint scheme);

    [LibraryImport("powrprof")]
    public static partial uint PowerReadACValueIndex(nint root, in Guid scheme, in Guid group, in Guid setting, out uint value);

    [LibraryImport("powrprof")]
    public static partial uint PowerReadDCValueIndex(nint root, in Guid scheme, in Guid group, in Guid setting, out uint value);

    [LibraryImport("powrprof")]
    public static partial uint PowerReadACDefaultIndex(nint root, in Guid personality, in Guid group, in Guid setting, out uint value);

    [LibraryImport("powrprof")]
    public static partial uint PowerReadDCDefaultIndex(nint root, in Guid personality, in Guid group, in Guid setting, out uint value);

    [LibraryImport("powrprof")]
    public static partial uint PowerSettingAccessCheck(int access, in Guid setting);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetSystemPowerStatus(out PowerStatus status);

    [StructLayout(LayoutKind.Sequential)]
    public struct PowerStatus
    {
        public byte AcLine;
        public byte BatteryFlag;
        public byte BatteryPercent;
        public byte SystemStatus;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }
}
