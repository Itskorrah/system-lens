using SystemLens.Core.Actions;

namespace SystemLens.Core.Services;

/// <summary>Starts or stops one service until Windows restarts or something else changes it. How it starts with Windows stays as it is.</summary>
public sealed record ServiceStep(string Name, string DisplayName, bool Run) : PlanStep
{
    /// <summary>It stops and starts again within one plan.</summary>
    public bool IsPartOfRestart { get; init; }

    public override string Title => Run ? "Start" : "Stop";
    public override string Target => $"{DisplayName} ({Name})";
    public override string ProposedState => Run ? "Running" : "Stopped";
    public override string RestoredText => Run ? "Stopped again." : "Started again.";

    public override bool IsTakenBackBy(PlanStep later) => IsPartOfRestart && !Run && later is ServiceStep { Run: true } start && start.Name == Name;
}

public sealed class ServiceStepHandler(IServiceControl services, TimeSpan? patience = null) : IStepHandler
{
    public const string NeedsRights = EndTaskStepHandler.NeedsRights;
    public static readonly StepState Stopped = new("stopped", "Stopped");
    public static readonly StepState Running = new("running", "Running");

    /// <summary>Some save a lot before they stop. Windows itself waits about half a minute.</summary>
    private readonly TimeSpan _patience = patience ?? TimeSpan.FromSeconds(35);

    public Type StepType => typeof(ServiceStep);

    public StepState Observe(PlanStep step) => services.Read(((ServiceStep)step).Name)?.State switch
    {
        ServiceState.Running => Running,
        ServiceState.Stopped => Stopped,
        ServiceState.Paused => new StepState("paused", "Paused"),
        null => new StepState("gone", "No longer there"),
        _ => new StepState("changing", "Starting or stopping"),
    };

    public bool IsSatisfied(PlanStep step, StepState state) => state == (((ServiceStep)step).Run ? Running : Stopped);

    public string? Refuse(PlanStep step)
    {
        var change = (ServiceStep)step;
        return services.Read(change.Name) is not { } now ? "It is no longer there."
            : change.Run ? ServiceRules.WhyNotStart(now)
            : services.Read() is { } all ? ServiceRules.WhyNotStop(now, all) : "Windows does not say what needs it.";
    }

    /// <summary>The start in a restart needs no undo: the service ran before.</summary>
    public string? Prepare(PlanStep step) => step is ServiceStep { IsPartOfRestart: true, Run: true } ? null : step.Before.Token;

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var change = (ServiceStep)step;
        cancellation.ThrowIfCancellationRequested();
        Set(change.Name, change.Run, activity);
        return new StepOutcome(Prepare(step), change.Run ? "It runs." : "It has stopped.");
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        var change = (ServiceStep)step;
        cancellation.ThrowIfCancellationRequested();
        if (IsSatisfied(change with { Run = !change.Run }, Observe(step)))
        {
            return; // Windows or somebody else was faster.
        }

        if (Refuse(change with { Run = !change.Run }) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        Set(change.Name, !change.Run, activity);
    }

    private void Set(string name, bool run, IProgress<string> activity)
    {
        if (!services.MayChange)
        {
            throw new UnauthorizedAccessException(NeedsRights);
        }

        activity.Report(run ? "Starting" : "Stopping");
        if (run)
        {
            services.Start(name);
        }
        else
        {
            services.Stop(name);
        }

        ServiceState wanted = run ? ServiceState.Running : ServiceState.Stopped;
        EndTaskStepHandler.Wait(() => services.Read(name)?.State == wanted, _patience);
        if (services.Read(name) is { } now && now.State != wanted)
        {
            throw new InvalidOperationException(now.State is ServiceState.Starting or ServiceState.Stopping ? "It needs longer than expected, and may still get there."
                : run ? "It stopped again by itself." : "It kept running.");
        }
    }
}
