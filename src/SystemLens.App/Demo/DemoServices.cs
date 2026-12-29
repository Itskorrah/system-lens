using System.Collections.Concurrent;
using SystemLens.Core.Services;

namespace SystemLens.App.Demo;

/// <summary>Made-up services of a made-up PC. They start and stop at once, and nothing else happens.</summary>
internal sealed class DemoServices(DemoTelemetry telemetry) : IServiceControl
{
    private const string Host = @"C:\Windows\System32\svchost.exe";
    private const string System = "LocalSystem";
    private const string Local = @"NT AUTHORITY\LocalService";
    private const string Network = @"NT AUTHORITY\NetworkService";

    private static readonly ServiceEntry[] Known =
    [
        One("AudioEndpointBuilder", "Windows Audio Endpoint Builder", true, ServiceStart.Automatic, System, "RpcSs"),
        One("Audiosrv", "Windows Audio", true, ServiceStart.Automatic, Local, "AudioEndpointBuilder", "RpcSs"),
        One("BITS", "Background Intelligent Transfer Service", false, ServiceStart.WhenNeeded, System, "RpcSs"),
        One("bthserv", "Bluetooth Support Service", true, ServiceStart.WhenNeeded, Local, "RpcSs"),
        One("CloudDriveUpdate", "Cloud Drive Update Service", true, ServiceStart.AutomaticLater, System) with { Path = @"C:\Program Files\Cloud Drive\CloudDriveUpdate.exe", Description = "Keeps Cloud Drive up to date and repairs it when files are missing." },
        One("Dnscache", "DNS Client", true, ServiceStart.Automatic, Network),
        One("EventLog", "Windows Event Log", true, ServiceStart.Automatic, Local),
        One("Fax", "Fax", false, ServiceStart.WhenNeeded, Network, "RpcSs"),
        One("LanmanServer", "Server", true, ServiceStart.Automatic, System),
        One("mpssvc", "Windows Defender Firewall", true, ServiceStart.Automatic, Local),
        One("PhotoLicence", "Photo Studio Licence Service", false, ServiceStart.WhenNeeded, System) with { Path = @"C:\Program Files\Photo Studio\Licence.exe" },
        One("PlugPlay", "Plug and Play", true, ServiceStart.WhenNeeded, System),
        One("RemoteRegistry", "Remote Registry", false, ServiceStart.Disabled, Local, "RpcSs"),
        One("RpcSs", "Remote Procedure Call (RPC)", true, ServiceStart.Automatic, Network, "DcomLaunch"),
        One("DcomLaunch", "DCOM Server Process Launcher", true, ServiceStart.Automatic, System),
        One("Spooler", "Print Spooler", true, ServiceStart.Automatic, System, "RpcSs") with { Path = @"C:\Windows\System32\spoolsv.exe" },
        One("SysMain", "SysMain", true, ServiceStart.Automatic, System, "RpcSs"),
        One("Themes", "Themes", true, ServiceStart.Automatic, System),
        One("WinDefend", "Microsoft Defender Antivirus Service", true, ServiceStart.Automatic, System) with { Path = @"C:\ProgramData\Microsoft\Windows Defender\Platform\MsMpEng.exe" },
        One("WlanSvc", "WLAN AutoConfig", true, ServiceStart.Automatic, System, "RpcSs"),
        One("WSearch", "Windows Search", true, ServiceStart.AutomaticLater, System, "RpcSs") with { Path = @"C:\Windows\System32\SearchIndexer.exe" },
        One("wuauserv", "Windows Update", false, ServiceStart.WhenNeeded, System, "RpcSs"),
    ];

    private readonly ConcurrentDictionary<string, bool> _runs = new(Known.Select(k => KeyValuePair.Create(k.Name, k.State == ServiceState.Running)), StringComparer.OrdinalIgnoreCase);

    /// <summary>Tests switch this off to see what somebody without administrator rights sees.</summary>
    public bool MayChange { get; set; } = true;

    public IReadOnlyList<ServiceEntry> Read()
    {
        var processes = telemetry.Now.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Select(p => p.Id).ToArray(), StringComparer.OrdinalIgnoreCase);
        return [.. Known.Select((k, i) => _runs[k.Name]
            ? k with { State = ServiceState.Running, AcceptsStop = true, ProcessId = processes.TryGetValue(global::System.IO.Path.GetFileName(k.Path!), out int[]? ids) ? ids[k.Path == Host ? i / 2 : 0] : 9000 + (i * 4) }
            : k with { State = ServiceState.Stopped, AcceptsStop = false, ProcessId = 0 })];
    }

    public ServiceEntry? Read(string name) => Read().FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public void Start(string name) => _runs[name] = true;

    public void Stop(string name) => _runs[name] = false;

    private static ServiceEntry One(string name, string displayName, bool runs, ServiceStart start, string account, params string[] needs) =>
        new(name, displayName, runs ? ServiceState.Running : ServiceState.Stopped, 0, runs) { Start = start, Account = account, Path = Host, Needs = needs };
}
