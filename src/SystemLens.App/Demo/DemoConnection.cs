using SystemLens.Core.Connection;
using SystemLens.Core.Devices;

namespace SystemLens.App.Demo;

/// <summary>The states a made-up network can be in. The demo starts with the first.</summary>
internal enum DemoNetwork { WeakWiFi, Fine, NoNames, Hotel, Vpn, NoAdapter }

/// <summary>Answers for a network that does not exist. It sends nothing.</summary>
internal sealed class DemoConnection : IConnectionProbe
{
    private const string Router = "192.0.2.1";
    private readonly Random _random = new(5);

    public DemoNetwork Network { get; set; }

    /// <summary>How often the test asked something. A real network would have seen that.</summary>
    public int Sent { get; private set; }

    /// <summary>How long an answer takes in the demo. It has nothing to do with the times shown.</summary>
    public TimeSpan Wait { get; set; } = TimeSpan.FromMilliseconds(30);

    public ConnectionFacts Read()
    {
        var wifi = new NetworkLink
        {
            Id = "wifi",
            Name = "Wi-Fi",
            Adapter = "Example Wi-Fi 6E",
            Kind = LinkKind.WiFi,
            IsUp = true,
            BitsPerSecond = Network == DemoNetwork.WeakWiFi ? 72_000_000 : 1_200_000_000,
            SignalBars = Network == DemoNetwork.WeakWiFi ? 2 : 4,
            HasV4 = true,
            Routers = [Router],
            NameServers = [Router],
        };
        var cable = new NetworkLink { Id = "cable", Name = "Ethernet", Adapter = "Example 2.5G Network Adapter", Kind = LinkKind.Cable, IsUp = false };
        var vpn = new NetworkLink { Id = "vpn", Name = "Work VPN", Adapter = "Example VPN Adapter", Kind = LinkKind.Vpn, IsUp = true, HasV4 = true, NameServers = ["198.51.100.53"] };
        return new ConnectionFacts
        {
            Links = Network switch { DemoNetwork.NoAdapter => [], DemoNetwork.Vpn => [wifi, cable, vpn], _ => [wifi, cable] },
            RouteV4 = Network switch { DemoNetwork.NoAdapter => null, DemoNetwork.Vpn => vpn.Id, _ => wifi.Id },
            Windows = Network switch { DemoNetwork.NoAdapter => WindowsOpinion.None, DemoNetwork.Hotel => WindowsOpinion.Limited, _ => WindowsOpinion.Internet },
            Proxy = new ProxySetup(ProxyKind.Automatic),
        };
    }

    public async Task<double?> PingRouterAsync(string router, CancellationToken cancellation)
    {
        Sent++;
        await Task.Delay(Wait, cancellation).ConfigureAwait(false);
        return Network != DemoNetwork.WeakWiFi ? 2 + _random.Next(3) : _random.Next(6) == 0 ? null : 38 + _random.Next(90);
    }

    public bool? IsInNetwork(string router, string linkId) => true;

    public async Task<NameLookup> LookUpAsync(string name, Family family, CancellationToken cancellation)
    {
        Sent++;
        await Task.Delay(Wait, cancellation).ConfigureAwait(false);
        return Network is DemoNetwork.NoNames or DemoNetwork.Vpn ? new NameLookup(name, LookupOutcome.NoAnswer, 12_000)
            : new NameLookup(name, LookupOutcome.Answered, (Network == DemoNetwork.WeakWiFi ? 60 : 9) + _random.Next(8));
    }

    public async Task<PageAnswer> OpenPageAsync(Family family, bool throughProxy, CancellationToken cancellation)
    {
        Sent++;
        await Task.Delay(Wait, cancellation).ConfigureAwait(false);
        return Network switch
        {
            DemoNetwork.NoNames or DemoNetwork.Vpn => new PageAnswer(PageOutcome.NoName),
            DemoNetwork.Hotel => new PageAnswer(PageOutcome.Other, 302, "welcome.example-hotel.example"),
            _ => new PageAnswer(PageOutcome.Right, 200),
        };
    }

    public async Task<double?> ConnectToPageAsync(Family family, CancellationToken cancellation)
    {
        Sent++;
        await Task.Delay(Wait, cancellation).ConfigureAwait(false);
        return Network == DemoNetwork.WeakWiFi ? 82 + _random.Next(70) : 14 + _random.Next(6);
    }

    public async Task<bool> ReachOutsideAsync(Family family, CancellationToken cancellation)
    {
        Sent++;
        await Task.Delay(Wait, cancellation).ConfigureAwait(false);
        return Network == DemoNetwork.NoNames;
    }

    public Traffic? ReadTraffic(string linkId) => new(0, 0);
}

/// <summary>Devices of the demo PC. One has no driver and one is turned off, so that both can be seen.</summary>
internal static class DemoDevices
{
    public static IReadOnlyList<DeviceInfo> All(DateTimeOffset now)
    {
        DateOnly today = DateOnly.FromDateTime(now.LocalDateTime);
        DeviceInfo Device(string name, string group, string version, int ageInDays, int installedDaysAgo, string maker) => new()
        {
            Name = name,
            Class = group,
            Problem = 0,
            Maker = maker,
            DriverVersion = version,
            DriverDate = today.AddDays(-ageInDays),
            DriverMaker = maker,
            InstalledAt = now.AddDays(-installedDaysAgo),
        };
        DeviceInfo BuiltIn(string name, string group, int? problem = 0) => new()
        {
            Name = name,
            Class = group,
            Problem = problem,
            Maker = "Microsoft",
            DriverVersion = "10.0.26100.7462",
            DriverDate = new DateOnly(2006, 6, 21),
            DriverMaker = "Microsoft",
            IsWindowsDriver = true,
            InstalledAt = now.AddDays(-410),
        };
        return
        [
            Device("Example Graphics 12 GB", "Display", "32.0.15.9144", 38, 14, "Example Graphics"),
            Device("Example Graphics Audio", "MEDIA", "1.4.3.2", 96, 14, "Example Graphics"),
            Device("Example 2.5G Network Adapter", "Net", "10.72.1210.2024", 748, 410, "Example Networks"),
            Device("Example Wi-Fi 6E", "Net", "23.120.0.3", 210, 180, "Example Networks"),
            Device("Example Bluetooth", "Bluetooth", "23.120.0.3", 210, 180, "Example Networks"),
            Device("Example USB Headset", "MEDIA", "5.12", 1460, 26, "Example Audio"),
            Device("Example Chipset Controller", "System", "6.0.0.51", 2310, 410, "Example Chips"),
            new DeviceInfo { Name = "Example Card Reader", Problem = 28, Maker = "Example Hardware" },
            BuiltIn("Example Webcam", "Camera", problem: 22),
            BuiltIn("Example NVMe 1TB", "DiskDrive"),
            BuiltIn("Example HDD 2TB", "DiskDrive"),
            BuiltIn("Standard NVM Express Controller", "SCSIAdapter"),
            BuiltIn("USB Root Hub (USB 3.0)", "USB"),
            BuiltIn("USB Root Hub (USB 3.0)", "USB"),
            BuiltIn("HID Keyboard Device", "Keyboard"),
            BuiltIn("HID-compliant mouse", "Mouse"),
            BuiltIn("High precision event timer", "System"),
            BuiltIn("Example Trusted Platform Module 2.0", "SecurityDevices"),
            .. Enumerable.Repeat(BuiltIn("Example 8-Core Processor", "Processor"), 16),
        ];
    }
}
