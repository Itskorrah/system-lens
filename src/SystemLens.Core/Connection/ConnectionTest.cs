namespace SystemLens.Core.Connection;

/// <summary>How long each question took, in milliseconds. Null stands for no answer.</summary>
public sealed record Times(IReadOnlyList<double?> All)
{
    public static readonly Times None = new([]);

    public int Asked => All.Count;
    public int Lost => All.Count(t => t is null);
    public int Answered => Asked - Lost;
    public double? Median => At(0.5);

    /// <summary>Four of five answers were at least this quick.</summary>
    public double? MostWithin => At(0.8);

    private double? At(double share)
    {
        double[] sorted = [.. All.OfType<double>().Order()];
        return sorted.Length == 0 ? null : sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * share))];
    }
}

public enum LookupOutcome
{
    Answered,
    /// <summary>The name server says that there is no such name.</summary>
    NoSuchName,
    /// <summary>The name server answered that it cannot help.</summary>
    Refused,
    NoAnswer,
    /// <summary>Windows knows no name server to ask.</summary>
    NoServer,
}

/// <param name="IsRight">False when the answer is not the one Microsoft publishes for this name.</param>
public sealed record NameLookup(string Name, LookupOutcome Outcome, double Milliseconds, bool IsRight = true);

public enum PageOutcome
{
    /// <summary>The page came with exactly the text it should have.</summary>
    Right,
    /// <summary>Something else answered, for example the sign-in page of a hotel.</summary>
    Other,
    /// <summary>The proxy answered, but wants to know who is asking.</summary>
    ProxyAsksWho,
    /// <summary>The name of the page could not be looked up.</summary>
    NoName,
    NoConnection,
    NoAnswer,
}

/// <param name="LedTo">The computer that the answer pointed to, if it did.</param>
public sealed record PageAnswer(PageOutcome Outcome, int? Status = null, string? LedTo = null);

/// <summary>What an adapter has carried since it was connected, in bytes.</summary>
public sealed record Traffic(long Received, long Sent);

public enum TestStep { Router, Names, Internet, Outside, Done }

/// <summary>What the test has found so far. Null stands for "not asked", never for "no".</summary>
public sealed record ConnectionTest
{
    public TestStep Step { get; init; }

    public Times Router { get; init; } = Times.None;

    /// <summary>Whether Windows found the router in the local network. Many routers do not answer pings, but every router answers this.</summary>
    public bool? RouterIsThere { get; init; }

    public IReadOnlyList<NameLookup> Lookups { get; init; } = [];
    public PageAnswer? PageV4 { get; init; }
    public PageAnswer? PageV6 { get; init; }
    public PageAnswer? PageThroughProxy { get; init; }

    /// <summary>Connections to the test page.</summary>
    public Times Connects { get; init; } = Times.None;

    /// <summary>Whether a computer on the internet was reached by its address alone.</summary>
    public bool? Outside { get; init; }

    /// <summary>What this PC received and sent meanwhile, in bytes for each second.</summary>
    public Traffic? Meanwhile { get; init; }

    public PageAnswer? Page(Family family) => family == Family.V4 ? PageV4 : PageV6;
}

/// <summary>The only things a test can do. The demo and the tests answer for themselves.</summary>
public interface IConnectionProbe
{
    /// <summary>Reads how this PC is connected. Sends nothing.</summary>
    ConnectionFacts Read();

    /// <summary>Asks the router for a sign of life. Null when none came.</summary>
    Task<double?> PingRouterAsync(string router, CancellationToken cancellation);

    /// <summary>Whether Windows found this address in the local network just now. Null when it does not know.</summary>
    bool? IsInNetwork(string router, string linkId);

    /// <summary>Asks the name server, and not what this PC remembers.</summary>
    Task<NameLookup> LookUpAsync(string name, Family family, CancellationToken cancellation);

    /// <summary>Opens Windows' own test page.</summary>
    Task<PageAnswer> OpenPageAsync(Family family, bool throughProxy, CancellationToken cancellation);

    /// <summary>Connects to the test page and closes the connection again. Null when that failed.</summary>
    Task<double?> ConnectToPageAsync(Family family, CancellationToken cancellation);

    /// <summary>Connects to <see cref="ConnectionCheck.OutsideV4"/> or <see cref="ConnectionCheck.OutsideV6"/> and closes the connection again.</summary>
    Task<bool> ReachOutsideAsync(Family family, CancellationToken cancellation);

    Traffic? ReadTraffic(string linkId);
}
