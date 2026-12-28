using SystemLens.Core.Connection;

namespace SystemLens.Core.Tests;

public class ConnectionTests
{
    private const string RouterAddress = "192.0.2.1";

    private static readonly NetworkLink Cable = new()
    {
        Id = "cable",
        Name = "Ethernet",
        Adapter = "Example Ethernet",
        Kind = LinkKind.Cable,
        IsUp = true,
        BitsPerSecond = 1_000_000_000,
        HasV4 = true,
        Routers = [RouterAddress],
        NameServers = [RouterAddress],
    };

    private static readonly NetworkLink WiFi = Cable with { Id = "wifi", Name = "Wi-Fi", Adapter = "Example Wi-Fi", Kind = LinkKind.WiFi, SignalBars = 4, BitsPerSecond = 600_000_000 };
    private static readonly NetworkLink Vpn = new() { Id = "vpn", Name = "Work VPN", Adapter = "Example VPN", Kind = LinkKind.Vpn, IsUp = true, HasV4 = true, NameServers = ["198.51.100.1"] };

    private static ConnectionFacts Facts(params NetworkLink[] links) => new()
    {
        Links = links,
        RouteV4 = links.FirstOrDefault(l => l.HasV4)?.Id,
        RouteV6 = links.FirstOrDefault(l => l.HasV6)?.Id,
        Windows = WindowsOpinion.Internet,
        Proxy = new ProxySetup(ProxyKind.Automatic),
    };

    /// <summary>A network where everything works until a test says otherwise. It writes down everybody it was sent to.</summary>
    private sealed class Net : IConnectionProbe
    {
        public Func<int, double?> Ping { get; init; } = _ => 2;
        public bool? RouterIsThere { get; init; } = true;
        public Func<int, NameLookup> Lookup { get; init; } = _ => new("", LookupOutcome.Answered, 12);
        public PageOutcome PageV4 { get; init; } = PageOutcome.Right;
        public PageOutcome PageV6 { get; init; } = PageOutcome.Right;
        public PageOutcome Proxied { get; init; } = PageOutcome.Right;
        public string? LedTo { get; init; }
        public Func<int, double?> Connect { get; init; } = _ => 15;
        public bool Outside { get; init; } = true;
        public Queue<Traffic>? Bytes { get; init; }

        public List<string> Asked { get; } = [];
        private int _pings;
        private int _lookups;
        private int _connects;

        public ConnectionFacts Read() => throw new NotSupportedException();

        public Task<double?> PingRouterAsync(string router, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Asked.Add(router);
            return Task.FromResult(Ping(_pings++));
        }

        public bool? IsInNetwork(string router, string linkId) => RouterIsThere;

        public Task<NameLookup> LookUpAsync(string name, Family family, CancellationToken cancellation)
        {
            Asked.Add("name " + name);
            return Task.FromResult(Lookup(_lookups++) with { Name = name });
        }

        public Task<PageAnswer> OpenPageAsync(Family family, bool throughProxy, CancellationToken cancellation)
        {
            Asked.Add(throughProxy ? "proxy" : ConnectionCheck.PageName(family));
            PageOutcome outcome = throughProxy ? Proxied : family == Family.V4 ? PageV4 : PageV6;
            return Task.FromResult(new PageAnswer(outcome, outcome == PageOutcome.Other ? 302 : 200, outcome == PageOutcome.Other ? LedTo : null));
        }

        public Task<double?> ConnectToPageAsync(Family family, CancellationToken cancellation)
        {
            Asked.Add(ConnectionCheck.PageName(family));
            return Task.FromResult(Connect(_connects++));
        }

        public Task<bool> ReachOutsideAsync(Family family, CancellationToken cancellation)
        {
            Asked.Add(family == Family.V4 ? ConnectionCheck.OutsideV4 : ConnectionCheck.OutsideV6);
            return Task.FromResult(Outside);
        }

        public Traffic? ReadTraffic(string linkId) => Bytes?.Dequeue();
    }

    private static readonly Func<int, NameLookup> NoNames = _ => new("", LookupOutcome.NoAnswer, 12_000);

    private static async Task<(ConnectionTest Test, ConnectionReport Report)> Run(ConnectionFacts facts, Net net)
    {
        ConnectionTest test = await ConnectionCheck.RunAsync(net, facts, null, TestContext.Current.CancellationToken, TimeSpan.Zero);

        // Whatever happens, only those who were named before the start are contacted.
        string named = string.Join(" ", ConnectionCheck.Contacts(facts).Select(c => c.Who + " " + c.What));
        Assert.All(net.Asked, who => Assert.Contains(who.Replace("name ", "", StringComparison.Ordinal), named, StringComparison.Ordinal));
        ConnectionReport report = ConnectionReport.Of(facts, test);
        Complete(report);
        return (test, report);
    }

    private static void Complete(ConnectionReport report)
    {
        Assert.Equal(["This PC", "Router", "Name lookup", "Internet"], report.Stations.Select(s => s.Name));
        Assert.All(report.Stations, s => Assert.NotEmpty(s.Detail));
        Assert.NotEmpty(report.Title);
        Assert.NotEmpty(report.Meaning);
        if (report.Verdict == ConnectionVerdict.NotTested)
        {
            return;
        }

        Assert.NotEmpty(report.Evidence);
        Assert.NotEmpty(report.Sure);
        Assert.NotEmpty(report.Limits);
        Assert.NotEmpty(report.Checks);
        Assert.Equal(report.IsProblem, report.Stations.Any(s => s.State is StationState.Stops or StationState.Slow));
    }

    private static StationState[] States(ConnectionReport report) => [.. report.Stations.Select(s => s.State)];

    [Fact]
    public async Task A_connection_that_works_is_no_problem_and_nobody_else_is_asked()
    {
        var net = new Net();
        (ConnectionTest test, ConnectionReport report) = await Run(Facts(Cable), net);
        Assert.Equal(ConnectionVerdict.NoProblem, report.Verdict);
        Assert.False(report.IsProblem);
        Assert.Empty(report.Actions);
        Assert.Empty(report.AlsoSeen);
        Assert.All(report.Stations, s => Assert.Equal(StationState.Works, s.State));
        Assert.Null(test.Outside);
        Assert.DoesNotContain(ConnectionCheck.OutsideV4, net.Asked);
        Assert.Equal(ConnectionCheck.Pings, test.Router.Asked);
        Assert.Equal(ConnectionCheck.Lookups, test.Lookups.Count);
    }

    [Fact]
    public void Nothing_is_judged_before_a_test_except_what_Windows_reports()
    {
        ConnectionReport report = ConnectionReport.Of(Facts(Cable), null);
        Complete(report);
        Assert.Equal(ConnectionVerdict.NotTested, report.Verdict);
        Assert.Equal([StationState.Works, StationState.NotTested, StationState.NotTested, StationState.NotTested], States(report));
    }

    [Fact]
    public void Without_an_adapter_it_leads_to_the_devices()
    {
        ConnectionFacts facts = Facts();
        ConnectionReport report = ConnectionReport.Of(facts, null);
        Complete(report);
        Assert.False(ConnectionCheck.CanTest(facts));
        Assert.Equal(ConnectionVerdict.NoNetwork, report.Verdict);
        Assert.Contains("no network adapter", report.Title, StringComparison.Ordinal);
        Assert.Equal("maintenance", report.Actions[0].Destination);
    }

    [Fact]
    public void An_adapter_that_is_not_connected_an_address_that_is_missing_and_a_way_that_is_missing_are_told_apart()
    {
        ConnectionReport down = ConnectionReport.Of(Facts(Cable with { IsUp = false, HasV4 = false }, WiFi with { IsUp = false, HasV4 = false }), null);
        ConnectionReport noAddress = ConnectionReport.Of(Facts(Cable with { HasV4 = false, Routers = [] }), null);
        ConnectionReport noWay = ConnectionReport.Of(Facts(Cable with { Routers = [] }) with { RouteV4 = null }, null);
        Assert.All([down, noAddress, noWay], Complete);
        Assert.Equal([ConnectionVerdict.NoNetwork, ConnectionVerdict.NoAddress, ConnectionVerdict.NoWayOut], [down.Verdict, noAddress.Verdict, noWay.Verdict]);
        Assert.Contains("a cable connection and Wi-Fi", down.Evidence[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_could_not_be_read_is_not_taken_for_missing()
    {
        var facts = new ConnectionFacts { Links = null };
        ConnectionReport before = ConnectionReport.Of(facts, null);
        Assert.Equal(ConnectionVerdict.NotTested, before.Verdict);
        Assert.Contains("did not let", before.Title, StringComparison.Ordinal);
        Assert.Contains(before.AlsoSeen, s => s.Contains("could not be read", StringComparison.Ordinal));
        Assert.True(ConnectionCheck.CanTest(facts));
        Assert.Equal(ConnectionVerdict.NoProblem, (await Run(facts, new Net())).Report.Verdict);
    }

    [Theory]
    [InlineData(false, "Likely")]
    [InlineData(null, "Not certain")]
    public async Task A_router_that_nobody_finds_is_where_it_stops(bool? isThere, string sure)
    {
        var net = new Net { Ping = _ => null, RouterIsThere = isThere, Lookup = NoNames, PageV4 = PageOutcome.NoName, Outside = false };
        (ConnectionTest test, ConnectionReport report) = await Run(Facts(WiFi), net);
        Assert.Equal(ConnectionVerdict.Router, report.Verdict);
        Assert.StartsWith(sure, report.Sure, StringComparison.Ordinal);
        Assert.Equal(StationState.Stops, report.Stations[1].State);
        Assert.Equal(4, test.Router.Asked);
        Assert.Equal(2, test.Lookups.Count);
    }

    [Fact]
    public async Task A_router_that_ignores_pings_is_normal()
    {
        ConnectionReport report = (await Run(Facts(Cable), new Net { Ping = _ => null })).Report;
        Assert.Equal(ConnectionVerdict.NoProblem, report.Verdict);
        Assert.Equal(StationState.Works, report.Stations[1].State);
        Assert.Contains(report.Evidence, e => e.Contains("Many routers are set up like that", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(2.0, true)]
    [InlineData(null, true)]
    public async Task A_router_that_is_there_puts_the_fault_behind_it(double? ping, bool isThere)
    {
        var net = new Net { Ping = _ => ping, RouterIsThere = isThere, Lookup = NoNames, PageV4 = PageOutcome.NoName, Outside = false };
        ConnectionReport report = (await Run(Facts(Cable), net)).Report;
        Assert.Equal(ConnectionVerdict.BehindRouter, report.Verdict);
        Assert.Equal([StationState.Works, StationState.Works, StationState.Stops, StationState.Stops], States(report));
    }

    [Fact]
    public async Task Names_that_still_work_do_not_prove_that_the_internet_does()
    {
        var net = new Net { PageV4 = PageOutcome.NoAnswer, Outside = false };
        ConnectionReport report = (await Run(Facts(Cable), net)).Report;
        Assert.Equal(ConnectionVerdict.BehindRouter, report.Verdict);
        Assert.Contains("from memory", report.Sure, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LookupOutcome.NoAnswer)]
    [InlineData(LookupOutcome.Refused)]
    [InlineData(LookupOutcome.NoSuchName)]
    [InlineData(LookupOutcome.NoServer)]
    public async Task Name_lookup_can_fail_while_the_internet_works(LookupOutcome outcome)
    {
        var net = new Net { Lookup = _ => new("", outcome, 1), PageV4 = PageOutcome.NoName };
        (ConnectionTest test, ConnectionReport report) = await Run(Facts(Cable), net);
        Assert.True(test.Outside);
        Assert.Equal(ConnectionVerdict.Names, report.Verdict);
        Assert.Equal([StationState.Works, StationState.Works, StationState.Stops, StationState.Works], States(report));
        Assert.Contains(report.Checks, c => c.Contains("https://1.1.1.1", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("login.hotel.example", WindowsOpinion.Unknown, "Likely")]
    [InlineData(null, WindowsOpinion.Limited, "Likely")]
    [InlineData(null, WindowsOpinion.Unknown, "Possible")]
    public async Task A_hotel_that_wants_a_sign_in_is_recognised(string? ledTo, WindowsOpinion opinion, string sure)
    {
        var net = new Net { PageV4 = PageOutcome.Other, LedTo = ledTo };
        ConnectionReport report = (await Run(Facts(WiFi) with { Windows = opinion }, net)).Report;
        Assert.Equal(ConnectionVerdict.SignIn, report.Verdict);
        Assert.StartsWith(sure, report.Sure, StringComparison.Ordinal);
        Assert.Equal(ConnectionReport.SignIn, report.Actions[0].Destination);
        Assert.Equal(ledTo is not null, report.Evidence.Any(e => e.Contains("login.hotel.example", StringComparison.Ordinal)));
        Assert.DoesNotContain(ConnectionCheck.OutsideV4, net.Asked);
    }

    [Fact]
    public async Task A_proxy_that_fails_while_the_direct_way_works_is_found()
    {
        ConnectionFacts facts = Facts(Cable) with { Proxy = new ProxySetup(ProxyKind.Manual, "proxy.example:8080") };
        ConnectionReport report = (await Run(facts, new Net { Proxied = PageOutcome.NoConnection })).Report;
        Assert.Equal(ConnectionVerdict.Proxy, report.Verdict);
        Assert.Contains("proxy.example:8080", report.Meaning, StringComparison.Ordinal);
        Assert.Equal("ms-settings:network-proxy", report.Actions[0].Destination);
        Assert.StartsWith("Likely", report.Sure, StringComparison.Ordinal);

        ConnectionFacts skipped = facts with { Proxy = facts.Proxy! with { SkipsTestPage = true } };
        Assert.StartsWith("Possible", (await Run(skipped, new Net { Proxied = PageOutcome.NoConnection })).Report.Sure, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PageOutcome.Right)]
    [InlineData(PageOutcome.NoConnection)]
    public async Task A_proxy_that_asks_who_is_there_is_no_fault_and_no_hotel(PageOutcome direct)
    {
        ConnectionFacts facts = Facts(Cable) with { Proxy = new ProxySetup(ProxyKind.Manual, "proxy.example:8080") };
        var net = new Net { Proxied = PageOutcome.ProxyAsksWho, PageV4 = direct };
        ConnectionReport report = (await Run(facts, net)).Report;
        Assert.Equal(ConnectionVerdict.ProxyAsksWho, report.Verdict);
        Assert.False(report.IsProblem);
        Assert.DoesNotContain(ConnectionCheck.OutsideV4, net.Asked);
    }

    [Fact]
    public async Task A_proxy_that_fails_together_with_the_direct_way_is_named_too()
    {
        ConnectionFacts facts = Facts(Cable) with { Proxy = new ProxySetup(ProxyKind.Manual, "proxy.example:8080") };
        ConnectionReport report = (await Run(facts, new Net { Proxied = PageOutcome.NoConnection, PageV4 = PageOutcome.NoConnection, Outside = false })).Report;
        Assert.Equal(ConnectionVerdict.BehindRouter, report.Verdict);
        Assert.Contains(report.Actions, a => a.Destination == "ms-settings:network-proxy");
    }

    [Fact]
    public async Task A_proxy_that_is_the_only_way_out_is_no_problem()
    {
        ConnectionFacts facts = Facts(Cable) with { Proxy = new ProxySetup(ProxyKind.Script, "config.example") };
        var net = new Net { Lookup = NoNames, PageV4 = PageOutcome.NoName, Outside = false };
        ConnectionReport report = (await Run(facts, net)).Report;
        Assert.Equal(ConnectionVerdict.NoProblem, report.Verdict);
        Assert.DoesNotContain(ConnectionCheck.OutsideV4, net.Asked);
        Assert.Contains(report.AlsoSeen, s => s.Contains("config.example", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_VPN_is_named_and_the_router_below_it_is_still_tested()
    {
        ConnectionFacts facts = Facts(Vpn, WiFi);
        Assert.Equal(RouterAddress, facts.Router);
        var net = new Net { Lookup = NoNames, PageV4 = PageOutcome.NoName, Outside = false };
        ConnectionReport report = (await Run(facts, net)).Report;
        Assert.Equal(ConnectionVerdict.BehindRouter, report.Verdict);
        Assert.Contains("VPN", report.Title, StringComparison.Ordinal);
        Assert.Equal("ms-settings:network-vpn", report.Actions[0].Destination);
        Assert.Contains(RouterAddress, net.Asked);
        Assert.Contains((await Run(facts, new Net())).Report.AlsoSeen, s => s.StartsWith("A VPN is on, and everything", StringComparison.Ordinal));
        Assert.Contains((await Run(Facts(WiFi, Vpn), new Net())).Report.AlsoSeen, s => s.Contains("does not lead through it", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_VPN_without_a_visible_router_is_not_blamed_on_a_router()
    {
        var net = new Net { Lookup = NoNames, PageV4 = PageOutcome.NoName, Outside = false };
        (ConnectionTest test, ConnectionReport report) = await Run(Facts(Vpn), net);
        Assert.Equal(0, test.Router.Asked);
        Assert.Equal(ConnectionVerdict.BehindRouter, report.Verdict);
    }

    [Fact]
    public async Task Only_IPv6_works_and_uses_only_IPv6()
    {
        ConnectionFacts facts = Facts(Cable with { HasV4 = false, HasV6 = true, Routers = ["fe80::1"] });
        Assert.Equal([Family.V6], facts.Families);
        var works = new Net();
        Assert.Equal(ConnectionVerdict.NoProblem, (await Run(facts, works)).Report.Verdict);
        Assert.DoesNotContain(ConnectionCheck.PageV4, works.Asked);
        Assert.DoesNotContain("name " + ConnectionCheck.KnownName, works.Asked);
        var fails = new Net { Lookup = NoNames, PageV6 = PageOutcome.NoName };
        Assert.Equal(ConnectionVerdict.Names, (await Run(facts, fails)).Report.Verdict);
        Assert.Contains(ConnectionCheck.OutsideV6, fails.Asked);
        Assert.DoesNotContain(ConnectionCheck.OutsideV4, fails.Asked);
    }

    [Fact]
    public async Task With_both_kinds_of_address_the_one_that_fails_is_named()
    {
        ConnectionFacts facts = Facts(Cable with { HasV6 = true });
        ConnectionReport old = (await Run(facts, new Net { PageV4 = PageOutcome.NoConnection, Outside = false })).Report;
        Assert.Equal(ConnectionVerdict.OldAddressesOnly, old.Verdict);
        ConnectionReport recent = (await Run(facts, new Net { PageV6 = PageOutcome.NoConnection })).Report;
        Assert.Equal(ConnectionVerdict.NoProblem, recent.Verdict);
        Assert.Contains(recent.AlsoSeen, s => s.Contains("IPv6", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_test_page_that_alone_is_missing_is_no_problem()
    {
        ConnectionReport report = (await Run(Facts(Cable), new Net { PageV4 = PageOutcome.NoAnswer })).Report;
        Assert.Equal(ConnectionVerdict.PageOnly, report.Verdict);
        Assert.False(report.IsProblem);
    }

    [Fact]
    public async Task Of_several_connections_the_one_in_use_is_named()
    {
        ConnectionReport report = (await Run(Facts(Cable, WiFi), new Net())).Report;
        Assert.Equal("Ethernet", report.Stations[0].Detail);
        Assert.Contains("Wi-Fi is connected too. Windows uses Ethernet.", report.AlsoSeen);
    }

    [Fact]
    public async Task A_router_that_is_slow_to_answer_pings_alone_is_not_slow()
    {
        Assert.Equal(ConnectionVerdict.NoProblem, (await Run(Facts(WiFi), new Net { Ping = _ => 90 })).Report.Verdict);
        Assert.Equal(ConnectionVerdict.NoProblem, (await Run(Facts(WiFi), new Net { Ping = i => i % 2 == 0 ? null : 2 })).Report.Verdict);
    }

    [Fact]
    public async Task Late_pings_are_no_problem_while_connections_are_quick()
    {
        Assert.Equal(ConnectionVerdict.NoProblem, (await Run(Facts(WiFi), new Net { Ping = _ => 35, Connect = _ => 45 })).Report.Verdict);
        // A far away test page with a router that answers some pings late.
        Assert.Equal(ConnectionVerdict.NoProblem, (await Run(Facts(WiFi), new Net { Ping = i => i % 3 == 0 ? 120 : 3, Connect = _ => 130 })).Report.Verdict);
    }

    [Fact]
    public async Task A_long_way_behind_a_late_router_is_not_blamed_on_the_router()
    {
        ConnectionReport report = (await Run(Facts(WiFi), new Net { Ping = _ => 40, Connect = _ => 600 })).Report;
        Assert.Equal(ConnectionVerdict.SlowBehindRouter, report.Verdict);
        Assert.DoesNotContain("quick", report.Meaning + report.Sure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sign_in_page_that_catches_only_the_older_addresses_is_still_seen()
    {
        ConnectionReport report = (await Run(Facts(WiFi with { HasV6 = true }), new Net { PageV4 = PageOutcome.Other, LedTo = "login.example" })).Report;
        Assert.Equal(ConnectionVerdict.SignIn, report.Verdict);
    }

    [Fact]
    public void Name_servers_of_every_connection_are_named()
    {
        Contact names = ConnectionCheck.Contacts(Facts(Vpn, WiFi))[1];
        Assert.Contains("198.51.100.1 or 192.0.2.1", names.Who, StringComparison.Ordinal);
        Assert.Contains("the address of this PC", names.Sees, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Slow_Wi_Fi_shows_in_the_router_and_in_what_goes_through_it()
    {
        ConnectionFacts facts = Facts(WiFi with { SignalBars = 1 });
        ConnectionReport late = (await Run(facts, new Net { Ping = _ => 90, Connect = _ => 110 })).Report;
        ConnectionReport lost = (await Run(facts, new Net { Ping = i => i % 4 == 0 ? null : 3, Connect = i => i == 3 ? 1_020 : 20 })).Report;
        ConnectionReport unsteady = (await Run(facts, new Net { Ping = i => i % 3 == 0 ? 200 : 3, Connect = i => i % 3 == 0 ? 220 : 20 })).Report;
        Assert.All([late, lost, unsteady], r => Assert.Equal(ConnectionVerdict.SlowToRouter, r.Verdict));
        Assert.Contains("Wi-Fi", late.Title, StringComparison.Ordinal);
        Assert.Contains("The signal is weak, 1 of 5 bars.", late.Evidence);
        Assert.Equal([StationState.Works, StationState.Slow, StationState.Works, StationState.Works], States(late));
    }

    [Fact]
    public async Task Delay_behind_the_router_is_not_blamed_on_the_Wi_Fi()
    {
        ConnectionReport report = (await Run(Facts(WiFi), new Net { Connect = _ => 400 })).Report;
        Assert.Equal(ConnectionVerdict.SlowBehindRouter, report.Verdict);
        Assert.Equal(StationState.Slow, report.Stations[3].State);
        Assert.Equal(ConnectionVerdict.SlowBehindRouter, (await Run(Facts(WiFi), new Net { Connect = i => i < 2 ? null : 20 })).Report.Verdict);
        Assert.Equal(ConnectionVerdict.NoProblem, (await Run(Facts(WiFi), new Net { Connect = i => i < 1 ? null : 20 })).Report.Verdict);
    }

    [Fact]
    public async Task Slow_names_are_told_apart_from_a_slow_connection()
    {
        Assert.Equal(ConnectionVerdict.SlowNames, (await Run(Facts(Cable), new Net { Lookup = _ => new("", LookupOutcome.Answered, 900) })).Report.Verdict);
        ConnectionReport unreliable = (await Run(Facts(Cable), new Net { Lookup = i => new("", i % 2 == 1 ? LookupOutcome.NoAnswer : LookupOutcome.Answered, 10) })).Report;
        Assert.Equal(ConnectionVerdict.SlowNames, unreliable.Verdict);
        Assert.Contains("2 of 5 failed", unreliable.Stations[2].Detail, StringComparison.Ordinal);
        Assert.Equal(ConnectionVerdict.NoProblem, (await Run(Facts(Cable), new Net { Lookup = i => new("", LookupOutcome.Answered, i == 0 ? 2_000 : 10) })).Report.Verdict);
    }

    [Fact]
    public void What_this_PC_itself_used_is_named_as_a_possible_reason()
    {
        var test = new ConnectionTest
        {
            Router = new([.. Enumerable.Repeat<double?>(4, 20)]),
            RouterIsThere = true,
            PageV4 = new(PageOutcome.Right, 200),
            Lookups = [new(ConnectionCheck.PageV4, LookupOutcome.Answered, 10)],
            Connects = new([.. Enumerable.Repeat<double?>(300, 10)]),
            Meanwhile = new(6_000_000, 10_000),
        };
        ConnectionReport slow = ConnectionReport.Of(Facts(Cable), test);
        Assert.Contains(slow.Evidence, e => e.Contains("This PC itself", StringComparison.Ordinal));
        Assert.Equal("activity", slow.Actions[0].Destination);
        ConnectionReport fine = ConnectionReport.Of(Facts(Cable), test with { Connects = new([.. Enumerable.Repeat<double?>(20, 10)]) });
        Assert.Equal(ConnectionVerdict.NoProblem, fine.Verdict);
        Assert.Contains(fine.AlsoSeen, e => e.Contains("This PC itself", StringComparison.Ordinal));
    }

    [Fact]
    public void An_old_cable_and_a_changed_answer_are_mentioned_without_alarm()
    {
        ConnectionFacts facts = Facts(Cable with { BitsPerSecond = 100_000_000 });
        Assert.Contains(ConnectionReport.Of(facts, null).AlsoSeen, s => s.Contains("100 Mbit/s", StringComparison.Ordinal));
        var test = new ConnectionTest { PageV4 = new(PageOutcome.Right), RouterIsThere = true, Lookups = [new(ConnectionCheck.KnownName, LookupOutcome.Answered, 9, IsRight: false)] };
        ConnectionReport report = ConnectionReport.Of(facts, test);
        Assert.Equal(ConnectionVerdict.NoProblem, report.Verdict);
        Assert.Contains(report.Evidence, e => e.Contains("another address", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Each_step_is_reported_and_a_cancelled_test_asks_nobody_else()
    {
        var steps = new List<TestStep>();
        await ConnectionCheck.RunAsync(new Net { Lookup = NoNames, PageV4 = PageOutcome.NoName }, Facts(Cable), new Now(t => steps.Add(t.Step)), TestContext.Current.CancellationToken, TimeSpan.Zero);
        Assert.Equal([TestStep.Router, TestStep.Names, TestStep.Internet, TestStep.Outside, TestStep.Done], steps.Distinct());

        using var stop = new CancellationTokenSource();
        var net = new Net { Ping = i => { if (i == 2) { stop.Cancel(); } return 1; } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ConnectionCheck.RunAsync(net, Facts(Cable), null, stop.Token, TimeSpan.Zero));
        Assert.Equal(3, net.Asked.Count);
    }

    /// <summary>Progress of .NET reports later and from another thread, which has no order.</summary>
    private sealed class Now(Action<ConnectionTest> seen) : IProgress<ConnectionTest>
    {
        public void Report(ConnectionTest value) => seen(value);
    }

    [Fact]
    public void The_places_contacted_are_named_with_what_they_see()
    {
        IReadOnlyList<Contact> contacts = ConnectionCheck.Contacts(Facts(Cable));
        Assert.Equal(4, contacts.Count);
        Assert.All(contacts, c => Assert.NotEmpty(c.Sees));
        Assert.Contains(RouterAddress, contacts[0].Who, StringComparison.Ordinal);
        Assert.StartsWith("Only if a step fails", contacts[^1].Who, StringComparison.Ordinal);
        Assert.Contains(ConnectionCheck.Contacts(Facts(Cable) with { Proxy = new ProxySetup(ProxyKind.Manual, "proxy.example:8080") }), c => c.Who.Contains("proxy.example:8080", StringComparison.Ordinal));
    }

    [Fact]
    public void Times_count_what_was_lost()
    {
        var times = new Times([5, null, 1, 3, 100]);
        Assert.Equal((5, 1, 4), (times.Asked, times.Lost, times.Answered));
        Assert.Equal(5, times.Median);
        Assert.Equal(100, times.MostWithin);
        Assert.Null(Times.None.Median);
    }
}
