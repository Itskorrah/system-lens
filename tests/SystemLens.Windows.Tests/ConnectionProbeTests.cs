using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using SystemLens.Core.Connection;
using SystemLens.Core.Devices;
using SystemLens.Windows.Connection;
using SystemLens.Windows.Machine;

namespace SystemLens.Windows.Tests;

/// <summary>Everything here stays on this PC. What needs a network runs only on a machine that is thrown away afterwards.</summary>
public class ConnectionProbeTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>Answers one request on this PC with exactly this text.</summary>
    private sealed class Server : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public Server(string? answer)
        {
            _listener.Start();
            Request = Task.Run(async () =>
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync();
                NetworkStream stream = client.GetStream();
                var request = new StringBuilder();
                byte[] part = new byte[1024];
                while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal) && await stream.ReadAsync(part) is > 0 and var read)
                {
                    request.Append(Encoding.ASCII.GetString(part, 0, read));
                }

                if (answer is null)
                {
                    await Task.Delay(Timeout.Infinite, _stop.Token).ContinueWith(_ => { }, TaskScheduler.Default);
                }
                else
                {
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
                }

                return request.ToString();
            });
        }

        private readonly CancellationTokenSource _stop = new();

        public Task<string> Request { get; }
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public Uri Page => new($"http://127.0.0.1:{Port}{ConnectionCheck.PagePath}");

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            _stop.Dispose();
        }
    }

    private static string Answer(string status, string body, string headers = "") => $"HTTP/1.1 {status}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n{headers}\r\n{body}";

    [Theory]
    [InlineData("200 OK", ConnectionCheck.PageText, "", PageOutcome.Right, null)]
    [InlineData("200 OK", "Microsoft Connect Test, almost", "", PageOutcome.Other, null)]
    [InlineData("200 OK", "<html>Welcome to the hotel</html>", "", PageOutcome.Other, null)]
    [InlineData("200 OK", "", "", PageOutcome.Other, null)]
    [InlineData("302 Found", "", "Location: https://login.hotel.example/start?from=here\r\n", PageOutcome.Other, "login.hotel.example")]
    [InlineData("302 Found", "", "Location: /start\r\n", PageOutcome.Other, null)]
    [InlineData("511 Network Authentication Required", "", "", PageOutcome.Other, null)]
    public async Task Only_the_exact_page_counts(string status, string body, string headers, PageOutcome expected, string? ledTo)
    {
        using var server = new Server(Answer(status, body, headers));
        PageAnswer answer = await ConnectionProbe.OpenAsync(server.Page, Family.V4, null, Long, Cancellation);
        Assert.Equal((expected, ledTo), (answer.Outcome, answer.LedTo));
        Assert.Equal(int.Parse(status[..3], System.Globalization.CultureInfo.InvariantCulture), answer.Status);
    }

    [Fact]
    public async Task The_page_learns_nothing_about_this_pc()
    {
        using var server = new Server(Answer("200 OK", ConnectionCheck.PageText));
        await ConnectionProbe.OpenAsync(server.Page, Family.V4, null, Long, Cancellation);
        Assert.Equal($"GET {ConnectionCheck.PagePath} HTTP/1.1\r\nHost: 127.0.0.1:{server.Port}\r\n\r\n", await server.Request.WaitAsync(Long, Cancellation));
    }

    [Theory]
    [InlineData("200 OK", ConnectionCheck.PageText, PageOutcome.Right)]
    [InlineData("407 Proxy Authentication Required", "", PageOutcome.ProxyAsksWho)]
    public async Task A_proxy_gets_the_whole_address_and_never_an_account(string status, string body, PageOutcome expected)
    {
        using var proxy = new Server(Answer(status, body, "Proxy-Authenticate: Negotiate\r\n"));
        var page = new Uri("http://page.example" + ConnectionCheck.PagePath);
        Assert.Equal(expected, (await ConnectionProbe.OpenAsync(page, Family.V4, $"127.0.0.1:{proxy.Port}", Long, Cancellation)).Outcome);
        string request = await proxy.Request.WaitAsync(Long, Cancellation);
        Assert.StartsWith("GET http://page.example" + ConnectionCheck.PagePath, request, StringComparison.Ordinal);
        Assert.DoesNotContain("Authorization", request, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Nobody_there_and_nobody_answering_are_told_apart_and_a_cancelled_test_ends()
    {
        int free;
        using (var closed = new TcpListener(IPAddress.Loopback, 0))
        {
            closed.Start();
            free = ((IPEndPoint)closed.LocalEndpoint).Port;
        }

        Assert.Equal(PageOutcome.NoConnection, (await ConnectionProbe.OpenAsync(new Uri($"http://127.0.0.1:{free}/"), Family.V4, null, Long, Cancellation)).Outcome);
        Assert.Null(await ConnectionProbe.MeasureAsync(new IPEndPoint(IPAddress.Loopback, free), Long, Cancellation));

        using var silent = new Server(null);
        Assert.Equal(PageOutcome.NoAnswer, (await ConnectionProbe.OpenAsync(silent.Page, Family.V4, null, TimeSpan.FromMilliseconds(300), Cancellation)).Outcome);
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ConnectionProbe.OpenAsync(silent.Page, Family.V4, null, Long, stopped.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ConnectionProbe().LookUpAsync("localhost.example", Family.V4, stopped.Token));
    }

    [Fact]
    public async Task A_connection_is_measured_and_this_pc_answers_its_own_ping()
    {
        using var server = new Server("");
        Assert.InRange((await ConnectionProbe.MeasureAsync(new IPEndPoint(IPAddress.Loopback, server.Port), Long, Cancellation))!.Value, 0, Long.TotalMilliseconds);
        Assert.NotNull(await new ConnectionProbe().PingRouterAsync("127.0.0.1", Cancellation));
    }

    [Theory]
    [InlineData("proxy.example:8080", "proxy.example:8080")]
    [InlineData("http=one.example:80;https=two.example:81", "one.example:80")]
    [InlineData("https=two.example:81", null)]
    [InlineData("http://proxy.example:8080", "proxy.example:8080")]
    [InlineData("one.example:80;two.example:81", "one.example:80")]
    public void The_proxy_for_the_page_is_found(string setting, string? expected) => Assert.Equal(expected, ConnectionProbe.PlainProxy(setting));

    [Fact]
    public void Proxy_settings_are_told_apart()
    {
        Assert.Equal(new ProxySetup(ProxyKind.Script, "config.example"), ConnectionProbe.Describe(true, "http://config.example/proxy.pac", null));
        Assert.Equal(new ProxySetup(ProxyKind.Script), ConnectionProbe.Describe(false, "file:///C:/proxy.pac", null));
        Assert.Equal(new ProxySetup(ProxyKind.Manual, "a:1"), ConnectionProbe.Describe(true, null, "a:1"));
        Assert.Equal(new ProxySetup(ProxyKind.Automatic), ConnectionProbe.Describe(true, null, null));
        Assert.Equal(new ProxySetup(ProxyKind.None), ConnectionProbe.Describe(false, null, null));
        Assert.Equal(new ProxySetup(ProxyKind.None), ConnectionProbe.Describe(false, null, "a:1", "*"));
        Assert.True(ConnectionProbe.Describe(false, null, "a:1", "10.*;*.msftconnecttest.com").SkipsTestPage);
        Assert.False(ConnectionProbe.Describe(false, null, "a:1", "10.*;<local>;*.example.org").SkipsTestPage);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("<local>", false)]
    [InlineData("10.*;<local>", false)]
    [InlineData("*.EXAMPLE.org", true)]
    [InlineData("http://www.example.org", true)]
    [InlineData("example.org", false)]
    [InlineData("a.example <local> *", true)]
    public void Exceptions_of_a_proxy_are_understood(string? bypass, bool expected) => Assert.Equal(expected, ConnectionProbe.Skips(bypass, "www.example.org"));

    [Theory]
    [InlineData(NetworkInterfaceType.Ethernet, true, "Example Gigabit", LinkKind.Cable)]
    [InlineData(NetworkInterfaceType.Ethernet, false, "Virtual switch", LinkKind.Virtual)]
    [InlineData(NetworkInterfaceType.Ethernet, false, "TAP-Windows Adapter", LinkKind.Vpn)]
    [InlineData(NetworkInterfaceType.Ethernet, true, "Bluetooth Device (Personal Area Network)", LinkKind.Other)]
    [InlineData(NetworkInterfaceType.Wireless80211, true, "Example Wi-Fi", LinkKind.WiFi)]
    [InlineData(NetworkInterfaceType.Wireless80211, false, "Wi-Fi Direct Virtual Adapter", LinkKind.Virtual)]
    [InlineData((NetworkInterfaceType)53, false, "Tunnel", LinkKind.Vpn)]
    [InlineData(NetworkInterfaceType.Ppp, false, "Work", LinkKind.Vpn)]
    [InlineData(NetworkInterfaceType.Wwanpp2, true, "Mobile", LinkKind.Mobile)]
    public void Adapters_are_told_apart(NetworkInterfaceType type, bool isHardware, string words, LinkKind expected) => Assert.Equal(expected, ConnectionProbe.KindOf(type, isHardware, words));

    [Theory]
    [InlineData("192.0.2.5", true)]
    [InlineData("169.254.10.20", false)]
    [InlineData("2001:db8::1", true)]
    [InlineData("2001:0:1::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    public void Only_addresses_that_lead_out_count(string text, bool expected)
    {
        IPAddress address = IPAddress.Parse(text);
        Assert.Equal(expected, ConnectionProbe.LeadsOutV4(address) || ConnectionProbe.LeadsOutV6(address));
    }

    [Theory]
    [InlineData(0, 1, LookupOutcome.Answered)]
    [InlineData(0, 0, LookupOutcome.NoSuchName)]
    [InlineData(9003, 0, LookupOutcome.NoSuchName)]
    [InlineData(9501, 0, LookupOutcome.NoSuchName)]
    [InlineData(9002, 0, LookupOutcome.Refused)]
    [InlineData(9005, 0, LookupOutcome.Refused)]
    [InlineData(1460, 0, LookupOutcome.NoAnswer)]
    [InlineData(9852, 0, LookupOutcome.NoServer)]
    [InlineData(12345, 0, LookupOutcome.NoAnswer)]
    public void Answers_of_a_name_server_are_told_apart(int error, int addresses, LookupOutcome expected) => Assert.Equal(expected, ConnectionProbe.OutcomeOf(error, addresses));

    /// <summary>Sends nothing. Failures name no adapter and no address, because this also runs on real PCs.</summary>
    [Fact]
    public void How_this_pc_is_connected_is_read_without_contradiction()
    {
        ConnectionFacts facts = new ConnectionProbe().Read();
        Assert.NotNull(facts.Links);
        Assert.NotNull(facts.Proxy);
        Assert.True(facts.Links.All(l => l.Name.Length > 0 && l.SignalBars is null or (>= 0 and <= 5)), "A link without a name or with an impossible signal");
        Assert.True(facts.Links.Select(l => l.Id).Distinct().Count() == facts.Links.Count, "A link twice");
        Assert.True(facts.Families.Count == 0 || facts.Way is not null, "A family without a way");
        ConnectionReport report = ConnectionReport.Of(facts, null);
        Assert.True(report.Stations.Count == 4 && report.Title.Length > 0);
        if (facts.Way is { } way)
        {
            Traffic? traffic = new ConnectionProbe().ReadTraffic(way.Id);
            Assert.True(traffic is { Received: >= 0, Sent: >= 0 }, "No counters for the adapter in use");
        }
    }

    [Fact]
    public void Devices_are_read_with_their_state_and_driver()
    {
        IReadOnlyList<DeviceInfo> devices = DeviceReader.Read()!;
        Assert.NotEmpty(devices);
        Assert.True(devices.All(d => d.Name.Length > 0), "A device without a name");
        Assert.True(devices.All(d => d.Problem is null or >= 0 and < 100), "An impossible code");
        Assert.True(devices.Count(d => d.Problem == 0) > devices.Count / 2, "Most devices should work");
        Assert.True(devices.Any(d => d is { IsWindowsDriver: true, DriverVersion: not null, DriverDate: not null, DriverMaker: not null }), "No driver of Windows with all its parts");
        Assert.True(devices.All(d => d.DriverDate is null || (d.DriverDate.Value.Year > 1960 && d.DriverDate <= DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1)))), "An impossible date");
    }

    [Theory]
    [InlineData(@"ROOT\NET\0000", true)]
    [InlineData(@"SWD\MMDEVAPI\X", true)]
    [InlineData(@"PCI\VEN_1&DEV_2\3", false)]
    [InlineData(@"USB\VID_1&PID_2\3", false)]
    public void Devices_made_by_software_are_known_by_their_id(string id, bool expected) => Assert.Equal(expected, DeviceReader.IsMadeBySoftware(id));

    /// <summary>The whole test with a real internet connection. These machines answer no pings to a router, but everything else.</summary>
    [DisposableMachineFact]
    public async Task A_real_connection_gets_to_the_internet()
    {
        var probe = new ConnectionProbe();
        ConnectionFacts facts = probe.Read();
        Assert.True(ConnectionCheck.CanTest(facts));
        ConnectionTest test = await ConnectionCheck.RunAsync(probe, facts, null, Cancellation);
        Assert.Contains(test.Lookups, l => l is { Outcome: LookupOutcome.Answered, IsRight: true, Name: ConnectionCheck.KnownName });
        Assert.Equal(PageOutcome.Right, test.PageV4?.Outcome);
        Assert.True(test.Connects.Answered > 0);
        Assert.Null(test.Outside);
        Assert.True(await probe.ReachOutsideAsync(Family.V4, Cancellation));
        Assert.Contains(ConnectionReport.Of(facts, test).Stations, s => s is { Name: "Internet", State: StationState.Works or StationState.Slow });

        // A name that cannot exist is told apart from a server that does not answer.
        Assert.Equal(LookupOutcome.NoSuchName, (await probe.LookUpAsync("systemlens-test.invalid", Family.V4, Cancellation)).Outcome);
    }
}
