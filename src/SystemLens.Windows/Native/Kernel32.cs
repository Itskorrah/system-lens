using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SystemLens.Windows.Native;

internal static partial class Kernel32
{
    public const uint FileListDirectory = 0x0001;
    public const uint ShareAll = 0x7;
    public const uint OpenExisting = 3;
    public const uint BackupSemantics = 0x0200_0000;

    public const int FileFullDirectoryInfo = 14;
    public const int FileFullDirectoryRestartInfo = 15;
    public const int FileIdExtdDirectoryInfo = 19;
    public const int FileIdExtdDirectoryRestartInfo = 20;

    public const int ErrorFileNotFound = 2;
    public const int ErrorAccessDenied = 5;
    public const int ErrorNoMoreFiles = 18;
    public const int ErrorNotSupported = 50;
    public const int ErrorInvalidParameter = 87;

    [LibraryImport("kernel32", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, byte* buffer, uint size);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetSystemTimes(out long idle, out long kernel, out long user);

    [LibraryImport("kernel32", EntryPoint = "K32GetPerformanceInfo", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetPerformanceInfo(ref PerformanceInformation info, uint size);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetSystemPowerStatus(out SystemPowerStatus status);

    [StructLayout(LayoutKind.Sequential)]
    public struct PerformanceInformation
    {
        public uint Size;
        public nuint CommitTotal;
        public nuint CommitLimit;
        public nuint CommitPeak;
        public nuint PhysicalTotal;
        public nuint PhysicalAvailable;
        public nuint SystemCache;
        public nuint KernelTotal;
        public nuint KernelPaged;
        public nuint KernelNonpaged;
        public nuint PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }
}

internal static partial class Ntdll
{
    public const int SystemProcessInformation = 5;
    public const int SystemProcessorPerformanceInformation = 8;
    public const int StatusInfoLengthMismatch = unchecked((int)0xC000_0004);

    [LibraryImport("ntdll")]
    public static unsafe partial int NtQuerySystemInformation(int infoClass, byte* buffer, uint size, out uint needed);
}

internal static partial class IpHelper
{
    [LibraryImport("iphlpapi")]
    public static unsafe partial uint GetIfTable2(out byte* table);

    [LibraryImport("iphlpapi")]
    public static unsafe partial void FreeMibTable(byte* table);
}

internal static partial class User32
{
    public const int CurrentSettings = -1;
    public const uint AttachedToDesktop = 1;
    public const uint PrimaryDevice = 4;

    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplayDevicesW")]
    [return: MarshalAs(UnmanagedType.Bool)]
#pragma warning disable SYSLIB1054 // Fixed-size inline strings need the classic marshaller.
    public static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice info, uint flags);

    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplaySettings(string device, int mode, ref DeviceMode settings);
#pragma warning restore SYSLIB1054

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DeviceMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion;
        public ushort DriverVersion;
        public ushort Size;
        public ushort DriverExtra;
        public uint Fields;
        public int PositionX;
        public int PositionY;
        public uint DisplayOrientation;
        public uint DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel;
        public uint PelsWidth;
        public uint PelsHeight;
        public uint DisplayFlags;
        public uint DisplayFrequency;
        public uint IcmMethod;
        public uint IcmIntent;
        public uint MediaType;
        public uint DitherType;
        public uint Reserved1;
        public uint Reserved2;
        public uint PanningWidth;
        public uint PanningHeight;
    }
}

internal static partial class Pdh
{
    public const uint FormatDouble = 0x200;
    public const uint NoCap100 = 0x8000;
    public const uint MoreData = 0x8000_07D2;

    [LibraryImport("pdh", EntryPoint = "PdhOpenQueryW")]
    public static partial uint OpenQuery(nint source, nint user, out nint query);

    [LibraryImport("pdh", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint AddEnglishCounter(nint query, string path, nint user, out nint counter);

    [LibraryImport("pdh", EntryPoint = "PdhCollectQueryData")]
    public static partial uint Collect(nint query);

    [LibraryImport("pdh", EntryPoint = "PdhGetFormattedCounterValue")]
    public static partial uint GetValue(nint counter, uint format, nint type, out CounterValue value);

    [LibraryImport("pdh", EntryPoint = "PdhGetFormattedCounterArrayW")]
    public static unsafe partial uint GetArray(nint counter, uint format, ref uint bytes, out uint count, byte* items);

    [LibraryImport("pdh", EntryPoint = "PdhCloseQuery")]
    public static partial uint CloseQuery(nint query);

    [StructLayout(LayoutKind.Sequential)]
    public struct CounterValue
    {
        public uint Status;
        public double Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct CounterItem
    {
        public char* Name;
        public CounterValue Value;
    }
}
