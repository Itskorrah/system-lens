using SystemLens.Core.Actions;

namespace SystemLens.Core.Repair;

public enum RepairKind { Network, WindowsUpdate, WindowsFiles, WinGet }

/// <summary>One repair that SystemLens can do. Each is a fixed piece of code. There is none that runs a command.</summary>
public interface IRepair
{
    RepairKind Kind { get; }

    /// <summary>Changes nothing.</summary>
    StepState Look();

    /// <summary>Whether what is there now is what the repair was meant to reach.</summary>
    bool IsDone(StepState before, StepState now);

    string? WhyNot();

    /// <summary>What undo needs, written down before the repair. Null when it cannot be undone.</summary>
    string? Save();

    StepOutcome Run(string? saved, IProgress<string> activity, CancellationToken cancellation);

    void PutBack(string saved, IProgress<string> activity, CancellationToken cancellation);
}

/// <summary>What the user reads about a repair before it starts.</summary>
/// <param name="Loses">What is lost or stops for a while. Never empty.</param>
/// <param name="Undo">How to get back, or why that is not possible.</param>
public sealed record RepairInfo(RepairKind Kind, string Name, string When, string Does, IReadOnlyList<string> Loses, string Undo, Reversibility Reversibility, string Result)
{
    public bool NeedsRights { get; init; } = true;
    public bool UsesInternet { get; init; }

    /// <summary>What to try when it did not help.</summary>
    public required string Otherwise { get; init; }

    public static IReadOnlyList<RepairInfo> All { get; } =
    [
        new(RepairKind.Network, "Reset network settings", "Websites do not open although others in the same network can open them, or an old program left its settings behind.",
            "Lets your router give the address and the name server again, turns off a proxy, clears the stored name lookups and asks the router for a fresh address.",
            ["A fixed address, gateway and DNS server of your network adapters are no longer used.", "The connection stops for a few seconds, so finish downloads and calls first.", "A proxy that you entered is turned off. A PC from work or school may need it.", "Wi-Fi passwords, VPNs and virtual adapters stay as they are."],
            "Undo puts back the addresses, the DNS servers and the proxy. What was in the stored lookups fills up again by itself.", Reversibility.Full, "Automatic")
        {
            Otherwise = "Windows has a stronger reset, which also removes the adapters and VPNs and sets them up again. It cannot be undone.",
        },
        new(RepairKind.WindowsUpdate, "Reset Windows Update", "Updates fail again and again with the same error, or the search never ends.",
            "Stops the services of Windows Update, puts its downloads and its list aside so that it starts with empty ones, and starts the services again.",
            ["The update history in Windows Settings is empty afterwards. The updates themselves stay installed.", "Updates that were already downloaded are downloaded again.", "The old files stay on the drive until the next reset, so that you can undo it. They can take some gigabytes."],
            "Undo puts the old downloads, list and history back. What Windows Update collected since then is deleted.", Reversibility.Full, "Starts anew")
        {
            Otherwise = "Try the repair of the Windows files next, because updates need them. Then look up the error code that Windows Update shows.",
        },
        new(RepairKind.WindowsFiles, "Check and repair Windows files", "Parts of Windows itself fail, such as Settings, the Start menu or updates.",
            "Windows compares its store of original files with what they should be, and replaces damaged ones. If nothing is damaged, nothing changes.",
            ["It can take from a few minutes to over half an hour, and the PC is slower meanwhile.", "If something is damaged, Windows downloads the replacement from Windows Update.", "Your files, apps and settings stay."],
            "A repair cannot be undone. Damaged files would be of no use anyway.", Reversibility.None, "No damage found")
        {
            UsesInternet = true,
            Otherwise = "This repairs the originals. Windows gives programs no way to compare the files in use with them, so step 4 under By hand does that.",
        },
        new(RepairKind.WinGet, "Repair WinGet", "Searching, installing or updating apps in SystemLens says that WinGet is missing or does not answer.",
            "Registers Microsoft’s App Installer, which WinGet belongs to, again from the copy on this PC.",
            ["Windows of App Installer are closed.", "Your apps stay."],
            "There is nothing to undo, because the same version is set up again.", Reversibility.None, "Answers")
        {
            NeedsRights = false,
            Otherwise = "Get App Installer from the Microsoft Store. That also brings the newest version.",
        },
    ];

    public static RepairInfo Of(RepairKind kind) => All.First(r => r.Kind == kind);
}

public sealed record RepairStep(RepairKind Kind, string Name, string Effect) : PlanStep
{
    public override string Title => "Repair";
    public override string Target => Name;
    public override string ProposedState => RepairInfo.Of(Kind).Result;
}

public sealed class RepairStepHandler(IReadOnlyList<IRepair> repairs) : IStepHandler
{
    public const string NeedsRights = "This repair needs administrator rights.";
    private const string Unknown = "This version of SystemLens does not know the repair.";

    public Type StepType => typeof(RepairStep);

    public StepState Observe(PlanStep step) => Find(step)?.Look() ?? new StepState("unknown", "Not known");

    public bool IsSatisfied(PlanStep step, StepState state) => Find(step)?.IsDone(step.Before, state) == true;

    public string? Refuse(PlanStep step) => Find(step) is { } repair ? repair.WhyNot() : Unknown;

    /// <summary>What was written to the journal last. The repair has to use the same, or undo would look for something else.</summary>
    private (PlanStep? Step, string? Saved) _prepared;

    public string? Prepare(PlanStep step)
    {
        string? saved = Find(step)?.Save();
        _prepared = (step, saved);
        return saved;
    }

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        IRepair repair = Find(step) ?? throw new InvalidOperationException(Unknown);
        cancellation.ThrowIfCancellationRequested();
        return repair.Run(ReferenceEquals(_prepared.Step, step) ? _prepared.Saved : throw new InvalidOperationException("The repair was not prepared."), activity, cancellation);
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        (Find(step) ?? throw new InvalidOperationException(Unknown)).PutBack(restoreData, activity, cancellation);
    }

    private IRepair? Find(PlanStep step) => repairs.FirstOrDefault(r => r.Kind == ((RepairStep)step).Kind);
}
