namespace SystemLens.Core.Services;

public enum ServiceState { Unknown, Stopped, Starting, Stopping, Running, Paused }

public enum ServiceStart { Unknown, Automatic, AutomaticLater, WhenNeeded, Disabled }

/// <summary>A program without a window that Windows starts and stops.</summary>
/// <param name="Name">Its name for Windows, such as "Spooler".</param>
/// <param name="DisplayName">Its name for people, in the language of Windows.</param>
/// <param name="ProcessId">The process it runs in. Zero when it does not run. Several services can share one.</param>
/// <param name="AcceptsStop">It lets itself be stopped right now.</param>
public sealed record ServiceEntry(string Name, string DisplayName, ServiceState State, int ProcessId, bool AcceptsStop)
{
    public ServiceStart Start { get; init; }
    public string? Description { get; init; }
    public string? Account { get; init; }

    /// <summary>The program file it runs. Many parts of Windows share one.</summary>
    public string? Path { get; init; }

    /// <summary>The services that must run before this one.</summary>
    public IReadOnlyList<string> Needs { get; init; } = [];

    /// <summary>Windows makes a copy of it for each account, with a number behind the name.</summary>
    public bool IsPerUser { get; init; }

    /// <summary>The name without the number of the account.</summary>
    public string BaseName => IsPerUser && Name.LastIndexOf('_') is > 0 and var end ? Name[..end] : Name;
}

/// <summary>What Windows can do with services. Behind an interface, so that tests and the demo never change a real one.</summary>
public interface IServiceControl
{
    /// <summary>Everything that Windows lists, or null when it does not give the list.</summary>
    IReadOnlyList<ServiceEntry>? Read();

    /// <summary>One of them as it is now. Null when there is none with this name.</summary>
    ServiceEntry? Read(string name);

    /// <summary>Windows lets only administrators start and stop services.</summary>
    bool MayChange { get; }

    /// <summary>Asks it to start, and does not wait until it runs.</summary>
    void Start(string name);

    /// <summary>Asks it to stop, and does not wait until it has.</summary>
    void Stop(string name);
}

public static class ServiceRules
{
    private const string OfWindows = "Windows needs it to run.";
    private const string Protects = "It protects your PC, so SystemLens does not stop it.";

    private static readonly HashSet<string> Needed = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "PlugPlay", "Power", "SamSs", "Netlogon", "BrokerInfrastructure", "SystemEventsBroker", "CoreMessagingRegistrar",
        "UserManager", "ProfSvc", "gpsvc", "Schedule", "StateRepository", "EventLog", "CryptSvc", "TrustedInstaller", "KeyIso", "nsi",
    };

    private static readonly HashSet<string> Protecting = new(StringComparer.OrdinalIgnoreCase)
    {
        "WinDefend", "WdNisSvc", "MDCoreSvc", "Sense", "mpssvc", "BFE", "SecurityHealthService", "wscsvc", "webthreatdefsvc", "webthreatdefusersvc", "SgrmBroker",
    };

    /// <summary>Those that run and need this one, directly or through another. The first in the list has to stop first.</summary>
    public static IReadOnlyList<ServiceEntry> RunningOn(ServiceEntry service, IReadOnlyList<ServiceEntry> all)
    {
        var order = new List<ServiceEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { service.Name };
        void Visit(ServiceEntry on)
        {
            foreach (ServiceEntry other in NeededBy(on, all).Where(o => o.State != ServiceState.Stopped && seen.Add(o.Name)))
            {
                Visit(other);
                order.Add(other);
            }
        }

        Visit(service);
        return order;
    }

    public static IEnumerable<ServiceEntry> NeededBy(ServiceEntry service, IEnumerable<ServiceEntry> all) => all.Where(o => o.Needs.Contains(service.Name, StringComparer.OrdinalIgnoreCase));

    /// <summary>Why this one may not be stopped, whoever asks. Null when it may.</summary>
    public static string? WhyKept(ServiceEntry service) => Needed.Contains(service.BaseName) ? OfWindows : Protecting.Contains(service.BaseName) ? Protects : null;

    /// <summary>Also looks at what would have to stop with it.</summary>
    public static string? WhyNotStop(ServiceEntry service, IReadOnlyList<ServiceEntry> all)
    {
        if (WhyKept(service) is { } reason)
        {
            return reason;
        }

        if (service.State != ServiceState.Running)
        {
            return "It does not run.";
        }

        if (!service.AcceptsStop)
        {
            return "Windows does not let it be stopped.";
        }

        return RunningOn(service, all).FirstOrDefault(o => WhyKept(o) is not null || !o.AcceptsStop) is { } other ? $"{other.DisplayName} needs it, and that cannot be stopped." : null;
    }

    public static string? WhyNotStart(ServiceEntry service) => service.State != ServiceState.Stopped ? "It is not stopped."
        : service.Start == ServiceStart.Disabled ? "It is switched off, so Windows does not start it. The Services window of Windows can change that." : null;
}
