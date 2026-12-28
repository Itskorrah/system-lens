using System.Globalization;
using SystemLens.Core.Devices;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Machine;

/// <summary>Reads the devices that are connected now, their drivers and what Windows says about them. Every user may.</summary>
public static class DeviceReader
{
    /// <summary>Null when Windows does not give the list, which is not the same as no devices.</summary>
    public static IReadOnlyList<DeviceInfo>? Read()
    {
        if (DeviceNative.Devices(onlyConnected: true) is not { } ids)
        {
            return null;
        }

        var devices = new List<DeviceInfo>();
        foreach (string id in ids)
        {
            if (DeviceNative.Open(id) is not { } device)
            {
                continue; // It was unplugged in this moment.
            }

            int? problem = DeviceNative.Problem(device);
            string? package = DeviceNative.Text(device, DeviceNative.DriverPackage);
            if (package is null && problem == 0)
            {
                continue; // It works without a driver of its own, so there is nothing to say about it.
            }

            devices.Add(new DeviceInfo
            {
                Name = DeviceNative.Text(device, DeviceNative.FriendlyName) ?? DeviceNative.Text(device, DeviceNative.Description) ?? DeviceNative.Text(device, DeviceNative.ReportedName) ?? "A device without a name",
                Class = DeviceNative.Text(device, DeviceNative.ClassName),
                Problem = problem,
                Maker = DeviceNative.Text(device, DeviceNative.Manufacturer),
                DriverVersion = DeviceNative.Text(device, DeviceNative.DriverVersion),
                DriverDate = DeviceNative.Time(device, DeviceNative.DriverDate) is { } date ? DateOnly.FromDateTime(date.UtcDateTime) : null, // Kept as midnight in UTC.
                DriverMaker = DeviceNative.Text(device, DeviceNative.DriverProvider),
                IsWindowsDriver = package is not null && !package.StartsWith("oem", StringComparison.OrdinalIgnoreCase),
                InstalledAt = DeviceNative.Time(device, DeviceNative.InstalledAt),
                IsSoftware = IsMadeBySoftware(id),
            });
        }

        return devices;
    }

    internal static bool IsMadeBySoftware(string id) =>
        id.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) || id.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase) || id.StartsWith(@"SW\", true, CultureInfo.InvariantCulture);
}
