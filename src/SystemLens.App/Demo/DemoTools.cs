using SystemLens.Core.Actions;
using SystemLens.Core.Connection;
using SystemLens.Core.Features;
using SystemLens.Core.Repair;

namespace SystemLens.App.Demo;

/// <summary>Features of a PC that does not exist. It is a Windows without NFS, so that this can be seen as well.</summary>
internal sealed class DemoFeatures : IWindowsFeatures
{
    private readonly Dictionary<string, PartState> _parts = FeatureCatalog.Load().Features.Where(f => f.Id != "nfs").SelectMany(f => f.Parts, (f, p) => (Part: p, IsOn: f.Id == "media-player")).ToDictionary(p => p.Part, p => p.IsOn ? PartState.On : PartState.Off);

    /// <summary>Tests take the rights away.</summary>
    public bool HasAdminRights { get; set; } = true;

    public IReadOnlyDictionary<string, PartState>? Read(IReadOnlyCollection<string> parts) => _parts;

    public bool Switch(string part, bool on, IProgress<string> activity)
    {
        activity.Report(on ? "Turning on" : "Turning off");
        bool restart = FeatureCatalog.Load().Features.Single(f => f.Parts.Contains(part)).Restart;
        _parts[part] = (_parts[part], on, restart) switch
        {
            (PartState.OnAfterRestart, false, _) => PartState.Off,
            (PartState.OffAfterRestart, true, _) => PartState.On,
            (_, true, true) => PartState.OnAfterRestart,
            (_, false, true) => PartState.OffAfterRestart,
            (_, true, _) => PartState.On,
            _ => PartState.Off,
        };
        return restart;
    }
}

/// <summary>Pretends to repair, so that the review and its result can be seen.</summary>
internal sealed class DemoRepair(RepairKind kind) : IRepair
{
    private bool _done;

    public RepairKind Kind => kind;

    public StepState Look() => new(_done ? "done" : "before", _done ? RepairInfo.Of(kind).Result : kind switch
    {
        RepairKind.Network => "Wi-Fi: own DNS servers, Proxy on",
        RepairKind.WindowsFiles => "No damage on record",
        RepairKind.WinGet => "Answers",
        _ => "In use",
    });

    public bool IsDone(StepState before, StepState now) => _done;

    public string? WhyNot() => null;

    public string? Save() => RepairInfo.Of(kind).Reversibility == Reversibility.None ? null : "before";

    public StepOutcome Run(string? saved, IProgress<string> activity, CancellationToken cancellation)
    {
        activity.Report("Working");
        _done = true;
        return new StepOutcome(saved, "Done in the demo. Nothing on this PC was touched.");
    }

    public void PutBack(string saved, IProgress<string> activity, CancellationToken cancellation) => _done = false;
}

internal sealed class DemoNameServers : INameServers
{
    private readonly Dictionary<string, NameServerSetup> _stored = new() { ["wifi"] = new("", ""), ["cable"] = new("192.0.2.53", "") };

    public bool HasAdminRights { get; set; } = true;
    public bool IsManaged { get; set; }
    public bool HasRules => false;

    /// <summary>What the check after a change finds.</summary>
    public bool Works { get; set; } = true;

    public NameServerSetup? Read(string adapterId) => _stored.GetValueOrDefault(adapterId);

    public void Write(string adapterId, NameServerSetup setup) => _stored[adapterId] = setup;

    public bool? Answers(string adapterId, NameServerSetup servers, CancellationToken cancellation) => adapterId == "wifi" ? Works : null;
}
