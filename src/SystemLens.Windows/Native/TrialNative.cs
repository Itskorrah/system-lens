using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

internal static partial class TrialNative
{
    public const int SystemBatteryState = 5;

    [LibraryImport("powrprof")]
    public static partial uint PowerGetEffectiveOverlayScheme(out Guid scheme);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetLastInputInfo(ref LastInput info);

    /// <summary>Returns zero when the window does not answer in time.</summary>
    [LibraryImport("user32", EntryPoint = "SendMessageTimeoutW")]
    public static partial nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

    [LibraryImport("kernel32")]
    public static partial ulong GetTickCount64();

    [StructLayout(LayoutKind.Sequential)]
    public struct LastInput
    {
        public uint Size;
        public uint Tick;
    }

    /// <summary>SYSTEM_BATTERY_STATE. The rate is in milliwatts and negative while the battery drains.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BatteryState
    {
        public byte AcOnLine;
        public byte BatteryPresent;
        public byte Charging;
        public byte Discharging;
        public uint Spare;
        public uint MaxCapacity;
        public uint RemainingCapacity;
        public int Rate;
        public uint EstimatedTime;
        public uint DefaultAlert1;
        public uint DefaultAlert2;
    }
}
