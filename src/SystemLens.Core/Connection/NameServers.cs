using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using SystemLens.Core.Actions;

namespace SystemLens.Core.Connection;

/// <summary>One service that answers name lookups, or "automatic", which has no servers of its own.</summary>
/// <param name="Sees">Who learns which names this PC looks up.</param>
public sealed record NameServerChoice(string Id, string Name, string What, string Sees, string Blocks, IReadOnlyList<string> V4, IReadOnlyList<string> V6, string More)
{
    public const string Automatic = "automatic";

    [JsonIgnore]
    public NameServerSetup Setup => new(string.Join(',', V4), string.Join(',', V6));
}

/// <summary>What Windows has stored for one adapter, exactly as it is. An empty text means automatic.</summary>
public sealed record NameServerSetup(string V4, string V6)
{
    /// <summary>Windows Settings stored servers for one Wi-Fi network, which count more than those of the adapter.</summary>
    public bool HasOwnForWiFi { get; init; }

    /// <summary>Windows Settings stored how to encrypt the lookups, which belongs to the servers and would be lost.</summary>
    public bool IsEncrypted { get; init; }

    public string Token => V4 + "|" + V6;
    public bool IsAutomatic => V4.Length == 0 && V6.Length == 0;

    /// <summary>The record of a change lies in a file that other programs can edit, so nothing but addresses is accepted.</summary>
    public static NameServerSetup? Parse(string token) =>
        token.Split('|') is [var v4, var v6] && Fits(v4, AddressFamily.InterNetwork) && Fits(v6, AddressFamily.InterNetworkV6) ? new NameServerSetup(v4, v6) : null;

    public static string[] Addresses(string stored) => stored.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries);

    private static bool Fits(string stored, AddressFamily family) => Addresses(stored).All(a => IPAddress.TryParse(a, out IPAddress? address) && address.AddressFamily == family);

    public bool IsSameAs(NameServerSetup other) => Same(V4, other.V4) && Same(V6, other.V6);

    private static bool Same(string one, string two) => Addresses(one).Select(IPAddress.Parse).SequenceEqual(Addresses(two).Select(IPAddress.Parse));
}

/// <summary>Reads and sets the name servers of network adapters.</summary>
public interface INameServers
{
    bool HasAdminRights { get; }

    /// <summary>A policy of an organisation sets the servers for the whole PC.</summary>
    bool IsManaged { get; }

    /// <summary>A rule of a VPN or an organisation sends some names to other servers, whatever is set here.</summary>
    bool HasRules { get; }

    /// <summary>Null when the adapter is gone or Windows does not say.</summary>
    NameServerSetup? Read(string adapterId);

    void Write(string adapterId, NameServerSetup setup);

    /// <summary>Looks up one name after a change. Null when the adapter is not connected, so that nothing can be said.</summary>
    /// <param name="servers">Asked directly. Empty for automatic: then Windows is asked, which uses what the network gave it.</param>
    bool? Answers(string adapterId, NameServerSetup servers, CancellationToken cancellation);
}

public sealed class NameServerCatalog(IReadOnlyList<NameServerChoice> choices)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public IReadOnlyList<NameServerChoice> Choices { get; } = choices;

    public NameServerChoice? Find(string id) => Choices.FirstOrDefault(c => c.Id == id);

    /// <summary>The choice that is set now, or null when the servers are others.</summary>
    public NameServerChoice? Match(NameServerSetup? setup) => setup is null || NameServerSetup.Parse(setup.Token) is null ? null : Choices.FirstOrDefault(c => c.Setup.IsSameAs(setup));

    public string Describe(NameServerSetup? setup) => setup is null ? "Not known"
        : Match(setup)?.Name ?? string.Join(", ", NameServerSetup.Addresses(setup.V4).Concat(NameServerSetup.Addresses(setup.V6)));

    public static NameServerCatalog Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("name-servers.json") ?? throw new InvalidOperationException("The list of name servers is missing from the build.");
        return new NameServerCatalog(JsonSerializer.Deserialize<File>(stream, Options)?.Choices ?? throw new InvalidOperationException("The list of name servers is empty."));
    }

    private sealed record File(int Version, IReadOnlyList<NameServerChoice> Choices);
}

/// <summary>Sets the name servers of one adapter to an entry of the list that comes with SystemLens.</summary>
public sealed record NameServerStep(string AdapterId, string Adapter, string ChoiceId, string Choice, string Effect) : PlanStep
{
    public override string Title => "Change DNS servers";
    public override string Target => Adapter;
    public override string ProposedState => Choice;
}

public sealed class NameServerStepHandler(INameServers windows, NameServerCatalog catalog) : IStepHandler
{
    public const string NeedsRights = "DNS servers can be changed only with administrator rights.";
    public const string Managed = "Your organisation sets the DNS servers of this PC.";
    private const string Unlisted = "This version of SystemLens does not know that choice.";

    public Type StepType => typeof(NameServerStep);

    public StepState Observe(PlanStep step) => State(windows.Read(((NameServerStep)step).AdapterId));

    public StepState State(NameServerSetup? setup) => new(setup?.Token ?? "gone", catalog.Describe(setup));

    public bool IsSatisfied(PlanStep step, StepState state) => Find(step) is { } choice && NameServerSetup.Parse(state.Token)?.IsSameAs(choice.Setup) == true;

    public string? Refuse(PlanStep step) => Find(step) is { } choice && choice.Name == ((NameServerStep)step).Choice ? WhyNot(windows, ((NameServerStep)step).AdapterId) ?? (windows.HasAdminRights ? null : NeedsRights) : Unlisted;

    /// <summary>Why nobody can change it here, whatever their rights are.</summary>
    public static string? WhyNot(INameServers windows, string adapterId) => windows.IsManaged ? Managed
        : windows.Read(adapterId) is not { } now ? "Windows no longer has this adapter."
        : now.HasOwnForWiFi ? "Windows Settings holds DNS servers for this Wi-Fi network, and those count more. Change them there."
        : now.IsEncrypted ? "Windows Settings holds encrypted DNS for this adapter. Change it there, so that the encryption is not lost."
        : NameServerSetup.Parse(now.Token) is null ? "Windows holds something here that SystemLens does not understand, so it leaves it alone."
        : null;

    public string? Prepare(PlanStep step) => step.Before.Token;

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var change = (NameServerStep)step;
        NameServerSetup wanted = (Find(step) ?? throw new InvalidOperationException(Unlisted)).Setup;
        NameServerSetup earlier = NameServerSetup.Parse(step.Before.Token) ?? throw new InvalidOperationException(Unlisted);
        cancellation.ThrowIfCancellationRequested();
        windows.Write(change.AdapterId, wanted);
        activity.Report("Looking up a name to check");
        bool? works;
        try
        {
            works = windows.Answers(change.AdapterId, wanted, cancellation);
        }
        catch (OperationCanceledException)
        {
            windows.Write(change.AdapterId, earlier);
            throw;
        }

        if (works == false)
        {
            windows.Write(change.AdapterId, earlier);
            throw new InvalidOperationException($"{change.Choice} gave no answer in this network, so the earlier servers are back. Some networks allow only their own.");
        }

        return new StepOutcome(step.Before.Token, works == true ? "Done, and a name was looked up." : "Done. This adapter is not connected, so SystemLens could not look up a name to check.");
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        string adapter = ((NameServerStep)step).AdapterId;
        NameServerSetup earlier = NameServerSetup.Parse(restoreData) ?? throw new InvalidOperationException("The record of this change is damaged, so SystemLens cannot undo it.");
        StepState now = Observe(step);
        if (now.Token == earlier.Token)
        {
            return;
        }

        if (!IsSatisfied(step, now))
        {
            throw new ChangedSinceException("The DNS servers were changed after SystemLens changed them. They are now: " + now.Description + ".");
        }

        if (Refuse(step) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        windows.Write(adapter, earlier);
        if (Observe(step).Token != earlier.Token)
        {
            throw new InvalidOperationException("Windows reported no error, but the DNS servers did not change back.");
        }
    }

    private NameServerChoice? Find(PlanStep step) => catalog.Find(((NameServerStep)step).ChoiceId);
}
