using System.Diagnostics;

namespace SystemLens.Core.Connection;

/// <summary>One place that the test contacts, in the words shown before it starts.</summary>
/// <param name="Sees">What that place gets to know.</param>
public sealed record Contact(string Who, string What, string Sees);

/// <summary>
/// Goes from this PC to the router, name lookup and the internet, one after the other. It contacts nobody who is not in
/// <see cref="Contacts"/>, and the last of them only when the others leave a question open.
/// </summary>
public static class ConnectionCheck
{
    public const string PageV4 = "www.msftconnecttest.com";
    public const string PageV6 = "ipv6.msftconnecttest.com";
    public const string PagePath = "/connecttest.txt";
    public const string PageText = "Microsoft Connect Test";

    /// <summary>Leads to the sign-in page of a network that has one. Windows opens the same address for this.</summary>
    public const string SignInAddress = "http://" + PageV4 + "/redirect";

    /// <summary>A name that exists only for this, with one published answer.</summary>
    public const string KnownName = "dns.msftncsi.com";
    public const string KnownAnswer = "131.107.255.255";

    /// <summary>The public name server of Cloudflare. It is one of the few computers that are meant to be reached by address.</summary>
    public const string OutsideV4 = "1.1.1.1";
    public const string OutsideV6 = "2606:4700:4700::1111";

    public const int Pings = 20;
    public const int Lookups = 5;
    public const int Connects = 10;
    private const int PingsBeforeGivingUp = 4;

    public static string PageName(Family family) => family == Family.V4 ? PageV4 : PageV6;

    /// <summary>There is a way out to test. Without one the reading alone says what is wrong.</summary>
    public static bool CanTest(ConnectionFacts facts) => facts.Families.Count > 0;

    public static IReadOnlyList<Contact> Contacts(ConnectionFacts facts)
    {
        var contacts = new List<Contact>();
        if (facts.Router is { } router)
        {
            contacts.Add(new($"Your router, {router}", $"Up to {Pings} short pings.", "Nothing leaves your own network."));
        }

        // Windows may also ask the name servers of the other connections, for example beside a VPN.
        string[] servers = [.. (facts.Way?.NameServers ?? []).Concat(facts.Up.SelectMany(l => l.NameServers)).Distinct()];
        string names = string.Join(" and ", Names(facts).Concat(facts.Families.Select(PageName)).Distinct());
        contacts.Add(new(
            servers.Length == 0 ? "Your name server" : "Your name server, " + string.Join(" or ", servers),
            $"It is asked for {names}.",
            facts.Router is { } same && servers is [var only] && only == same ? "These names. It is your router, which normally passes the question on to your provider." : "These names, and the address of this PC."));
        contacts.Add(new(
            $"Windows’ own test page, {string.Join(" and ", facts.Families.Select(PageName))}",
            $"The page is opened, and connected to {Connects} more times. It is a short text from Microsoft, not encrypted.",
            "Your internet address and the time. Windows opens the same page by itself each time you connect."));
        if (facts.Proxy is { IsChosen: true } proxy)
        {
            contacts.Add(proxy.Kind == ProxyKind.Script
                ? new("The proxy that the script on " + (proxy.Place ?? "your network") + " names", "The script is read, and the test page is also opened through that proxy, as a browser would. Their names are looked up first.", "Which page was opened.")
                : new("Your proxy, " + (proxy.Place ?? "as set in Windows"), "The test page is also opened through it, as a browser would. If it has a name, that is looked up first.", "Which page was opened."));
        }

        contacts.Add(new(
            $"Only if a step fails: {(facts.Families is [Family.V6] ? OutsideV6 : OutsideV4)}, a public server of Cloudflare",
            "One connection that is closed again. It shows whether the internet works without names.",
            "Your internet address and the time."));
        return contacts;
    }

    public static async Task<ConnectionTest> RunAsync(IConnectionProbe probe, ConnectionFacts facts, IProgress<ConnectionTest>? progress, CancellationToken cancellation, TimeSpan? pause = null)
    {
        TimeSpan between = pause ?? TimeSpan.FromMilliseconds(100);
        var test = new ConnectionTest();
        void Show(ConnectionTest now)
        {
            test = now;
            progress?.Report(now);
        }

        long started = Stopwatch.GetTimestamp();
        Traffic? before = facts.Way is { } way ? probe.ReadTraffic(way.Id) : null;
        Show(test with { Step = TestStep.Router });
        if (facts.Router is { } router)
        {
            var pings = new List<double?>();
            while (pings.Count < Pings && !(pings.Count == PingsBeforeGivingUp && pings.All(p => p is null)))
            {
                pings.Add(await probe.PingRouterAsync(router, cancellation).ConfigureAwait(false));
                await Task.Delay(between, cancellation).ConfigureAwait(false);
            }

            Show(test with { Router = new Times(pings), RouterIsThere = pings.Any(p => p is not null) ? true : probe.IsInNetwork(router, facts.Near!.Id) });
        }

        Show(test with { Step = TestStep.Names });
        Family family = facts.Families[0];
        foreach (string name in Names(facts))
        {
            NameLookup lookup = await probe.LookUpAsync(name, family, cancellation).ConfigureAwait(false);
            Show(test with { Lookups = [.. test.Lookups, lookup] });
            if (test.Lookups.Count == 2 && test.Lookups.All(l => l.Outcome != LookupOutcome.Answered))
            {
                break; // More of the same questions only cost time.
            }
        }

        Show(test with { Step = TestStep.Internet });
        if (facts.Proxy is { IsChosen: true })
        {
            Show(test with { PageThroughProxy = await probe.OpenPageAsync(family, throughProxy: true, cancellation).ConfigureAwait(false) });
        }

        foreach (Family one in facts.Families)
        {
            PageAnswer answer = await probe.OpenPageAsync(one, throughProxy: false, cancellation).ConfigureAwait(false);
            Show(one == Family.V4 ? test with { PageV4 = answer } : test with { PageV6 = answer });
        }

        if (facts.Families.Where(f => test.Page(f)?.Outcome == PageOutcome.Right).Select(f => (Family?)f).FirstOrDefault() is { } open)
        {
            var connects = new List<double?>();
            while (connects.Count < Connects)
            {
                connects.Add(await probe.ConnectToPageAsync(open, cancellation).ConfigureAwait(false));
                await Task.Delay(between, cancellation).ConfigureAwait(false);
            }

            Show(test with { Connects = new Times(connects) });
        }

        if (LeavesAQuestion(test, facts))
        {
            Show(test with { Step = TestStep.Outside });
            Show(test with { Outside = await probe.ReachOutsideAsync(family, cancellation).ConfigureAwait(false) });
        }

        double seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
        if (before is not null && probe.ReadTraffic(facts.Way!.Id) is { } after && after.Received >= before.Received && after.Sent >= before.Sent && seconds > 0)
        {
            test = test with { Meanwhile = new Traffic((long)((after.Received - before.Received) / seconds), (long)((after.Sent - before.Sent) / seconds)) };
        }

        Show(test with { Step = TestStep.Done });
        return test;
    }

    /// <summary>The names in the order they are asked for. The page comes several times, because one quick or slow answer says little.</summary>
    private static IEnumerable<string> Names(ConnectionFacts facts)
    {
        Family family = facts.Families.Count > 0 ? facts.Families[0] : Family.V4;
        yield return PageName(family);
        yield return family == Family.V4 ? KnownName : PageName(family);
        for (int i = 2; i < Lookups; i++)
        {
            yield return PageName(family);
        }
    }

    private static bool LeavesAQuestion(ConnectionTest test, ConnectionFacts facts)
    {
        PageAnswer?[] pages = [test.PageThroughProxy, test.PageV4, test.PageV6];
        return test.PageThroughProxy?.Outcome is not (PageOutcome.Right or PageOutcome.ProxyAsksWho) && pages.All(p => p?.Outcome != PageOutcome.Other)
            && (test.Lookups.All(l => l.Outcome != LookupOutcome.Answered) || test.Page(facts.Families[0])?.Outcome != PageOutcome.Right);
    }
}
