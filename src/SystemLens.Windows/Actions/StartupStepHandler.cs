using SystemLens.Core.Actions;
using SystemLens.Core.Machine;
using SystemLens.Windows.Machine;

namespace SystemLens.Windows.Actions;

/// <summary>Switches a startup entry on or off through the same record Task Manager uses. The entry itself is never edited.</summary>
public sealed class StartupStepHandler(IStartupApprovals approvals, TimeProvider? time = null) : IStepHandler
{
    private const string NoRecord = "none";
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public Type StepType => typeof(StartupStep);

    public StepState Observe(PlanStep step)
    {
        var startup = (StartupStep)step;
        if (!approvals.EntryExists(startup.Source, startup.Name))
        {
            return new StepState("missing", "No longer a startup entry");
        }

        byte[]? value = approvals.Read(startup.Source, startup.Name);
        return new StepState(Encode(value), StartupApproval.IsEnabled(value) ? "On" : "Off");
    }

    public bool IsSatisfied(PlanStep step, StepState state) =>
        state.Token != "missing" && StartupApproval.IsEnabled(Decode(state.Token)) == ((StartupStep)step).Enable;

    public string? Refuse(PlanStep step) =>
        ((StartupStep)step).Source is StartupSource.UserRegistry or StartupSource.UserFolder
            ? null
            : "This entry applies to every user of the PC and needs administrator rights, which SystemLens does not use yet.";

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var startup = (StartupStep)step;
        byte[]? before = approvals.Read(startup.Source, startup.Name);
        approvals.Write(startup.Source, startup.Name, startup.Enable ? StartupApproval.Enabled() : StartupApproval.Disabled(_time.GetUtcNow()));
        return new StepOutcome(Encode(before));
    }

    public void Restore(PlanStep step, string restoreData)
    {
        var startup = (StartupStep)step;
        if (!IsSatisfied(step, Observe(step)))
        {
            throw new InvalidOperationException("The entry was changed or removed after SystemLens changed it.");
        }

        approvals.Write(startup.Source, startup.Name, Decode(restoreData));
    }

    private static string Encode(byte[]? value) => value is null ? NoRecord : Convert.ToHexString(value);

    private static byte[]? Decode(string token) => token == NoRecord ? null : Convert.FromHexString(token);
}
