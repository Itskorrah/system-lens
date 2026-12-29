using System.ComponentModel;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using SystemLens.Core.Machine;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Machine;

/// <summary>Collects slow-changing hardware and Windows facts. A section that fails is reported, and the rest still loads.</summary>
public static class MachineProfileReader
{
    private const string DisplayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static MachineProfile Read()
    {
        var unavailable = new List<string>();
        T Section<T>(string name, T fallback, Func<T> read)
        {
            try
            {
                return read();
            }
            catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or IOException or Win32Exception or FormatException or InvalidCastException or OverflowException or ArgumentException or System.Security.SecurityException)
            {
                unavailable.Add(name + ": " + ex.Message.Trim());
                return fallback;
            }
        }

        return new MachineProfile
        {
            OperatingSystem = ReadOperatingSystem(),
            Processor = Section("Processor", null, ReadProcessor),
            MemoryModules = Section("Memory modules", [], ReadMemoryModules),
            MemorySlots = Section("Memory slots", null, ReadMemorySlots),
            TotalMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            Graphics = Section("Graphics", [], ReadGraphics),
            Displays = Section("Displays", [], ReadDisplays),
            Drives = Section("Drives", [], ReadDrives),
            Volumes = Section("Volumes", [], ReadVolumes),
            Motherboard = Section("Motherboard", null, () => Describe(@"root\cimv2", "SELECT Manufacturer, Product FROM Win32_BaseBoard", "Manufacturer", "Product")),
            Firmware = Section("Firmware", null, () => Describe(@"root\cimv2", "SELECT Manufacturer, SMBIOSBIOSVersion FROM Win32_BIOS", "Manufacturer", "SMBIOSBIOSVersion")),
            SystemModel = Section("Model", null, () => Describe(@"root\cimv2", "SELECT Manufacturer, Model FROM Win32_ComputerSystem", "Manufacturer", "Model")),
            Battery = Section("Battery", null, ReadBattery),
            Unavailable = unavailable,
        };
    }

    public static IReadOnlyList<VolumeInfo> ReadVolumes()
    {
        string system = Storage.KnownFolders.SystemDrive;
        var volumes = new List<VolumeInfo>();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable))
            {
                continue;
            }

            try
            {
                if (drive.IsReady)
                {
                    volumes.Add(new VolumeInfo(drive.Name, drive.VolumeLabel, drive.DriveFormat, drive.TotalSize, drive.TotalFreeSpace, drive.Name.Equals(system, StringComparison.OrdinalIgnoreCase)) { IsRemovable = drive.DriveType == DriveType.Removable });
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A card reader or a locked encrypted drive can go away between the two calls.
            }
        }

        return volumes;
    }

    /// <summary>Windows Update and the component store each leave a marker that exists only while a restart is due.</summary>
    public static bool IsRestartPending()
    {
        using RegistryKey? update = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
        using RegistryKey? servicing = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        return update is not null || servicing is not null;
    }

    private static OperatingSystemInfo ReadOperatingSystem()
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        int build = Environment.OSVersion.Version.Build;
        string product = key?.GetValue("ProductName") as string ?? "Windows";

        // Microsoft left ProductName at "Windows 10" on Windows 11. The build number is what tells them apart.
        if (build >= 22000)
        {
            product = product.Replace("Windows 10", "Windows 11", StringComparison.Ordinal);
        }

        DateTimeOffset? installed = key?.GetValue("InstallDate") is int seconds and > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        return new OperatingSystemInfo(
            product,
            key?.GetValue("DisplayVersion") as string ?? "",
            build,
            key?.GetValue("UBR") as int? ?? 0,
            RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
            installed,
            DateTimeOffset.Now - TimeSpan.FromMilliseconds(Environment.TickCount64));
    }

    private static ProcessorInfo? ReadProcessor()
    {
        ProcessorInfo[] processors = [.. Query(@"root\cimv2", "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, VirtualizationFirmwareEnabled FROM Win32_Processor",
            o => new ProcessorInfo(Text(o, "Name") ?? "Processor", Number(o, "NumberOfCores") ?? 0, Number(o, "NumberOfLogicalProcessors") ?? 0, Number(o, "MaxClockSpeed"))
            {
                SecondCacheBytes = Kilobytes(o, "L2CacheSize"),
                ThirdCacheBytes = Kilobytes(o, "L3CacheSize"),
                IsVirtualizationOn = o["VirtualizationFirmwareEnabled"] as bool?,
            })];
        return processors.Length == 0 ? null : processors[0] with
        {
            Cores = processors.Sum(p => p.Cores),
            LogicalProcessors = processors.Sum(p => p.LogicalProcessors),

            // Under Windows' own virtual machines the processor itself no longer says that it can run them.
            IsVirtualizationOn = processors[0].IsVirtualizationOn == false && Query(@"root\cimv2", "SELECT HypervisorPresent FROM Win32_ComputerSystem", o => o["HypervisorPresent"] is true).Any(h => h) ? true : processors[0].IsVirtualizationOn,
        };
    }

    private static IReadOnlyList<MemoryModule> ReadMemoryModules() =>
        Query(@"root\cimv2", "SELECT DeviceLocator, Capacity, Speed, ConfiguredClockSpeed, Manufacturer FROM Win32_PhysicalMemory",
            o => new MemoryModule(Text(o, "DeviceLocator") ?? "Slot", Convert.ToInt64(o["Capacity"] ?? 0L, CultureInfo.InvariantCulture), Number(o, "Speed"), Number(o, "ConfiguredClockSpeed"), Text(o, "Manufacturer")));

    private static int? ReadMemorySlots()
    {
        int slots = Query(@"root\cimv2", "SELECT MemoryDevices FROM Win32_PhysicalMemoryArray", o => Number(o, "MemoryDevices") ?? 0).Sum();
        return slots > 0 ? slots : null;
    }

    private static List<GraphicsAdapter> ReadGraphics()
    {
        Dictionary<string, long> memory = ReadGraphicsMemory();
        return Query(@"root\cimv2", "SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController", o =>
        {
            string name = Text(o, "Name") ?? "Graphics adapter";
            DateTimeOffset? date = Text(o, "DriverDate") is { Length: > 0 } raw ? ManagementDateTimeConverter.ToDateTime(raw) : null;
            return new GraphicsAdapter(name, memory.TryGetValue(name, out long bytes) ? bytes : null, Text(o, "DriverVersion"), date);
        });
    }

    /// <summary>WMI reports graphics memory in 32 bits and stops at 4 GB, so the driver's own 64-bit value is used.</summary>
    private static Dictionary<string, long> ReadGraphicsMemory()
    {
        var result = new Dictionary<string, long>();
        using RegistryKey? displays = Registry.LocalMachine.OpenSubKey(DisplayClassKey);
        foreach (string name in displays?.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)) ?? [])
        {
            using RegistryKey? adapter = displays!.OpenSubKey(name);
            if (adapter?.GetValue("DriverDesc") is string description && adapter.GetValue("HardwareInformation.qwMemorySize") is long bytes and > 0)
            {
                result[description] = bytes;
            }
        }

        return result;
    }

    private static List<DisplayInfo> ReadDisplays()
    {
        var displays = new List<DisplayInfo>();
        var device = new User32.DisplayDevice { Size = Marshal.SizeOf<User32.DisplayDevice>() };
        for (uint i = 0; User32.EnumDisplayDevices(null, i, ref device, 0); i++)
        {
            var mode = new User32.DeviceMode { Size = (ushort)Marshal.SizeOf<User32.DeviceMode>() };
            if ((device.StateFlags & User32.AttachedToDesktop) == 0 || !User32.EnumDisplaySettings(device.DeviceName, User32.CurrentSettings, ref mode))
            {
                continue;
            }

            (uint width, uint height, uint hertz) = (mode.PelsWidth, mode.PelsHeight, mode.DisplayFrequency);
            uint highest = hertz;
            for (int m = 0; User32.EnumDisplaySettings(device.DeviceName, m, ref mode); m++)
            {
                if (mode.PelsWidth == width && mode.PelsHeight == height)
                {
                    highest = Math.Max(highest, mode.DisplayFrequency);
                }
            }

            bool primary = (device.StateFlags & User32.PrimaryDevice) != 0;
            string label = primary ? "Main display" : "Display " + (displays.Count + 1).ToString(CultureInfo.CurrentCulture);
            displays.Add(new DisplayInfo(label, (int)width, (int)height, (int)hertz, (int)highest, primary));
        }

        return displays;
    }

    private static IReadOnlyList<PhysicalDrive> ReadDrives() =>
        Query(@"root\Microsoft\Windows\Storage", "SELECT FriendlyName, MediaType, BusType, Size, HealthStatus, UniqueId, DeviceId FROM MSFT_PhysicalDisk", o => new PhysicalDrive(
            Text(o, "FriendlyName") ?? "Drive",
            Number(o, "MediaType") switch { 3 => DriveMedia.HardDisk, 4 => DriveMedia.SolidState, _ => DriveMedia.Unknown },
            Number(o, "BusType") switch { 7 => "USB", 8 => "RAID", 11 => "SATA", 12 => "SD", 17 => "NVMe", _ => "" },
            Convert.ToInt64(o["Size"] ?? 0L, CultureInfo.InvariantCulture),
            Number(o, "HealthStatus") switch { 0 => DriveHealth.Healthy, 1 => DriveHealth.Warning, 2 => DriveHealth.Unhealthy, _ => DriveHealth.Unknown },
            Text(o, "UniqueId") ?? Text(o, "DeviceId") ?? "")
        {
            Number = int.TryParse(Text(o, "DeviceId"), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null,
        });

    private static BatteryInfo? ReadBattery()
    {
        const byte noBattery = 128;
        const byte unknown = 255;
        if (!Kernel32.GetSystemPowerStatus(out Kernel32.SystemPowerStatus status) || status.BatteryFlag == unknown || (status.BatteryFlag & noBattery) != 0)
        {
            return null;
        }

        return new BatteryInfo(
            status.BatteryLifePercent == unknown ? null : status.BatteryLifePercent,
            status.AcLineStatus == 1,
            Capacity("SELECT DesignedCapacity FROM BatteryStaticData", "DesignedCapacity"),
            Capacity("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity"));
    }

    private static long? Capacity(string query, string property)
    {
        try
        {
            long total = Query(@"root\wmi", query, o => Convert.ToInt64(o[property] ?? 0L, CultureInfo.InvariantCulture)).Where(c => c < uint.MaxValue).Sum(); // The largest value stands for "unknown".
            return total > 0 ? total : null;
        }
        catch (ManagementException)
        {
            return null; // Many batteries do not report capacity. The charge level is still useful.
        }
    }

    private static string? Describe(string scope, string query, string first, string second)
    {
        string? text = Query(scope, query, o => string.Join(' ', new[] { Text(o, first), Text(o, second) }.Where(t => !string.IsNullOrEmpty(t)))).FirstOrDefault();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static List<T> Query<T>(string scope, string query, Func<ManagementBaseObject, T> read)
    {
        using var searcher = new ManagementObjectSearcher(scope, query);
        using ManagementObjectCollection results = searcher.Get();
        var items = new List<T>();
        foreach (ManagementBaseObject result in results)
        {
            using (result)
            {
                items.Add(read(result));
            }
        }

        return items;
    }

    private static string? Text(ManagementBaseObject item, string property) => item[property]?.ToString()?.Trim();

    private static int? Number(ManagementBaseObject item, string property) =>
        item[property] is { } value ? Convert.ToInt32(value, CultureInfo.InvariantCulture) : null;

    private static long? Kilobytes(ManagementBaseObject item, string property) => Number(item, property) is > 0 and var size ? size * 1024L : null;
}
