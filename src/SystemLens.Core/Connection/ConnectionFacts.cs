namespace SystemLens.Core.Connection;

/// <summary>Virtual is a network adapter made by software that is not clearly a VPN, for example for virtual machines.</summary>
public enum LinkKind { Cable, WiFi, Mobile, Vpn, Virtual, Other }

/// <summary>The two kinds of internet address. A connection can have one of them or both.</summary>
public enum Family { V4, V6 }

/// <summary>One network adapter, as Windows describes it.</summary>
public sealed record NetworkLink
{
    /// <summary>What Windows calls it internally. Not shown.</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Adapter { get; init; }
    public required LinkKind Kind { get; init; }
    public required bool IsUp { get; init; }
    public long? BitsPerSecond { get; init; }

    /// <summary>0 to 5, for Wi-Fi and mobile networks.</summary>
    public int? SignalBars { get; init; }

    /// <summary>An address that leads further than this one network. One that Windows made up for lack of an answer does not count.</summary>
    public bool HasV4 { get; init; }
    public bool HasV6 { get; init; }
    public IReadOnlyList<string> Routers { get; init; } = [];
    public IReadOnlyList<string> NameServers { get; init; } = [];
}

/// <summary>What Windows itself thinks of the connection. Microsoft calls it a hint.</summary>
public enum WindowsOpinion { Unknown, None, OnlyLocal, Limited, Internet }

public enum ProxyKind { None, Automatic, Script, Manual }

/// <param name="Place">The computer that is the proxy, or the one that says which to use. Null when Windows looks for one by itself.</param>
public sealed record ProxySetup(ProxyKind Kind, string? Place = null)
{
    /// <summary>Someone or something chose a proxy. "Automatic" is how Windows is delivered, and normally finds none.</summary>
    public bool IsChosen => Kind is ProxyKind.Script or ProxyKind.Manual;

    /// <summary>Windows goes around the proxy for the test page. The test still goes through it, because other websites depend on it.</summary>
    public bool SkipsTestPage { get; init; }
}

/// <summary>How this PC is connected. All of it is read from Windows, without sending anything.</summary>
public sealed record ConnectionFacts
{
    /// <summary>Null when Windows did not let them be read, which is not the same as none.</summary>
    public required IReadOnlyList<NetworkLink>? Links { get; init; }

    /// <summary>The adapter that leads to the internet for each kind of address, or null when none does.</summary>
    public string? RouteV4 { get; init; }
    public string? RouteV6 { get; init; }
    public WindowsOpinion Windows { get; init; }

    /// <summary>Null when it could not be read.</summary>
    public ProxySetup? Proxy { get; init; }

    /// <summary>The adapter that everything goes through.</summary>
    public NetworkLink? Way => Find(RouteV4) ?? Find(RouteV6);

    /// <summary>The adapter that really leaves the PC. Below a VPN, that is the Wi-Fi or cable it runs over.</summary>
    public NetworkLink? Near => Way is { Kind: LinkKind.Vpn } ? Up.FirstOrDefault(l => l.Kind != LinkKind.Vpn && l.Routers.Count > 0) : Way;

    public string? Router => Near is { Routers: [var first, ..] } ? first : null;

    public bool GoesThroughVpn => Way?.Kind == LinkKind.Vpn;

    public IEnumerable<NetworkLink> Up => (Links ?? []).Where(l => l.IsUp);

    /// <summary>The kinds of address that lead out. Both when Windows did not say.</summary>
    public IReadOnlyList<Family> Families => Links is null ? [Family.V4, Family.V6]
        : [.. new[] { (Family.V4, Find(RouteV4)?.HasV4), (Family.V6, Find(RouteV6)?.HasV6) }.Where(f => f.Item2 == true).Select(f => f.Item1)];

    private NetworkLink? Find(string? id) => id is null ? null : Up.FirstOrDefault(l => l.Id == id);
}
