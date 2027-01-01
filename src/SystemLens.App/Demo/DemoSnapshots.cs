using SystemLens.App.Services;
using SystemLens.Core.Recovery;
using SystemLens.Core.Settings;

namespace SystemLens.App.Demo;

/// <summary>Two older snapshots of the made-up PC, so that there is something to compare.</summary>
internal static class DemoSnapshots
{
    public static void Fill(AppServices services, DateTimeOffset now)
    {
        Snapshot today = new SnapshotFacts
        {
            Settings = SettingsCheck.Of(services.Settings, services.WindowsSettings),
            Startup = services.Machine.ReadStartup(),
            Apps = services.Machine.ReadApps(),
            Services = services.ServiceControl.Read(),
            Devices = services.Machine.ReadDevices(),
            Profile = services.Machine.ReadProfile(),
        }.Take("Before the graphics driver", now.AddDays(-9));
        services.History.AddSnapshot(today with { Name = "New PC", At = now.AddDays(-160), Items = Changed(today, 7, services) });
        services.History.AddSnapshot(today with { Items = Changed(today, 2, services) });
    }

    /// <summary>The same list with some facts as they could have been before.</summary>
    private static IReadOnlyList<SnapshotItem> Changed(Snapshot today, int count, AppServices services)
    {
        var left = new Dictionary<SnapshotArea, int>();
        return [.. today.Items.Select((item, i) =>
        {
            int seen = left[item.Area] = left.GetValueOrDefault(item.Area) + 1;
            if (seen % 3 != 1 || seen > count * 3)
            {
                return item;
            }

            return item.Area switch
            {
                SnapshotArea.Settings when services.Settings.Find(item.Key)?.Choices.FirstOrDefault(c => c.Data != item.Number && c.OnlyInWindows is null) is { } other => item with { Value = other.Name, Number = other.Data },
                SnapshotArea.Startup => item with { Value = item.Number == 1 ? "Off" : "On", Number = 1 - item.Number },
                SnapshotArea.Apps => count > 2 && seen % 2 == 0 ? null : item with { Value = "1.0.4" },
                SnapshotArea.Drivers => item with { Value = "9.2.0.11" },
                SnapshotArea.Windows => item with { Value = "Windows 11 Pro 24H2, build 26100.3194" },
                SnapshotArea.Storage => item with { Value = "412 GB free of 930 GB" },
                _ => item,
            };
        }).OfType<SnapshotItem>()];
    }
}
