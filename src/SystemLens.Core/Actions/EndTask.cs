namespace SystemLens.Core.Actions;

/// <summary>One process of this moment. Windows uses numbers again, so the start time belongs to it.</summary>
/// <param name="StartedAt">As Windows counts it, in steps of 100 nanoseconds.</param>
public sealed record RunningProcess(int Id, long StartedAt, string Name);

public enum EndWay
{
    /// <summary>Asks the windows to close, and ends what is left after a short wait.</summary>
    AskFirst,

    /// <summary>Ends it without asking. What was not saved is lost.</summary>
    AtOnce,
}

/// <summary>Ends an app or a process. There is no undo.</summary>
/// <param name="Name">What people call it.</param>
public sealed record EndTaskStep(string Name, IReadOnlyList<RunningProcess> Processes, EndWay Way) : PlanStep
{
    public override string Title => "End task";
    public override string Target => Name + (Processes.Count == 1 ? $" (ID {Processes[0].Id})" : $" ({Processes.Count} processes)");
    public override string ProposedState => "Ended";
}

/// <summary>Ends the taskbar and the desktop. Windows, or else SystemLens, starts them again.</summary>
public sealed record RestartExplorerStep : PlanStep
{
    public override string Title => "Restart Windows Explorer";
    public override string Target => "Taskbar, desktop and folder windows";
    public override string ProposedState => "Started again";
}

/// <summary>What Windows can do with processes. Behind an interface, so that tests and the demo never end a real one.</summary>
public interface ITaskControl
{
    /// <summary>Those that still run.</summary>
    IReadOnlyList<RunningProcess> Running(IReadOnlyList<RunningProcess> processes);

    /// <summary>Why ending this would harm Windows or SystemLens itself. Null when it would not.</summary>
    string? WhyProtected(RunningProcess process);

    /// <summary>With them, a refusal is final.</summary>
    bool HasAdminRights { get; }

    /// <summary>Asks the windows of these processes to close. False when there is none that responds.</summary>
    bool AskToClose(IReadOnlyList<RunningProcess> processes);

    /// <summary>One that hangs does not count, because it cannot ask about unsaved work.</summary>
    bool HasOpenWindow(IReadOnlyList<RunningProcess> processes);

    /// <summary>Ends it without asking. Does nothing when it is gone already.</summary>
    /// <exception cref="UnauthorizedAccessException">Windows does not allow it.</exception>
    void End(RunningProcess process);

    /// <summary>The process that shows the taskbar and the desktop. Null when there is none.</summary>
    RunningProcess? Shell();

    void StartShell();
}

public sealed class EndTaskStepHandler(ITaskControl tasks, TimeSpan? patience = null) : IStepHandler
{
    public const string NeedsRights = "Windows allows this only with administrator rights.";
    public const string Never = "Windows protects it, also from administrators.";
    public const string StillOpen = "Its window is still open. It may be asking whether to save your work.";
    private const string Running = "running";
    private const string Ended = "ended";
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(25);

    /// <summary>How long an app gets to close by itself. Long enough for most, and short enough to feel immediate.</summary>
    private readonly TimeSpan _patience = patience ?? TimeSpan.FromSeconds(1.5);

    public Type StepType => typeof(EndTaskStep);

    public StepState Observe(PlanStep step) => Left(step).Length > 0 ? new StepState(Running, "Running") : new StepState(Ended, "Ended");

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == Ended;

    public string? Refuse(PlanStep step) => Left(step).Select(tasks.WhyProtected).FirstOrDefault(r => r is not null);

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var end = (EndTaskStep)step;
        RunningProcess[] left = Left(step);
        bool asked = end.Way == EndWay.AskFirst && tasks.AskToClose(left);
        if (asked)
        {
            activity.Report("Closing");
            Wait(() => Left(step).Length == 0, _patience);
            left = Left(step);
            if (left.Length > 0 && tasks.HasOpenWindow(left))
            {
                throw new InvalidOperationException(StillOpen);
            }
        }

        if (left.Length == 0)
        {
            return new StepOutcome(null, "It closed by itself.");
        }

        int refused = 0;
        foreach (RunningProcess process in left)
        {
            try
            {
                tasks.End(process);
            }
            catch (UnauthorizedAccessException)
            {
                refused++;
            }
        }

        if (refused == left.Length)
        {
            throw new UnauthorizedAccessException(tasks.HasAdminRights ? Never : NeedsRights);
        }

        Wait(() => Left(step).Length <= refused, TimeSpan.FromSeconds(3));
        return refused > 0 ? throw new StoppedHalfwayException($"{left.Length - refused} of {left.Length} processes ended. {(tasks.HasAdminRights ? Never : NeedsRights)}")
            : new StepOutcome(null, asked ? "It did not close by itself, so it was ended." : "Ended.");
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) =>
        throw new NotSupportedException("An ended task cannot be put back. Open the app again.");

    private RunningProcess[] Left(PlanStep step) => [.. tasks.Running(((EndTaskStep)step).Processes)];

    internal static void Wait(Func<bool> done, TimeSpan most)
    {
        long start = Environment.TickCount64;
        while (!done() && Environment.TickCount64 - start < most.TotalMilliseconds)
        {
            Thread.Sleep(Look);
        }
    }
}

public sealed class RestartExplorerStepHandler(ITaskControl tasks, TimeSpan? patience = null) : IStepHandler
{
    private const string None = "none";
    private readonly TimeSpan _patience = patience ?? TimeSpan.FromSeconds(4);

    public Type StepType => typeof(RestartExplorerStep);

    public StepState Observe(PlanStep step) => tasks.Shell() is { } shell ? new StepState($"{shell.Id}/{shell.StartedAt}", "Running") : new StepState(None, "Not running");

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token != None && state.Token != step.Before.Token;

    public string? Refuse(PlanStep step) => null;

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        RunningProcess? before = tasks.Shell();
        if (before is not null)
        {
            tasks.End(before);
        }

        bool IsBack() => tasks.Shell() is { } now && now != before;
        EndTaskStepHandler.Wait(IsBack, _patience);
        if (!IsBack())
        {
            tasks.StartShell(); // Windows usually does this by itself.
            EndTaskStepHandler.Wait(IsBack, _patience);
        }

        return new StepOutcome(null);
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) => throw new NotSupportedException("There is nothing to put back.");
}
