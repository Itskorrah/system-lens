using SystemLens.Core.Actions;
using SystemLens.Core.Machine;
using SystemLens.Windows.Machine;

namespace SystemLens.Windows.Actions;

/// <summary>Switches a startup entry on or off through the same record Task Manager uses. The entry itself is never edited.</summary>
/// <param name="isAdministrator">Entries of all users can be changed only then.</param>
public sealed class StartupStepHandler(IStartupApprovals approvals, TimeProvider? time = null, bool isAdministrator = false) : IStepHandler
{
    private const string NoRecord = "none";
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public Type StepType => typeof(StartupStep);

    public StepState Observe(PlanStep step)
    {
        var startup = (StartupStep)step;
        if (approvals.Find(startup.Source, startup.Name) is not { } target)
        {
            return new StepState("missing", "No longer a startup entry");
        }

        byte[]? value = approvals.Read(startup.Source, startup.Name);
        return new StepState(Encode(value) + "|" + target.Stamp, StartupApproval.IsEnabled(value) ? "On" : "Off");
    }

    public bool IsSatisfied(PlanStep step, StepState state) =>
        state.Token != "missing" && StartupApproval.IsEnabled(Decode(state.Token.Split('|')[0])) == ((StartupStep)step).Enable;

    public string? Refuse(PlanStep step)
    {
        var startup = (StartupStep)step;
        return !isAdministrator && startup.Source is not (StartupSource.UserRegistry or StartupSource.UserFolder)
            ? "This entry applies to every user of the PC, so changing it needs administrator rights."
            : approvals.Find(startup.Source, startup.Name) is { } target && target.Command != startup.Command
                ? "This entry now runs something else. Open Startup apps again to see the current one."
                : null;
    }

    /// <summary>What <see cref="Observe"/> saw starts with the exact record, so the reviewed state is what undo needs.</summary>
    public string? Prepare(PlanStep step) => step.Before.Token.Split('|')[0];

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var startup = (StartupStep)step;
        byte[]? before = approvals.Read(startup.Source, startup.Name);
        approvals.Write(startup.Source, startup.Name, startup.Enable ? StartupApproval.Enabled() : StartupApproval.Disabled(_time.GetUtcNow()));
        return new StepOutcome(Encode(before));
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        var startup = (StartupStep)step;
        StepState now = Observe(step);
        if (now.Token == step.Before.Token)
        {
            return; // It never changed, for example because SystemLens was cut off just before, or someone was faster.
        }

        if (!IsSatisfied(step, now))
        {
            throw new InvalidOperationException("The entry was changed or removed after SystemLens changed it.");
        }

        approvals.Write(startup.Source, startup.Name, Decode(restoreData));
    }

    private static string Encode(byte[]? value) => value is null ? NoRecord : Convert.ToHexString(value);

    private static byte[]? Decode(string token) => token == NoRecord ? null : Convert.FromHexString(token);
}
