using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace SystemLens.Core.Actions;

public enum TuneKind
{
    /// <summary>A <see cref="Telemetry.ProcessPriority"/>.</summary>
    Priority,

    /// <summary>1 when it runs in the thrifty way, 0 when Windows decides, 2 when the app itself asked never to run that way. The last one is only read and put back.</summary>
    Efficiency,

    /// <summary>One bit for each processor thread that it may use.</summary>
    Processors,
}

/// <summary>Changes how Windows runs these processes, until they end.</summary>
/// <param name="Name">What people call the app.</param>
public sealed record TuneStep(string Name, IReadOnlyList<RunningProcess> Processes, TuneKind Kind, long Value) : PlanStep
{
    public override string Title => Kind switch { TuneKind.Priority => "Priority", TuneKind.Efficiency => "Efficiency mode", _ => "Processors it may use" };
    public override string Target => $"{Name}: {Title.ToLowerInvariant()}";
    public override string ProposedState => TuneStepHandler.Say(Kind, Value);
    public override string RestoredText => "Put back as it was.";
}

/// <summary>What Windows lets one set for a process. Behind an interface, so that tests and the demo never change a real one.</summary>
public interface IProcessTuner
{
    /// <summary>How many processor threads can be chosen from. Zero when Windows does not allow a choice here.</summary>
    int Processors { get; }

    /// <summary>Null when it is gone or Windows does not say.</summary>
    long? Get(RunningProcess process, TuneKind kind);

    /// <summary>Whether Windows would allow a change. Asking changes nothing.</summary>
    bool MayChange(RunningProcess process);

    /// <exception cref="UnauthorizedAccessException">Windows does not allow it.</exception>
    void Set(RunningProcess process, TuneKind kind, long value);
}

public sealed class TuneStepHandler(ITaskControl tasks, IProcessTuner tuner) : IStepHandler
{
    public const string Kept = "Windows needs it to run, or it is SystemLens itself, so it stays as it is.";
    private const string Gone = "gone";

    public Type StepType => typeof(TuneStep);

    /// <summary>The state is about the values, so that it stays the same when one of many processes ends meanwhile.</summary>
    public StepState Observe(PlanStep step)
    {
        var tune = (TuneStep)step;
        long?[] values = [.. tasks.Running(tune.Processes).Select(p => tuner.Get(p, tune.Kind)).Distinct().Order()];
        return values.Length == 0 ? new StepState(Gone, "Ended")
            : new StepState(string.Join(',', values.Select(v => v?.ToString(CultureInfo.InvariantCulture) ?? "?")), values is [{ } one] ? Say(tune.Kind, one) : values is [null] ? "Not known" : "Different in each process");
    }

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == ((TuneStep)step).Value.ToString(CultureInfo.InvariantCulture);

    public string? Refuse(PlanStep step)
    {
        var tune = (TuneStep)step;
        bool isPossible = tune.Kind switch
        {
            TuneKind.Priority => tune.Value is >= (long)Telemetry.ProcessPriority.Idle and <= (long)Telemetry.ProcessPriority.High, // Above that, the mouse and the keyboard could stop.
            TuneKind.Efficiency => tune.Value is 0 or 1,
            _ => tuner.Processors > 0 && tune.Value != 0 && (tune.Value & ~All(tuner.Processors)) == 0,
        };
        return !isPossible ? "This value cannot be set."
            : tasks.Running(tune.Processes) is not { Count: > 0 } left ? "It has ended."
            : left.Any(p => tasks.WhyProtected(p) is not null) ? Kept : null;
    }

    public string? Prepare(PlanStep step)
    {
        var tune = (TuneStep)step;
        return JsonSerializer.Serialize(tasks.Running(tune.Processes).Select(p => (Process: p, Value: tuner.Get(p, tune.Kind))).Where(p => p.Value is not null).ToDictionary(p => Key(p.Process), p => p.Value!.Value));
    }

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var tune = (TuneStep)step;
        string? before = Prepare(step);
        IReadOnlyList<RunningProcess> processes = tasks.Running(tune.Processes);
        int refused = processes.Count(p => !TrySet(p, tune.Kind, tune.Value));
        string why = tasks.HasAdminRights ? EndTaskStepHandler.Never : EndTaskStepHandler.NeedsRights;
        return refused == 0 ? new StepOutcome(before)
            : refused == processes.Count ? throw new UnauthorizedAccessException(why)
            : throw new StoppedHalfwayException($"{processes.Count - refused} of {processes.Count} processes changed. {why}");
    }

    /// <summary>Each process gets back its own earlier value. One that was given another value since is left alone.</summary>
    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var tune = (TuneStep)step;
        Dictionary<string, long> before = JsonSerializer.Deserialize<Dictionary<string, long>>(restoreData) ?? [];
        RunningProcess[] left = [.. tasks.Running(tune.Processes).Where(p => before.ContainsKey(Key(p)))];
        if (left.Length == 0)
        {
            throw new ChangedSinceException("It has ended, and with it the change.");
        }

        RunningProcess[] ours = [.. left.Where(p => tuner.Get(p, tune.Kind) == tune.Value)];
        if (ours.Length == 0)
        {
            throw new ChangedSinceException("It was changed again since.");
        }

        if (ours.Count(p => !TrySet(p, tune.Kind, before[Key(p)])) is > 0 and var refused)
        {
            throw new UnauthorizedAccessException($"{refused} of {ours.Length} processes could not be put back. {(tasks.HasAdminRights ? EndTaskStepHandler.Never : EndTaskStepHandler.NeedsRights)}");
        }
    }

    public static long All(int processors) => processors >= 64 ? -1 : (1L << processors) - 1;

    public static string Say(TuneKind kind, long value) => kind switch
    {
        TuneKind.Priority => Say((Telemetry.ProcessPriority)value),
        TuneKind.Efficiency => value == 1 ? "On" : "Off",
        _ => BitOperations.PopCount((ulong)value) is 1 ? $"Only number {BitOperations.TrailingZeroCount((ulong)value)}" : $"{BitOperations.PopCount((ulong)value)} processor threads",
    };

    public static string Say(Telemetry.ProcessPriority priority) => priority switch
    {
        Telemetry.ProcessPriority.Idle => "Low",
        Telemetry.ProcessPriority.BelowNormal => "Below normal",
        Telemetry.ProcessPriority.Normal => "Normal",
        Telemetry.ProcessPriority.AboveNormal => "Above normal",
        Telemetry.ProcessPriority.High => "High",
        Telemetry.ProcessPriority.Realtime => "Realtime",
        _ => "Not known",
    };

    private static string Key(RunningProcess process) => string.Create(CultureInfo.InvariantCulture, $"{process.Id}/{process.StartedAt}");

    private bool TrySet(RunningProcess process, TuneKind kind, long value)
    {
        try
        {
            tuner.Set(process, kind, value);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
