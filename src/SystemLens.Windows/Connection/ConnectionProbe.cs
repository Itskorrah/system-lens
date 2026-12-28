using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Enumeration;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using SystemLens.Core.Connection;
using SystemLens.Windows.Native;
using Windows.Networking.Connectivity;

namespace SystemLens.Windows.Connection;

/// <summary>
/// Reads how this PC is connected and, when asked, tests it. The caller names the places it contacts before the start.
/// It never asks for the name of a Wi-Fi network, because Windows counts that as asking where the PC is.
/// </summary>
public sealed class ConnectionProbe : IConnectionProbe
{
    private static readonly TimeSpan PingTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LookupTime = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan PageTime = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ConnectTime = TimeSpan.FromSeconds(5);
    private static readonly IPNetwork MadeUpNameServers = IPNetwork.Parse("fec0:0:0:ffff::/64");
    private static readonly IPNetwork Global = IPNetwork.Parse("2000::/3");
    private static readonly IPNetwork Teredo = IPNetwork.Parse("2001::/32");

    private readonly ConcurrentDictionary<Family, IPAddress> _pages = [];

    public ConnectionFacts Read()
    {
        _pages.Clear(); // Another network can lead to another address.
        (WindowsOpinion opinion, Dictionary<Guid, int> bars) = AskWindows();
        return new ConnectionFacts
        {
            Links = ReadLinks(bars),
            RouteV4 = ConnectionNative.AdapterFor(IPAddress.Parse(ConnectionCheck.OutsideV4))?.ToString("B"),
            RouteV6 = ConnectionNative.AdapterFor(IPAddress.Parse(ConnectionCheck.OutsideV6))?.ToString("B"),
            Windows = opinion,
            Proxy = ConnectionNative.ReadProxy() is { } proxy ? Describe(proxy.IsAutomatic, proxy.Script, proxy.Proxy, proxy.Bypass) : null,
        };
    }

    internal static ProxySetup Describe(bool isAutomatic, string? script, string? proxy, string? bypass = null) =>
        script is not null ? new ProxySetup(ProxyKind.Script, Uri.TryCreate(script, UriKind.Absolute, out Uri? place) && place.Host.Length > 0 ? place.Host : null)
        : proxy is not null && PlainProxy(proxy) is { } server && !Skips(bypass, "any.example") ? new ProxySetup(ProxyKind.Manual, server) { SkipsTestPage = Skips(bypass, ConnectionCheck.PageV4) }
        : new ProxySetup(isAutomatic ? ProxyKind.Automatic : ProxyKind.None);

    /// <summary>Whether the exceptions of a proxy, such as "*.example;10.*;&lt;local&gt;", hold for a place. A name that nobody uses matches only an exception for everything.</summary>
    internal static bool Skips(string? bypass, string host) => (bypass ?? "").Split([';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(rule => rule.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? rule[7..] : rule)
        .Any(rule => FileSystemName.MatchesSimpleExpression(rule, host));

    /// <summary>Windows keeps either one server for everything or a list such as "http=one:80;https=two:80".</summary>
    internal static string? PlainProxy(string setting)
    {
        string[] parts = setting.Split([';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? chosen = parts.FirstOrDefault(p => p.StartsWith("http=", StringComparison.OrdinalIgnoreCase)) ?? parts.FirstOrDefault(p => !p.Contains('=', StringComparison.Ordinal));
        chosen = chosen?[(chosen.IndexOf('=', StringComparison.Ordinal) + 1)..];
        int scheme = chosen?.IndexOf("://", StringComparison.Ordinal) ?? -1;
        return scheme >= 0 ? chosen![(scheme + 3)..] : chosen;
    }

    private static List<NetworkLink>? ReadLinks(Dictionary<Guid, int> bars)
    {
        try
        {
            var links = new List<NetworkLink>();
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback && Guid.TryParse(adapter.Id, out Guid id) && Describe(adapter, id, bars) is { } link)
                {
                    links.Add(link);
                }
            }

            return links;
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    private static NetworkLink? Describe(NetworkInterface adapter, Guid id, Dictionary<Guid, int> bars)
    {
        IPInterfaceProperties properties = adapter.GetIPProperties();
        IPAddress[] addresses = [.. properties.UnicastAddresses.Select(a => a.Address)];
        var link = new NetworkLink
        {
            Id = id.ToString("B"),
            Name = adapter.Name,
            Adapter = adapter.Description,
            Kind = KindOf(adapter.NetworkInterfaceType, ConnectionNative.IsHardware(id) == true, adapter.Description + " " + adapter.Name),
            IsUp = adapter.OperationalStatus == OperationalStatus.Up,
            BitsPerSecond = adapter.OperationalStatus == OperationalStatus.Up && adapter.Speed > 0 ? adapter.Speed : null,
            SignalBars = bars.TryGetValue(id, out int strength) ? strength : null,
            HasV4 = addresses.Any(LeadsOutV4),
            HasV6 = addresses.Any(LeadsOutV6),
            Routers = [.. properties.GatewayAddresses.Select(g => g.Address).Where(IsSet).OrderBy(a => a.AddressFamily == AddressFamily.InterNetworkV6).Select(a => a.ToString()).Distinct()],
            NameServers = [.. properties.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork || !MadeUpNameServers.Contains(a)).Select(a => a.ToString()).Distinct()],
        };

        // What software made shows only while it is in use. That leaves out the helpers of Windows for tunnels and for Wi-Fi between two devices.
        return link.Kind is LinkKind.Cable or LinkKind.WiFi or LinkKind.Mobile || (link.IsUp && (link.HasV4 || link.HasV6)) ? link : null;
    }

    internal static LinkKind KindOf(NetworkInterfaceType type, bool isHardware, string words)
    {
        const NetworkInterfaceType softwareTunnel = (NetworkInterfaceType)53; // What newer VPN apps report.
        bool Says(string word) => words.Contains(word, StringComparison.OrdinalIgnoreCase);
        return type switch
        {
            NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel or softwareTunnel => LinkKind.Vpn,
            NetworkInterfaceType.Wireless80211 when isHardware => LinkKind.WiFi,
            NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 => LinkKind.Mobile,
            _ when Says("Bluetooth") => LinkKind.Other,
            _ when !isHardware && (Says("VPN") || Says("TAP-")) => LinkKind.Vpn,
            _ when !isHardware => LinkKind.Virtual,
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx => LinkKind.Cable,
            _ => LinkKind.Other,
        };
    }

    private static bool IsSet(IPAddress address) => !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any);

    /// <summary>Addresses that begin with 169.254 are made up by Windows when nobody gave it one.</summary>
    internal static bool LeadsOutV4(IPAddress address) => address.AddressFamily == AddressFamily.InterNetwork && address.GetAddressBytes() is not [169, 254, ..];

    internal static bool LeadsOutV6(IPAddress address) => address.AddressFamily == AddressFamily.InterNetworkV6 && Global.Contains(address) && !Teredo.Contains(address);

    private static (WindowsOpinion Opinion, Dictionary<Guid, int> Bars) AskWindows()
    {
        var bars = new Dictionary<Guid, int>();
        WindowsOpinion opinion = WindowsOpinion.Unknown;
        try
        {
            opinion = NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel() switch
            {
                null or NetworkConnectivityLevel.None => WindowsOpinion.None,
                NetworkConnectivityLevel.LocalAccess => WindowsOpinion.OnlyLocal,
                NetworkConnectivityLevel.ConstrainedInternetAccess => WindowsOpinion.Limited,
                NetworkConnectivityLevel.InternetAccess => WindowsOpinion.Internet,
                _ => WindowsOpinion.Unknown,
            };
            foreach (ConnectionProfile profile in NetworkInformation.GetConnectionProfiles())
            {
                if (profile.GetSignalBars() is { } strength && profile.NetworkAdapter is { } adapter)
                {
                    bars[adapter.NetworkAdapterId] = strength;
                }
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException or FileNotFoundException)
        {
            // Both are extras. The adapters are read without them.
        }

        return (opinion, bars);
    }

    public async Task<double?> PingRouterAsync(string router, CancellationToken cancellation)
    {
        using var ping = new Ping();
        try
        {
            PingReply reply = await ping.SendPingAsync(IPAddress.Parse(router), PingTime, [], null, cancellation).ConfigureAwait(false);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch (PingException)
        {
            cancellation.ThrowIfCancellationRequested();
            return null;
        }
    }

    public bool? IsInNetwork(string router, string linkId) => Guid.TryParse(linkId, out Guid id) ? ConnectionNative.IsNeighbour(IPAddress.Parse(router), id) : null;

    public async Task<NameLookup> LookUpAsync(string name, Family family, CancellationToken cancellation)
    {
        long started = Stopwatch.GetTimestamp();
        double Passed() => Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        try
        {
            // Windows offers no way to stop this question. After the time is up its answer is ignored.
            (int error, IReadOnlyList<IPAddress> addresses) = await Task.Factory.StartNew(() => ConnectionNative.LookUp(name, family == Family.V6), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
                .WaitAsync(LookupTime, cancellation).ConfigureAwait(false);
            bool isRight = name != ConnectionCheck.KnownName || addresses.Any(a => a.ToString() == ConnectionCheck.KnownAnswer);
            return new NameLookup(name, OutcomeOf(error, addresses.Count), Passed(), addresses.Count == 0 || isRight);
        }
        catch (TimeoutException)
        {
            return new NameLookup(name, LookupOutcome.NoAnswer, Passed());
        }
    }

    internal static LookupOutcome OutcomeOf(int error, int addresses)
    {
        const int timeout = 1460;
        const int serverFailure = 9002;
        const int nameError = 9003;
        const int noRecords = 9501;
        const int noServers = 9852;
        return error switch
        {
            0 when addresses > 0 => LookupOutcome.Answered,
            0 or nameError or noRecords => LookupOutcome.NoSuchName,
            noServers => LookupOutcome.NoServer,
            timeout => LookupOutcome.NoAnswer,
            >= 9001 and < 9100 or serverFailure => LookupOutcome.Refused,
            _ => LookupOutcome.NoAnswer,
        };
    }

    public async Task<PageAnswer> OpenPageAsync(Family family, bool throughProxy, CancellationToken cancellation)
    {
        var page = new Uri("http://" + ConnectionCheck.PageName(family) + ConnectionCheck.PagePath);
        string? proxy = null;
        if (throughProxy)
        {
            (bool isKnown, proxy) = await FindProxyAsync(page, cancellation).ConfigureAwait(false);
            if (!isKnown)
            {
                return new PageAnswer(PageOutcome.NoConnection);
            }
        }

        return await OpenAsync(page, family, proxy, PageTime, cancellation).ConfigureAwait(false);
    }

    /// <summary>The proxy that a browser would use for this page. Null when it would use none.</summary>
    private static async Task<(bool IsKnown, string? Proxy)> FindProxyAsync(Uri page, CancellationToken cancellation)
    {
        if (ConnectionNative.ReadProxy() is not { } setup)
        {
            return (false, null);
        }

        if (setup.Script is not { } script)
        {
            return (true, setup.Proxy is { } manual ? PlainProxy(manual) : null);
        }

        try
        {
            string? answer = await Task.Factory.StartNew(() => ConnectionNative.AskScript(script, page.AbsoluteUri), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
                .WaitAsync(LookupTime, cancellation).ConfigureAwait(false);
            return (answer is not null, answer is { Length: > 0 } ? PlainProxy(answer) : null);
        }
        catch (TimeoutException)
        {
            return (false, null);
        }
    }

    internal static async Task<PageAnswer> OpenAsync(Uri page, Family family, string? proxy, TimeSpan time, CancellationToken cancellation)
    {
        // No cookies, no account and no name of this program. Only the page itself is asked for.
        using var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = proxy is not null };
        if (proxy is null)
        {
            handler.ConnectCallback = async (context, stop) =>
            {
                IPAddress address = await FindAsync(context.DnsEndPoint.Host, family, stop).ConfigureAwait(false);
                return new NetworkStream(await ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), stop).ConfigureAwait(false), ownsSocket: true);
            };
        }
        else if (Uri.TryCreate("http://" + proxy, UriKind.Absolute, out Uri? place))
        {
            handler.Proxy = new WebProxy(place);
        }
        else
        {
            return new PageAnswer(PageOutcome.NoConnection);
        }

        using var client = new HttpClient(handler);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(time);
        try
        {
            using HttpResponseMessage answer = await client.GetAsync(page, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            int status = (int)answer.StatusCode;
            if (answer.StatusCode == HttpStatusCode.ProxyAuthenticationRequired && proxy is not null)
            {
                return new PageAnswer(PageOutcome.ProxyAsksWho, status);
            }

            byte[] start = new byte[ConnectionCheck.PageText.Length + 1];
            int read = await (await answer.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false)).ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, limit.Token).ConfigureAwait(false);
            bool isRight = answer.StatusCode == HttpStatusCode.OK && System.Text.Encoding.ASCII.GetString(start, 0, read) == ConnectionCheck.PageText;
            Uri? next = answer.Headers.Location is { } location ? new Uri(page, location) : null;
            return new PageAnswer(isRight ? PageOutcome.Right : PageOutcome.Other, status, next is { Host.Length: > 0 } && next.Host != page.Host ? next.IdnHost : null);
        }
        catch (OperationCanceledException)
        {
            cancellation.ThrowIfCancellationRequested();
            return new PageAnswer(PageOutcome.NoAnswer);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException)
        {
            bool noName = proxy is null && Cause(ex) is { SocketErrorCode: SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData or SocketError.NoRecovery };
            return new PageAnswer(noName ? PageOutcome.NoName : PageOutcome.NoConnection);
        }
    }

    private static SocketException? Cause(Exception? ex) => ex is null ? null : ex as SocketException ?? Cause(ex.InnerException);

    public async Task<double?> ConnectToPageAsync(Family family, CancellationToken cancellation)
    {
        try
        {
            // Looked up once, so that only the way there is measured.
            if (!_pages.TryGetValue(family, out IPAddress? address))
            {
                _pages[family] = address = await FindAsync(ConnectionCheck.PageName(family), family, cancellation).ConfigureAwait(false);
            }

            return await MeasureAsync(new IPEndPoint(address, 80), ConnectTime, cancellation).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            return null;
        }
    }

    public async Task<bool> ReachOutsideAsync(Family family, CancellationToken cancellation) =>
        await MeasureAsync(new IPEndPoint(IPAddress.Parse(family == Family.V4 ? ConnectionCheck.OutsideV4 : ConnectionCheck.OutsideV6), 443), ConnectTime, cancellation).ConfigureAwait(false) is not null;

    /// <summary>Connects, takes the time and closes the connection without sending anything over it.</summary>
    internal static async Task<double?> MeasureAsync(IPEndPoint place, TimeSpan time, CancellationToken cancellation)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(time);
        long started = Stopwatch.GetTimestamp();
        try
        {
            using Socket socket = await ConnectAsync(place, limit.Token).ConfigureAwait(false);
            return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        catch (SocketException)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            cancellation.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static async Task<IPAddress> FindAsync(string name, Family family, CancellationToken cancellation)
    {
        IPAddress[] addresses = await Dns.GetHostAddressesAsync(name, family == Family.V4 ? AddressFamily.InterNetwork : AddressFamily.InterNetworkV6, cancellation).ConfigureAwait(false);
        return addresses.Length > 0 ? addresses[0] : throw new SocketException((int)SocketError.HostNotFound);
    }

    private static async Task<Socket> ConnectAsync(IPEndPoint place, CancellationToken cancellation)
    {
        var socket = new Socket(place.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(place, cancellation).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public Traffic? ReadTraffic(string linkId)
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(a => Guid.TryParse(a.Id, out Guid id) && id.ToString("B") == linkId)?.GetIPStatistics() is { } counted
                ? new Traffic(counted.BytesReceived, counted.BytesSent)
                : null;
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }
}
