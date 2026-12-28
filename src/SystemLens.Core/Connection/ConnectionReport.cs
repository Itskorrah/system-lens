using System.Globalization;
using SystemLens.Core.Diagnostics;
using SystemLens.Core.Formatting;

namespace SystemLens.Core.Connection;

public enum StationState
{
    NotTested,
    Works,
    Slow,
    Stops,
    /// <summary>It was asked, and the answer does not settle it.</summary>
    Unclear,
}

/// <summary>One stop on the way from this PC to the internet.</summary>
public sealed record Station(string Name, StationState State, string Detail);

public enum ConnectionVerdict
{
    NotTested,
    NoProblem,
    NoNetwork,
    NoAddress,
    NoWayOut,
    Router,
    Names,
    SignIn,
    Proxy,
    ProxyAsksWho,
    OldAddressesOnly,
    BehindRouter,
    PageOnly,
    SlowToRouter,
    SlowBehindRouter,
    SlowNames,
}

/// <summary>
/// Says where a connection stops or slows down, with the evidence, how sure that is and how to check it. It is worked out
/// from the readings alone, so any case can be tested without a network.
/// </summary>
public sealed record ConnectionReport
{
    /// <summary>A destination that opens the sign-in page of the network in the browser.</summary>
    public const string SignIn = "sign-in";

    // What counts as slow. A wired router answers within 1 ms and one over good Wi-Fi within 10.
    public const double SlowRouter = 30;
    public const double UnsteadyRouter = 100;
    /// <summary>Below this nobody notices a delay, even if the router is late with its pings.</summary>
    public const double Noticeable = 80;
    public const int ManyLost = 4;
    public const double SlowBehind = 150;
    /// <summary>Windows asks again after a second, so such a connection lost its first question.</summary>
    public const double AskedAgain = 900;
    public const double SlowLookup = 300;
    private const double BusyReceiving = 1_000_000;
    private const double BusySending = 250_000;
    private const long SlowCable = 100_000_000;
    private const int WeakSignal = 2;

    private static readonly FindingAction NetworkSettings = new("Open network settings", "ms-settings:network-status");
    private static readonly FindingAction ProxySettings = new("Open proxy settings", "ms-settings:network-proxy");
    private static readonly FindingAction VpnSettings = new("Open VPN settings", "ms-settings:network-vpn");
    private static readonly FindingAction Devices = new("See the state of your devices", "maintenance");
    private static readonly FindingAction Activity = new("See what uses the network", "activity");
    private static readonly FindingAction Changes = new("See what changed", "changes");

    public required ConnectionVerdict Verdict { get; init; }
    public required string Title { get; init; }
    public required string Meaning { get; init; }
    public required IReadOnlyList<Station> Stations { get; init; }
    public IReadOnlyList<string> Evidence { get; init; } = [];

    /// <summary>How sure the answer is. Empty when there is nothing to be sure about.</summary>
    public string Sure { get; init; } = "";
    public string Limits { get; init; } = "";
    public IReadOnlyList<string> Checks { get; init; } = [];
    public IReadOnlyList<FindingAction> Actions { get; init; } = [];

    /// <summary>Not a problem, but good to know for someone who looks at a connection.</summary>
    public IReadOnlyList<string> AlsoSeen { get; init; } = [];

    public bool IsProblem => Verdict is not (ConnectionVerdict.NotTested or ConnectionVerdict.NoProblem or ConnectionVerdict.PageOnly or ConnectionVerdict.ProxyAsksWho);

    /// <param name="test">Null before a test. Then only what Windows says without one is judged.</param>
    public static ConnectionReport Of(ConnectionFacts facts, ConnectionTest? test)
    {
        ConnectionReport report = Unconnected(facts) ?? (test is null ? BeforeTest(facts) : AfterTest(facts, test));
        return report with { AlsoSeen = Seen(facts, test, report.Verdict) };
    }

    /// <summary>What can be told without sending anything, because there is no way out to begin with.</summary>
    private static ConnectionReport? Unconnected(ConnectionFacts facts)
    {
        if (facts.Links is not { } links || facts.Families.Count > 0)
        {
            return null;
        }

        IReadOnlyList<Station> Stop(string detail) => [new("This PC", StationState.Stops, detail), .. Untested("Router", "Name lookup", "Internet")];
        NetworkLink[] real = [.. links.Where(l => l.Kind is LinkKind.Cable or LinkKind.WiFi or LinkKind.Mobile)];
        NetworkLink? up = facts.Up.FirstOrDefault(l => l.Kind is not (LinkKind.Vpn or LinkKind.Virtual));
        if (up is null)
        {
            string[] kinds = [.. real.Select(l => Kind(l.Kind)).Distinct()];
            return new ConnectionReport
            {
                Verdict = ConnectionVerdict.NoNetwork,
                Title = real.Length == 0 ? "Windows finds no network adapter" : "This PC is not connected to a network",
                Meaning = real.Length == 0
                    ? "Without an adapter there is no Wi-Fi and no cable connection. It may be turned off, missing its driver or unplugged."
                    : "The connection stops at this PC, before it reaches the router.",
                Stations = Stop(real.Length == 0 ? "No network adapter" : "Not connected"),
                Evidence = [real.Length == 0 ? "Windows lists no adapter for Wi-Fi, cable or mobile networks." : $"Windows lists {string.Join(" and ", kinds)}, and none of it is connected."],
                Sure = "Certain. Windows reports this directly.",
                Limits = real.Length == 0 ? "It does not say why. An adapter that is turned off in the firmware of the PC or broken looks the same from here."
                    : "It does not say why. A pulled cable, flight mode and a router that is off look the same from here.",
                Checks = real.Length == 0
                    ? ["Look at Maintenance, Drivers. A network adapter with a problem or one that is turned off shows there.", "A USB adapter can be unplugged and plugged in again."]
                    : [.. Hints(real)],
                Actions = real.Length == 0 ? [Devices, NetworkSettings] : [NetworkSettings, Devices],
            };
        }

        if (!up.HasV4 && !up.HasV6)
        {
            return new ConnectionReport
            {
                Verdict = ConnectionVerdict.NoAddress,
                Title = "This PC did not get an address from the router",
                Meaning = $"{up.Name} is connected, but the router has not given this PC an address. Without one, nothing gets further than this network.",
                Stations = Stop("Connected, without an address"),
                Evidence = [$"{up.Name} is up, and Windows reports no address that leads out of this network."],
                Sure = "Certain that the address is missing. Why it is missing cannot be seen from here.",
                Limits = "Right after connecting this is normal for up to a minute.",
                Checks = ["Turn the connection off and on again, and wait a minute.", "See if another device gets online on the same network. If it does not either, restart the router.", "If someone typed in the address of this PC by hand, set it back to automatic."],
                Actions = [NetworkSettings],
            };
        }

        return new ConnectionReport
        {
            Verdict = ConnectionVerdict.NoWayOut,
            Title = "Windows knows no way from this network to the internet",
            Meaning = $"{up.Name} is connected and has an address, but no router is set that leads further.",
            Stations = [new("This PC", StationState.Works, up.Name), new("Router", StationState.Stops, "None is set"), .. Untested("Name lookup", "Internet")],
            Evidence = [$"{up.Name} has an address, and Windows has no route to the internet."],
            Sure = "Certain. Windows reports this directly.",
            Limits = "Some networks are like this on purpose, for example a cable between two PCs.",
            Checks = ["If someone typed in the address of this PC by hand, look whether a gateway is set too, or set it back to automatic.", "If you use a VPN, end it and connect to the network again."],
            Actions = [NetworkSettings],
        };
    }

    private static ConnectionReport BeforeTest(ConnectionFacts facts) => new()
    {
        Verdict = ConnectionVerdict.NotTested,
        Title = facts.Way is null ? "Windows did not let SystemLens read the connection"
            : $"Connected through {Through(facts)}",
        Meaning = (facts.Windows switch
        {
            WindowsOpinion.Internet => "Windows says that the internet works. That is a hint and no test.",
            WindowsOpinion.Limited => "Windows says that internet access is limited. Often a network then wants you to sign in first.",
            WindowsOpinion.OnlyLocal or WindowsOpinion.None => "Windows says that there is no internet.",
            _ => "Windows does not say whether the internet works.",
        }) + " A test shows how far the connection really gets.",
        Stations = [new("This PC", facts.Way is null ? StationState.Unclear : StationState.Works, facts.Way?.Name ?? "Not readable"), .. Untested("Router", "Name lookup", "Internet")],
    };

    private static ConnectionReport AfterTest(ConnectionFacts facts, ConnectionTest test)
    {
        PageAnswer?[] direct = [.. facts.Families.Select(test.Page)];
        bool opensDirectly = direct.Any(p => p?.Outcome == PageOutcome.Right);
        bool opensThroughProxy = test.PageThroughProxy?.Outcome == PageOutcome.Right;
        bool isCaught = test.PageV4?.Outcome == PageOutcome.Other; // Many sign-in pages do not care about IPv6.
        bool hasNames = test.Lookups.Any(l => l.Outcome == LookupOutcome.Answered);
        bool usesProxy = facts.Proxy?.IsChosen == true;

        if (usesProxy ? opensThroughProxy : opensDirectly && !isCaught)
        {
            return !usesProxy && test.PageV4 is { Outcome: not PageOutcome.Right } && test.Outside == false ? OldAddressesFail(facts, test)
                : Slow(facts, test) ?? Fine(facts, test);
        }

        if (test.PageThroughProxy?.Outcome == PageOutcome.ProxyAsksWho)
        {
            return ProxyAsks(facts, test);
        }

        if (usesProxy && opensDirectly && !isCaught)
        {
            return ProxyFails(facts, test);
        }

        if (direct.Append(test.PageThroughProxy).FirstOrDefault(p => p?.Outcome == PageOutcome.Other) is { } other)
        {
            return SomethingElse(facts, test, other);
        }

        if (test.Outside == true)
        {
            return hasNames ? PageMissing(facts, test) : NamesFail(facts, test);
        }

        return hasNames || test.Router.Answered > 0 || test.RouterIsThere == true || facts.Router is null ? Behind(facts, test, hasNames) : RouterFails(facts, test);
    }

    private static ConnectionReport Fine(ConnectionFacts facts, ConnectionTest test) => new()
    {
        Verdict = ConnectionVerdict.NoProblem,
        Title = "No problem found",
        Meaning = "The connection got all the way to the internet, and nothing on the way was unusually slow.",
        Stations = Path(facts, test, NameState(test, facts), StationState.Works),
        Evidence = [.. Measured(facts, test)],
        Sure = "Measured just now. A fault that comes and goes can be missed.",
        Limits = "This does not measure how fast a download is, and it says nothing about one certain website, app or game server.",
        Checks = ["If something is slow anyway, test again while it is slow.", "If only one website or app fails, the fault is most likely there. Try it on another device."],
    };

    private static ConnectionReport RouterFails(ConnectionFacts facts, ConnectionTest test) => new()
    {
        Verdict = ConnectionVerdict.Router,
        Title = "The connection stops before your router",
        Meaning = $"This PC is connected through {Through(facts)}, but the router does not answer, and nothing behind it does either.",
        Stations = Path(facts, test, StationState.Stops, StationState.Stops, StationState.Stops),
        Evidence = [.. Measured(facts, test)],
        Sure = test.RouterIsThere == false
            ? "Likely. Windows could not find the router in the local network, and nothing else answered."
            : "Not certain. Some routers never answer pings, so the fault could also be behind the router.",
        Limits = "It cannot tell a router that hangs from a bad cable or a Wi-Fi connection that only looks connected.",
        Checks = ["Turn the Wi-Fi of this PC off and on, or pull the cable and plug it in again. Then test again.", "Try another device on the same network. If it is offline too, restart the router.", .. VpnCheck(facts)],
        Actions = [NetworkSettings, .. VpnAction(facts), Changes],
    };

    private static ConnectionReport NamesFail(ConnectionFacts facts, ConnectionTest test)
    {
        LookupOutcome how = test.Lookups.Count > 0 ? test.Lookups[0].Outcome : LookupOutcome.NoAnswer;
        return new ConnectionReport
        {
            Verdict = ConnectionVerdict.Names,
            Title = "The internet works, but names cannot be looked up",
            Meaning = "Apps ask a name server for the address behind a name such as a website. "
                + (how switch
                {
                    LookupOutcome.NoServer => "Windows knows no name server to ask.",
                    LookupOutcome.NoAnswer => "It does not answer, so nearly everything looks as if the internet were down.",
                    _ => "It answers, but does not give the address, so nearly everything looks as if the internet were down.",
                }),
            Stations = Path(facts, test, StationState.Stops, StationState.Works),
            Evidence = [.. Measured(facts, test)],
            Sure = "Likely. A computer on the internet was reached by its address, while the name server failed at the same time.",
            Limits = "It cannot tell whether the name server itself is down or something on this PC or in the router blocks the way to it.",
            Checks = [$"Type https://{ConnectionCheck.OutsideV4} into a browser. If a page opens while other websites do not, name lookup is the fault.", .. VpnCheck(facts), "Restart the router. In most homes it passes on these questions.", "If a security app or an ad blocker filters names, turn that filter off for a moment and test again.", "Another device on the same network shows whether it is only this PC."],
            Actions = [NetworkSettings, .. VpnAction(facts), Changes],
        };
    }

    private static ConnectionReport SomethingElse(ConnectionFacts facts, ConnectionTest test, PageAnswer other) => new()
    {
        Verdict = ConnectionVerdict.SignIn,
        Title = "This network probably wants you to sign in first",
        Meaning = "Something else answered in place of the test page. Hotels, trains and cafés do this until you have signed in or agreed to their terms.",
        Stations = Path(facts, test, NameState(test, facts), StationState.Stops),
        Evidence =
        [
            .. Measured(facts, test),
            other.LedTo is { } place ? $"The answer led to {place}." : other.Status is { } status && status != 200 ? $"The answer had the code {status}." : "The answer had a different text than the test page.",
            .. facts.Windows == WindowsOpinion.Limited ? new[] { "Windows also reports limited access." } : [],
        ],
        Sure = other.LedTo is not null || facts.Windows == WindowsOpinion.Limited ? "Likely. This is how sign-in pages work." : "Possible. A filter, a security app or a page of your provider can look the same.",
        Limits = "The page is not shown here, because SystemLens cannot know whether it is genuine.",
        Checks = ["Open the sign-in page. If a page of this network appears, sign in and test again.", "Be careful with passwords there. A public network needs no password of your email or bank.", .. VpnCheck(facts)],
        Actions = [new FindingAction("Open the sign-in page", SignIn), .. ProxyAction(facts)],
    };

    private static ConnectionReport ProxyFails(ConnectionFacts facts, ConnectionTest test) => new()
    {
        Verdict = ConnectionVerdict.Proxy,
        Title = "The proxy set in Windows does not work",
        Meaning = $"Most browsers and apps send everything through {facts.Proxy!.Place ?? "the proxy"}. That did not get to the internet, while the direct way did.",
        Stations = Path(facts, test, NameState(test, facts), StationState.Stops),
        Evidence = [.. Measured(facts, test)],
        Sure = facts.Proxy.SkipsTestPage ? "Possible. Windows is set to go around the proxy for the test page, so the proxy may refuse only this page."
            : "Likely. The same page was opened both ways, one after the other.",
        Limits = "Some proxies are needed only in one place, for example at work, and let nothing through elsewhere.",
        Checks = ["Ask whoever set it up whether it is still needed. A VPN or filter that was removed sometimes leaves a proxy behind.", "If nobody needs it, turn it off in Windows Settings and test again.", "On a PC from an employer or school, leave it on and ask there."],
        Actions = [ProxySettings, Changes],
    };

    private static ConnectionReport ProxyAsks(ConnectionFacts facts, ConnectionTest test) => new()
    {
        Verdict = ConnectionVerdict.ProxyAsksWho,
        Title = "The connection works as far as your proxy",
        Meaning = $"{facts.Proxy?.Place ?? "The proxy"} answered and wants to know who you are. Browsers normally tell it with your Windows account. SystemLens does not send your account anywhere, so the test ends there.",
        Stations = Path(facts, test, NameState(test, facts), StationState.Unclear),
        Evidence = [.. Measured(facts, test)],
        Sure = "Certain that the proxy answers. What is behind it was not tested.",
        Limits = "It cannot tell whether the proxy lets you through to the internet.",
        Checks = ["Open a few websites. If they work, nothing needs to be done.", "If they do not, ask whoever looks after the proxy."],
        Actions = [ProxySettings],
    };

    private static ConnectionReport OldAddressesFail(ConnectionFacts facts, ConnectionTest test) => new()
    {
        Verdict = ConnectionVerdict.OldAddressesOnly,
        Title = "Only half of the internet can be reached",
        Meaning = "The internet has two kinds of addresses. The newer kind, IPv6, works here. The older one, IPv4, does not, and many websites and games exist only there.",
        Stations = Path(facts, test, NameState(test, facts), StationState.Stops),
        Evidence = [.. Measured(facts, test)],
        Sure = "Likely. Two different computers did not answer over IPv4, while the test page did over IPv6.",
        Limits = "It cannot tell whether the router or the provider is at fault.",
        Checks = ["Restart the router and test again.", .. VpnCheck(facts), "If it stays like this, tell your provider that IPv6 works and IPv4 does not."],
        Actions = [NetworkSettings, .. VpnAction(facts)],
    };

    private static ConnectionReport Behind(ConnectionFacts facts, ConnectionTest test, bool hasNames)
    {
        bool sawRouter = test.Router.Answered > 0 || test.RouterIsThere == true;
        return new ConnectionReport
        {
            Verdict = ConnectionVerdict.BehindRouter,
            Title = facts.GoesThroughVpn ? "The connection stops in or behind the VPN" : sawRouter ? "The connection stops behind your router" : "The connection does not reach the internet",
            Meaning = facts.GoesThroughVpn
                ? "Everything from this PC goes through the VPN, and nothing came back from the internet that way."
                : sawRouter ? "Your router is there, but nothing on the internet answered. Often that is the line, the modem or the provider."
                : "This PC is connected, but nothing on the internet answered.",
            Stations = Path(facts, test, hasNames ? StationState.Works : StationState.Stops, StationState.Stops),
            Evidence = [.. Measured(facts, test)],
            Sure = (facts.GoesThroughVpn ? "Likely that it is not this PC’s own connection. " : sawRouter ? "Likely. " : "Not certain. ")
                + (hasNames ? "The name server still answered, but a router can do that from memory." : "Neither the name server nor two places on the internet answered."),
            Limits = "A firewall or security app on this PC that blocks SystemLens looks the same. So does a network that has a proxy which Windows finds by itself.",
            Checks =
            [
                .. VpnCheck(facts),
                .. ProxyCheck(facts),
                "Try another device on the same network. If it is offline too, the fault is not in this PC.",
                "Look at the lights of the router or modem, and restart it. Wait five minutes before you test again.",
                "Use a phone on its mobile network to see whether your provider reports a fault.",
                "If only this PC is offline, turn a security app from another maker off for a moment and test again.",
            ],
            Actions = [.. VpnAction(facts), .. ProxyAction(facts), NetworkSettings, Changes],
        };
    }

    private static ConnectionReport PageMissing(ConnectionFacts facts, ConnectionTest test) => new()
    {
        Verdict = ConnectionVerdict.PageOnly,
        Title = "The internet is reached, but not the test page",
        Meaning = "Names are looked up and a computer on the internet answered. Only Windows’ test page did not. If websites open, you can ignore this.",
        Stations = Path(facts, test, NameState(test, facts), StationState.Unclear),
        Evidence = [.. Measured(facts, test)],
        Sure = "Not clear. A filter, a firewall or a short fault at Microsoft can be the reason.",
        Limits = "Windows uses the same page, so it can show “No internet” although the internet works.",
        Checks = ["Open a few different websites. If they work, nothing needs to be done.", "If you use a filter for names or a firewall, look whether it blocks msftconnecttest.com.", .. ProxyCheck(facts), .. VpnCheck(facts)],
        Actions = [.. ProxyAction(facts), .. VpnAction(facts)],
    };

    /// <summary>Slow needs two signs. Many routers answer pings late while they pass everything else on quickly.</summary>
    private static ConnectionReport? Slow(ConnectionFacts facts, ConnectionTest test)
    {
        Times router = test.Router;
        Times connects = test.Connects;
        int bad = connects.All.Count(t => t is null or >= AskedAgain);
        bool toRouter = router.Answered >= 5 && connects.Median is { } usual
            && ((router.Lost >= ManyLost && bad > 0)
                || (router.Median >= SlowRouter && usual >= Noticeable && usual <= router.Median * 2 && usual >= router.Median * 0.8)
                || (router.MostWithin >= UnsteadyRouter && connects.MostWithin >= UnsteadyRouter && connects.MostWithin - usual >= UnsteadyRouter / 2));
        bool isRouterQuick = router.Median < SlowRouter;
        bool behind = connects.Asked > 0 && (connects.Median - (router.Median ?? 0) >= SlowBehind || bad >= 2 || connects.Answered == 0);
        double[] lookups = [.. test.Lookups.Where(l => l.Outcome == LookupOutcome.Answered && l.Name != ConnectionCheck.KnownName).Select(l => l.Milliseconds).Order()];
        int unanswered = test.Lookups.Count(l => l.Outcome is LookupOutcome.NoAnswer or LookupOutcome.Refused);
        bool names = facts.Proxy?.IsChosen != true && (unanswered >= 2 || (lookups.Length >= 3 && lookups[lookups.Length / 2] >= SlowLookup));

        StationState nameState = names ? StationState.Slow : NameState(test, facts);
        IReadOnlyList<string> evidence = [.. Measured(facts, test), .. Suspects(facts, test)];
        string[] busy = IsBusy(test) ? ["Pause downloads, uploads and cloud sync on this PC, and test again."] : ["See if another device is downloading or streaming, and test again when it is not."];
        FindingAction[] busyAction = IsBusy(test) ? [Activity] : [];
        if (toRouter)
        {
            bool wireless = facts.Near?.Kind == LinkKind.WiFi;
            return new ConnectionReport
            {
                Verdict = ConnectionVerdict.SlowToRouter,
                Title = wireless ? "The Wi-Fi between this PC and your router is slow or unsteady" : "The way to your router is slow or unsteady",
                Meaning = "The delay starts inside your own network, before the internet. A faster contract would not change that.",
                Stations = Path(facts, test, nameState, StationState.Works, StationState.Slow),
                Evidence = evidence,
                Sure = "Likely. The router answered late or not every time, and connections through it were affected as well.",
                Limits = "It cannot see why. Distance, walls, other networks nearby and a busy router all look like this. It was measured for a few seconds only.",
                Checks =
                [
                    wireless ? "Test again next to the router. If it is quick there, the signal is the reason." : "Try another cable and another socket on the router.",
                    .. wireless ? new[] { "Connect with a cable if you can, and compare." } : [],
                    .. busy,
                    "Restart the router if it has been on for a long time.",
                ],
                Actions = [.. busyAction, NetworkSettings, Changes],
            };
        }

        if (behind)
        {
            return new ConnectionReport
            {
                Verdict = ConnectionVerdict.SlowBehindRouter,
                Title = facts.GoesThroughVpn ? "The connection is slow behind this PC, in the VPN or after it" : "The connection is slow behind your router",
                Meaning = facts.GoesThroughVpn ? "Everything goes through the VPN, which adds a detour. That can be normal."
                    : (isRouterQuick ? "The way to the router is quick. The" : "Most of the") + " delay comes after it, on the line, at the provider or further away.",
                Stations = Path(facts, test, nameState, StationState.Slow),
                Evidence = evidence,
                Sure = isRouterQuick ? "Likely. The router answered quickly at the same time."
                    : router.Answered > 0 ? "Possible. The router was late with its answers too, but much less." : "Possible. The router does not answer pings, so the first part of the way could not be measured.",
                Limits = "Only one place on the internet was measured. With satellite and mobile networks such times are normal.",
                Checks = [.. busy, .. VpnCheck(facts), "Test again at another time of day. If it is slow only in the evening, the provider’s network is busy.", "If it stays slow with a single PC connected by cable, show these times to your provider."],
                Actions = [.. busyAction, .. VpnAction(facts)],
            };
        }

        return !names ? null : new ConnectionReport
        {
            Verdict = ConnectionVerdict.SlowNames,
            Title = "Name lookup is slow or unreliable",
            Meaning = "Every website and app first asks for the addresses behind names. When that takes long, pages start late and then load normally.",
            Stations = Path(facts, test, StationState.Slow, StationState.Works),
            Evidence = evidence,
            Sure = "Likely. Only the name server was slow, while the way to the internet was quick.",
            Limits = "It was asked for two names that are not used much. Popular names are often answered from memory and faster.",
            Checks = ["Restart the router and test again. In most homes it passes on these questions.", .. VpnCheck(facts), "If a security app or an ad blocker filters names, turn that filter off for a moment and test again."],
            Actions = [NetworkSettings, .. VpnAction(facts)],
        };
    }

    private static IReadOnlyList<Station> Path(ConnectionFacts facts, ConnectionTest test, StationState names, StationState internet, StationState? router = null)
    {
        StationState routerState = router ?? (test.Router.Answered > 0 || test.RouterIsThere == true || internet is StationState.Works or StationState.Slow ? StationState.Works
            : facts.Router is null ? StationState.Works : StationState.Unclear);
        string routerDetail = facts.Router is null ? "None needed"
            : test.Router.Median is { } ms ? Milliseconds(ms) + (test.Router.Lost >= ManyLost ? $", {test.Router.Lost} of {test.Router.Asked} lost" : "")
            : test.RouterIsThere == true || routerState == StationState.Works ? "There, ignores pings"
            : "No answer";
        double[] times = [.. test.Lookups.Where(l => l.Outcome == LookupOutcome.Answered).Select(l => l.Milliseconds).Order()];
        string nameDetail = times.Length > 0 ? Milliseconds(times[times.Length / 2]) + (times.Length < test.Lookups.Count ? $", {test.Lookups.Count - times.Length} of {test.Lookups.Count} failed" : "")
            : names == StationState.Works ? "Done by the proxy"
            : test.Lookups.Count > 0 ? Outcome(test.Lookups[0].Outcome) : "Not asked";
        string internetDetail = test.Connects.Median is { } connect ? Milliseconds(connect)
            : internet switch
            {
                StationState.Works when test.Outside == true && test.PageThroughProxy is null => "Reached by address",
                StationState.Works => "Reached",
                StationState.Unclear => test.PageThroughProxy?.Outcome == PageOutcome.ProxyAsksWho ? "Not tested" : "Reached, except the test page",
                _ when test.PageThroughProxy is not null && facts.Families.Any(f => test.Page(f)?.Outcome == PageOutcome.Right) => "Not through the proxy",
                _ when new[] { test.PageV4, test.PageV6, test.PageThroughProxy }.Any(p => p?.Outcome == PageOutcome.Other) => "Another page answers",
                _ => "No answer",
            };
        return
        [
            new("This PC", StationState.Works, facts.GoesThroughVpn ? "VPN over " + (facts.Near?.Name ?? "another connection") : facts.Way?.Name ?? "Connected"),
            new("Router", routerState, routerDetail),
            new("Name lookup", names, nameDetail),
            new("Internet", internet, internetDetail),
        ];
    }

    private static StationState NameState(ConnectionTest test, ConnectionFacts facts) =>
        test.Lookups.Any(l => l.Outcome == LookupOutcome.Answered) || (facts.Proxy?.IsChosen == true && test.PageThroughProxy?.Outcome == PageOutcome.Right) ? StationState.Works : StationState.Unclear;

    /// <summary>What was seen, in the order of the way.</summary>
    private static IEnumerable<string> Measured(ConnectionFacts facts, ConnectionTest test)
    {
        if (facts.Router is not null && test.Router.Asked > 0)
        {
            Times router = test.Router;
            yield return router.Answered > 0
                ? $"The router answered {router.Answered} of {router.Asked} pings, usually in {Milliseconds(router.Median!.Value)}."
                : test.RouterIsThere switch
                {
                    true => "The router does not answer pings, but Windows found it in the local network. Many routers are set up like that.",
                    false => "The router did not answer pings, and Windows could not find it in the local network.",
                    _ => "The router did not answer pings. Some never do.",
                };
        }

        if (test.Lookups.Count > 0)
        {
            NameLookup[] answered = [.. test.Lookups.Where(l => l.Outcome == LookupOutcome.Answered)];
            yield return answered.Length > 0
                ? $"The name server answered {answered.Length} of {test.Lookups.Count} questions, usually in {Milliseconds(answered.Select(l => l.Milliseconds).Order().ElementAt(answered.Length / 2))}."
                : test.Lookups[0].Outcome switch
                {
                    LookupOutcome.NoServer => "Windows has no name server to ask.",
                    LookupOutcome.NoSuchName => "The name server says that the name of the test page does not exist. It does, so something changes the answers.",
                    LookupOutcome.Refused => "The name server answered with an error.",
                    _ => "The name server did not answer.",
                };
            if (answered.Any(l => !l.IsRight))
            {
                yield return $"For {ConnectionCheck.KnownName} it gave another address than the one Microsoft publishes, so something changes the answers.";
            }
        }

        if (test.PageThroughProxy is { } proxied)
        {
            yield return proxied.Outcome == PageOutcome.ProxyAsksWho ? "The proxy answered and asked who you are." : "Windows’ test page " + Opened(proxied) + " through the proxy.";
        }

        foreach (Family family in facts.Families)
        {
            if (test.Page(family) is { } page)
            {
                yield return "Windows’ test page " + Opened(page) + (facts.Families.Count > 1 ? $" over {Name(family)}" : "") + (test.PageThroughProxy is null ? "." : " without it.");
            }
        }

        if (test.Connects is { Asked: > 0 } connects)
        {
            int late = connects.All.Count(t => t is null or >= AskedAgain);
            yield return connects.Median is { } usual
                ? $"Connecting to it usually took {Milliseconds(usual)}." + (late > 0 ? $" {late} of {connects.Asked} took a second or more, or failed." : "")
                : "Connecting to it again failed every time.";
        }

        if (test.Outside is { } outside)
        {
            string address = facts.Families is [Family.V6] ? ConnectionCheck.OutsideV6 : ConnectionCheck.OutsideV4;
            yield return outside ? $"{address} on the internet was reached by its address alone." : $"{address} on the internet was not reached either.";
        }
    }

    /// <summary>What can make a connection slow and was seen during the test.</summary>
    private static IEnumerable<string> Suspects(ConnectionFacts facts, ConnectionTest test)
    {
        if (facts.Near is { SignalBars: { } bars and <= WeakSignal })
        {
            yield return $"The signal is weak, {bars} of 5 bars.";
        }

        if (IsBusy(test))
        {
            yield return Busy(test);
        }
    }

    private static List<string> Seen(ConnectionFacts facts, ConnectionTest? test, ConnectionVerdict verdict)
    {
        var seen = new List<string>();
        bool isSlow = verdict is ConnectionVerdict.SlowToRouter or ConnectionVerdict.SlowBehindRouter or ConnectionVerdict.SlowNames;
        if (facts.GoesThroughVpn)
        {
            seen.Add("A VPN is on, and everything goes through it.");
        }
        else if (facts.Way is not null && facts.Up.Any(l => l.Kind == LinkKind.Vpn))
        {
            seen.Add("A VPN is on, but the way to the internet does not lead through it.");
        }

        if (facts.Proxy is { IsChosen: true } proxy)
        {
            seen.Add(proxy.Kind == ProxyKind.Script ? $"A script on {proxy.Place ?? "your network"} decides which proxy is used." : $"A proxy is set in Windows: {proxy.Place}.");
        }
        else if (facts.Proxy is null)
        {
            seen.Add("Whether a proxy is set could not be read.");
        }

        if (!isSlow && facts.Near is { SignalBars: { } bars and <= WeakSignal } weak)
        {
            seen.Add($"The signal of {weak.Name} is weak, {bars} of 5 bars.");
        }

        if (facts.Near is { Kind: LinkKind.Cable, BitsPerSecond: { } speed and > 0 and <= SlowCable })
        {
            seen.Add($"The cable runs at {Speed(speed)}, and nothing gets through it faster. If you expect more, an old or damaged cable or an old router is the usual reason.");
        }

        if (!isSlow && test is not null && IsBusy(test))
        {
            seen.Add(Busy(test));
        }

        if (facts.Links is not null && test is { PageV4.Outcome: PageOutcome.Right, PageV6.Outcome: not PageOutcome.Right })
        {
            seen.Add("The newer kind of address, IPv6, is set up but did not reach the test page. Apps then fall back to IPv4, which can cost a moment at the start.");
        }

        NetworkLink[] others = [.. facts.Up.Where(l => l != facts.Way && l != facts.Near && l.Kind is LinkKind.Cable or LinkKind.WiFi or LinkKind.Mobile && l.Routers.Count > 0 && l.IsUp)];
        if (others.Length > 0 && facts.Way is { } way)
        {
            seen.Add($"{string.Join(" and ", others.Select(l => l.Name))} {(others.Length == 1 ? "is" : "are")} connected too. Windows uses {way.Name}.");
        }

        return seen;
    }

    private static bool IsBusy(ConnectionTest test) => test.Meanwhile is { } traffic && (traffic.Received >= BusyReceiving || traffic.Sent >= BusySending);

    private static string Busy(ConnectionTest test) =>
        $"This PC itself was using the connection: {Format.Rate(test.Meanwhile!.Received)} received and {Format.Rate(test.Meanwhile.Sent)} sent.";

    private static string[] VpnCheck(ConnectionFacts facts) => facts.Up.Any(l => l.Kind == LinkKind.Vpn) ? ["End the VPN for a moment and test again."] : [];

    private static FindingAction[] VpnAction(ConnectionFacts facts) => facts.Up.Any(l => l.Kind == LinkKind.Vpn) ? [VpnSettings] : [];

    private static string[] ProxyCheck(ConnectionFacts facts) =>
        facts.Proxy?.IsChosen == true ? ["A proxy is set, and the page did not open through it either. Ask whoever set it up whether it is running and still needed."] : [];

    private static FindingAction[] ProxyAction(ConnectionFacts facts) => facts.Proxy?.IsChosen == true ? [ProxySettings] : [];

    private static IEnumerable<string> Hints(NetworkLink[] links)
    {
        if (links.Any(l => l.Kind == LinkKind.WiFi))
        {
            yield return "For Wi-Fi, look whether it is turned on, flight mode is off and your network is in the list.";
        }

        if (links.Any(l => l.Kind == LinkKind.Cable))
        {
            yield return "For a cable, look whether it sits firmly at both ends and whether a light is on beside the socket.";
        }

        yield return "See if another device gets online. If it does not either, look at the router first.";
    }

    private static Station[] Untested(params string[] names) => [.. names.Select(n => new Station(n, StationState.NotTested, "Not tested"))];

    private static string Through(ConnectionFacts facts) => facts.GoesThroughVpn ? $"a VPN{(facts.Near is { } near ? " over " + near.Name : "")}" : facts.Way?.Name ?? "an unknown adapter";

    private static string Opened(PageAnswer page) => page.Outcome switch
    {
        PageOutcome.Right => "opened",
        PageOutcome.Other => "was replaced by something else",
        PageOutcome.NoName => "could not be found by name",
        PageOutcome.NoConnection => "could not be reached",
        _ => "did not answer",
    };

    private static string Outcome(LookupOutcome outcome) => outcome switch
    {
        LookupOutcome.NoServer => "No name server",
        LookupOutcome.NoSuchName => "Name not found",
        LookupOutcome.Refused => "Answered with an error",
        _ => "No answer",
    };

    public static string Name(Family family) => family == Family.V4 ? "IPv4" : "IPv6";

    public static string Kind(LinkKind kind) => kind switch
    {
        LinkKind.Cable => "a cable connection",
        LinkKind.WiFi => "Wi-Fi",
        LinkKind.Mobile => "a mobile network",
        LinkKind.Vpn => "a VPN",
        _ => "another adapter",
    };

    public static string Milliseconds(double ms) => ms < 1 ? "less than 1 ms" : ms.ToString("N0", CultureInfo.CurrentCulture) + " ms";

    /// <summary>Network speeds count in thousands and in bits, as routers and contracts do.</summary>
    public static string Speed(long bitsPerSecond) => bitsPerSecond >= 1_000_000_000
        ? (bitsPerSecond / 1e9).ToString("0.#", CultureInfo.CurrentCulture) + " Gbit/s"
        : (bitsPerSecond / 1e6).ToString("0", CultureInfo.CurrentCulture) + " Mbit/s";
}
