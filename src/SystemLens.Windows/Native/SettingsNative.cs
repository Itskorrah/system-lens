using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

internal static partial class SettingsNative
{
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
