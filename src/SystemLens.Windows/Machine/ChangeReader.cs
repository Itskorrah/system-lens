using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using SystemLens.Core.Changes;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Machine;

/// <summary>Reads what Windows recorded about changes and problems. All of it is open to every user, and nothing is changed.</summary>
public static class ChangeReader
{
    private static readonly Guid MicrosoftStore = new("855e8a7c-ecb4-4ca3-b045-1dfa50104289");

    /// <summary>The sources do not depend on each other and mostly wait, so they are read side by side.</summary>
    public static WindowsRecords Read(TimeSpan period)
    {
        var updates = Task.Run(() => ReadUpdates(period));
        var installers = Task.Run(() => ReadInstallers(period));
        var apps = Task.Run(ReadApps);
        var drivers = Task.Run(ReadDrivers);
        var clock = Task.Run(() => ReadClock(period));
        var failures = Task.Run(() => StabilityReader.ReadAppFailures(period));
        var shutdowns = Task.Run(() => StabilityReader.ReadShutdowns(period));
        return new WindowsRecords
        {
            Updates = updates.GetAwaiter().GetResult(),
            Installers = installers.GetAwaiter().GetResult(),
            Apps = apps.GetAwaiter().GetResult(),
            Drivers = drivers.GetAwaiter().GetResult(),
            Clock = clock.GetAwaiter().GetResult(),
            AppFailures = failures.GetAwaiter().GetResult(),
            Shutdowns = shutdowns.GetAwaiter().GetResult(),
            WindowsSetUpAt = ReadSetUp(),
        };
    }

    /// <summary>Only updates that finished. The same event reports drivers and Store apps.</summary>
    private static Reading<UpdateRecord> ReadUpdates(TimeSpan period)
    {
        using var fields = new EventLogPropertySelector([Field("updateTitle"), Field("serviceGuid")]);
        return EventLogs.Read("System", "Provider[@Name='Microsoft-Windows-WindowsUpdateClient'] and EventID=19", period, r =>
            r.GetPropertyValues(fields) is [string title, var service] ? new UpdateRecord(EventLogs.When(r), title.Trim(), service is Guid id && id == MicrosoftStore) : null);
    }

    /// <summary>Installed (1033), removed (1034) and patched (1036). Repairs (1035) are left out, because a check that changes nothing reports one too.</summary>
    private static Reading<InstallerRecord> ReadInstallers(TimeSpan period) =>
        EventLogs.Read("Application", "Provider[@Name='MsiInstaller'] and (EventID=1033 or EventID=1034 or EventID=1036)", period, r =>
        {
            string[] values = [.. r.Properties.Select(p => Convert.ToString(p.Value, CultureInfo.InvariantCulture) ?? "")];

            // The result comes after the product, its version and its language, and for a patch also after the name of the patch.
            int result = r.Id == 1036 ? 4 : 3;
            return values.Length > result && values[result] == "0" && values[0].Trim().Length > 0
                ? new InstallerRecord(EventLogs.When(r), r.Id switch { 1033 => InstallerAct.Installed, 1034 => InstallerAct.Removed, _ => InstallerAct.Patched }, values[0].Trim(), values[1].Trim() is { Length: > 0 } version ? version : null)
                : null;
        });

    private static Reading<ClockRecord> ReadClock(TimeSpan period)
    {
        const uint timeZoneOnly = 3;
        const uint hardwareClock = 2;
        using var fields = new EventLogPropertySelector([Field("OldTime"), Field("NewTime"), Field("Reason")]);
        return EventLogs.Read("System", "Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=1", period, r =>
            r.GetPropertyValues(fields) is [DateTime before, DateTime after, var reason] && reason is not timeZoneOnly
                ? new ClockRecord(EventLogs.Utc(before), EventLogs.Utc(after), reason is not hardwareClock)
                : null);
    }

    private static string Field(string name) => $"Event/EventData/Data[@Name='{name}']";

    private static Reading<Core.Machine.InstalledApp> ReadApps()
    {
        try
        {
            return new Reading<Core.Machine.InstalledApp>(InstalledAppsReader.Read());
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return Reading.Missing<Core.Machine.InstalledApp>("The list of apps could not be read.");
        }
    }

    /// <summary>Drivers that come with Windows have no "oem" name. They change with Windows updates, which are listed anyway.</summary>
    private static Reading<DriverRecord> ReadDrivers()
    {
        if (DeviceNative.Devices() is not { } devices)
        {
            return Reading.Missing<DriverRecord>("The list of devices could not be read.");
        }

        var drivers = new List<DriverRecord>();
        foreach (string id in devices)
        {
            if (DeviceNative.Open(id) is { } device
                && DeviceNative.Text(device, DeviceNative.DriverPackage) is { } package
                && package.StartsWith("oem", StringComparison.OrdinalIgnoreCase)
                && DeviceNative.Time(device, DeviceNative.InstalledAt) is { } at)
            {
                string name = DeviceNative.Text(device, DeviceNative.FriendlyName) ?? DeviceNative.Text(device, DeviceNative.Description) ?? "A device without a name";
                drivers.Add(new DriverRecord(name, package, DeviceNative.Text(device, DeviceNative.DriverVersion), at, DeviceNative.Time(device, DeviceNative.FirstInstalledAt)));
            }
        }

        return new Reading<DriverRecord>(drivers);
    }

    private static DateTimeOffset? ReadSetUp()
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return key?.GetValue("InstallDate") is int seconds and > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
    }
}
