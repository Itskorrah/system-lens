using System.Text.Json.Serialization;

namespace SystemLens.Core.Actions;

public enum StepStatus
{
    NotRun,
    /// <summary>Written to the journal before the change. Seeing it later means SystemLens stopped mid-step.</summary>
    Started,
    Succeeded,
    /// <summary>The target is no longer as reviewed, so nothing was done to it.</summary>
    SkippedChanged,
    Failed,
    /// <summary>The change was requested without an error, but checking afterwards did not confirm it.</summary>
    Unverified,
    Restored,
}

/// <param name="RestoreData">Opaque data the same handler needs to undo the step. Null when it cannot be undone.</param>
public sealed record StepResult(StepStatus Status, string Message, string? RestoreData = null, StepState? After = null)
{
    /// <summary>Includes a step that a crash cut off, if its undo data was written down before the change.</summary>
    [JsonIgnore]
    public bool CanRestore => RestoreData is not null && Status is StepStatus.Succeeded or StepStatus.Unverified or StepStatus.Started;
}

public sealed record StepRecord(int Index, PlanStep Step, StepResult Result);

public enum RunStatus { Running, Completed, Partial, Failed, Cancelled, Interrupted }

public sealed record ActionRun
{
    public required Guid Id { get; init; }
    public required ActionPlan Plan { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public required RunStatus Status { get; init; }
    public required IReadOnlyList<StepRecord> Steps { get; init; }

    /// <summary>Set when a change happened but its record could not be saved. Undo then only works from this object.</summary>
    public string? RecordProblem { get; init; }

    /// <summary>False when the record is damaged or comes from another version. Then only its title and time are known.</summary>
    public bool IsReadable { get; init; } = true;

    public bool CanRestore => Steps.Any(s => s.Result.CanRestore);
}

/// <summary>Someone changed the target after SystemLens did, so it is left as it is.</summary>
public sealed class ChangedSinceException(string message) : InvalidOperationException(message);

/// <summary>A step was cut off after it had changed something. The message says what is done and what is not.</summary>
public sealed class StoppedHalfwayException(string message, Exception? cause = null) : IOException(message, cause);

/// <param name="RestoreData">What the handler needs to undo the step, or null when it cannot be undone.</param>
/// <param name="Note">Something the user still has to know, such as a restart that finishes the change.</param>
public sealed record StepOutcome(string? RestoreData, string? Note = null);

/// <summary>Knows how to look at, change and undo one kind of step.</summary>
public interface IStepHandler
{
    Type StepType { get; }

    /// <summary>Reads the current state. Must not change anything.</summary>
    StepState Observe(PlanStep step);

    /// <summary>True when the observed state is what the step wants.</summary>
    bool IsSatisfied(PlanStep step, StepState state);

    /// <summary>Checks that belong to the step beyond its own state. Returns a reason to refuse, or null.</summary>
    string? Refuse(PlanStep step);

    /// <summary>
    /// The undo data as far as it is known before the change. It is written to the journal first, so that a crash in the
    /// middle of the step does not lose the earlier state. Null when only the change itself produces it.
    /// </summary>
    string? Prepare(PlanStep step) => null;

    /// <summary>
    /// Makes the change. Throws on failure, and throws <see cref="OperationCanceledException"/> only when nothing was changed.
    /// Throws <see cref="StoppedHalfwayException"/> when it knows exactly which part was done.
    /// Long steps say what they are doing through <paramref name="activity"/>.
    /// </summary>
    StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation);

    /// <summary>
    /// Puts back the earlier state. Throws when that is no longer possible, leaving things as they are, and throws
    /// <see cref="OperationCanceledException"/> only when nothing was put back.
    /// </summary>
    void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation);
}

/// <summary>Knows before the move whether Windows would use the Recycle Bin.</summary>
public interface IRecycleHandler : IStepHandler
{
    /// <summary>Asks Windows without changing anything. Null when Windows gives no answer.</summary>
    bool? GoesToBin(string path);
}

/// <summary>Looks at an item once, so that its state and its numbers in the review belong together.</summary>
public interface IDeleteHandler : IStepHandler
{
    /// <summary>The step for this item as it is now, or null when nothing is there.</summary>
    DeleteStep? Look(string path);
}

/// <summary>Durable record of runs. Every call must be on disk before it returns.</summary>
public interface IActionJournal
{
    void Begin(ActionRun run);
    void RecordStep(Guid runId, StepRecord step);
    void Finish(Guid runId, RunStatus status, DateTimeOffset at);
    IReadOnlyList<ActionRun> Recent(int count);
}

/// <summary>The single path through which SystemLens changes anything outside its own data folder.</summary>
/// <param name="atOnce">How many plans may run at the same time. More than one only for plans that cannot get in each other's way.</param>
public sealed class ActionExecutor(IEnumerable<IStepHandler> handlers, IActionJournal journal, TimeProvider? time = null, int atOnce = 1) : IDisposable
{
    /// <summary>How the message of a step begins when it was changed and an undo could not put it back.</summary>
    public const string UndoFailed = "Undo did not finish. ";

    /// <summary>How the message of a step begins when a newer choice was kept instead of putting back the earlier state.</summary>
    public const string LeftAlone = "Not put back. ";

    private readonly Dictionary<Type, IStepHandler> _handlers = handlers.ToDictionary(h => h.StepType);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _turns = new(atOnce, atOnce);

    public void Dispose() => _turns.Dispose();

    public async Task<ActionRun> RunAsync(ApprovedPlan approved, IProgress<StepRecord>? progress, CancellationToken cancellation)
    {
        ActionPlan plan = approved.Plan;
        foreach (PlanStep step in plan.Steps)
        {
            _ = HandlerFor(step); // Fail before the first change, not in the middle.
        }

        await _turns.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Run(plan, progress, cancellation), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _turns.Release();
        }
    }

    /// <summary>Undoes the steps of an earlier run that recorded how, newest first. Other steps are untouched.</summary>
    /// <param name="settle">A step whose target was changed since is settled as it is, instead of being kept for another try.</param>
    public async Task<ActionRun> RestoreAsync(ActionRun run, IProgress<StepRecord>? progress, CancellationToken cancellation, bool settle = false)
    {
        await _turns.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Restore(run, progress, settle, cancellation), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _turns.Release();
        }
    }

    /// <summary>How the target of a step is now. Changes nothing.</summary>
    public StepState Observe(PlanStep step) => HandlerFor(step).Observe(step);

    private ActionRun Run(ActionPlan plan, IProgress<StepRecord>? progress, CancellationToken cancellation)
    {
        var records = plan.Steps.Select((s, i) => new StepRecord(i, s, new StepResult(StepStatus.NotRun, "Not started"))).ToArray();
        var run = new ActionRun { Id = Guid.NewGuid(), Plan = plan, StartedAt = _time.GetUtcNow(), Status = RunStatus.Running, Steps = records };
        journal.Begin(run); // Without a record nothing may change, so a failure here stops everything.

        string? recordProblem = null;
        for (int i = 0; i < records.Length && !cancellation.IsCancellationRequested && recordProblem is null; i++)
        {
            PlanStep step = records[i].Step;
            records[i] = records[i] with { Result = RunStep(run.Id, records[i], HandlerFor(step), progress, cancellation) };
            recordProblem = TryRecord(() => journal.RecordStep(run.Id, records[i]));
            progress?.Report(records[i]);
            if (records[i].Result.Status == StepStatus.Succeeded)
            {
                recordProblem = Settle(run.Id, records, i) ?? recordProblem;
            }
        }

        RunStatus status = Summarise(records, cancellation.IsCancellationRequested);
        DateTimeOffset finished = _time.GetUtcNow();
        recordProblem ??= TryRecord(() => journal.Finish(run.Id, status, finished));
        return run with { Steps = records, Status = status, FinishedAt = finished, RecordProblem = recordProblem };
    }

    /// <summary>An earlier step that this one took back has nothing left to undo.</summary>
    private string? Settle(Guid runId, StepRecord[] records, int done)
    {
        string? problem = null;
        for (int i = 0; i < done; i++)
        {
            if (records[i].Result.CanRestore && records[i].Step.IsTakenBackBy(records[done].Step))
            {
                records[i] = records[i] with { Result = records[i].Result with { RestoreData = null } };
                StepRecord settled = records[i];
                problem = TryRecord(() => journal.RecordStep(runId, settled)) ?? problem;
            }
        }

        return problem;
    }

    private StepResult RunStep(Guid runId, StepRecord record, IStepHandler handler, IProgress<StepRecord>? progress, CancellationToken cancellation)
    {
        PlanStep step = record.Step;
        string? prepared = null;
        try
        {
            StepState now = handler.Observe(step);
            if (now.Token != step.Before.Token)
            {
                return new StepResult(StepStatus.SkippedChanged, "Changed since you reviewed it (now: " + now.Description + "). Left alone.", After: now);
            }

            if (handler.Refuse(step) is { } reason)
            {
                return new StepResult(StepStatus.SkippedChanged, reason, After: now);
            }

            prepared = handler.Prepare(step);
            journal.RecordStep(runId, record with { Result = new StepResult(StepStatus.Started, "Started", prepared) });
            var activity = new Relay(text => progress?.Report(record with { Result = new StepResult(StepStatus.Started, text) }));
            return Verify(step, handler, handler.Execute(step, activity, cancellation));
        }
        catch (OperationCanceledException)
        {
            return new StepResult(StepStatus.NotRun, "Stopped before anything was changed.");
        }
        catch (StoppedHalfwayException ex)
        {
            return new StepResult(StepStatus.Unverified, ex.Message, prepared);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            return AfterFailure(step, handler, ex, prepared);
        }
    }

    /// <summary>An error does not prove that nothing happened, so look before saying so.</summary>
    private static StepResult AfterFailure(PlanStep step, IStepHandler handler, Exception failure, string? prepared)
    {
        try
        {
            StepState after = handler.Observe(step);
            if (after.Token != step.Before.Token)
            {
                return new StepResult(StepStatus.Unverified, $"There was an error, but something did change. It is now: {after.Description}. {failure.Message}", prepared, after);
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            return new StepResult(StepStatus.Unverified, "There was an error, and the result could not be checked. " + failure.Message, prepared);
        }

        return new StepResult(StepStatus.Failed, failure.Message);
    }

    private static StepResult Verify(PlanStep step, IStepHandler handler, StepOutcome outcome)
    {
        try
        {
            StepState after = handler.Observe(step);
            return handler.IsSatisfied(step, after)
                ? new StepResult(StepStatus.Succeeded, outcome.Note ?? "Done and checked.", outcome.RestoreData, after)
                : new StepResult(StepStatus.Unverified, "No error was reported, but checking found: " + after.Description + "." + (outcome.Note is null ? "" : " " + outcome.Note), outcome.RestoreData, after);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            // The change happened, so its undo data must survive a failure to look at it afterwards.
            return new StepResult(StepStatus.Unverified, "The change was made but could not be checked: " + ex.Message, outcome.RestoreData);
        }
    }

    private ActionRun Restore(ActionRun run, IProgress<StepRecord>? progress, bool settle, CancellationToken cancellation)
    {
        StepRecord[] records = [.. run.Steps];
        string? recordProblem = null;
        for (int i = records.Length - 1; i >= 0 && !cancellation.IsCancellationRequested; i--)
        {
            StepRecord record = records[i];
            if (record.Result is not { CanRestore: true, RestoreData: { } data })
            {
                continue;
            }

            StepResult result;
            try
            {
                var activity = new Relay(text => progress?.Report(record with { Result = record.Result with { Status = StepStatus.Started, Message = text } }));
                HandlerFor(record.Step).Restore(record.Step, data, activity, cancellation);
                result = new StepResult(StepStatus.Restored, record.Step.RestoredText);
            }
            catch (OperationCanceledException)
            {
                result = record.Result with { Message = "Stopped before anything was put back." };
            }
            catch (ChangedSinceException ex) when (settle)
            {
                result = record.Result with { Message = LeftAlone + ex.Message, RestoreData = null };
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
            {
                // Keep the data and status, so the user can fix the cause and try again.
                result = record.Result with { Message = UndoFailed + ex.Message };
            }

            records[i] = record with { Result = result };
            recordProblem = TryRecord(() => journal.RecordStep(run.Id, records[i])) ?? recordProblem;
            progress?.Report(records[i]);
        }

        return run with { Steps = records, RecordProblem = recordProblem };
    }

    private static string? TryRecord(Action write)
    {
        try
        {
            write();
            return null;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            return ex.Message;
        }
    }

    /// <summary>Unlike Progress of T, this reports at once and in order.</summary>
    private sealed class Relay(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    private IStepHandler HandlerFor(PlanStep step) =>
        _handlers.TryGetValue(step.GetType(), out IStepHandler? handler)
            ? handler
            : throw new NotSupportedException("No handler for " + step.GetType().Name + ".");

    private static RunStatus Summarise(StepRecord[] records, bool cancelled)
    {
        int good = records.Count(r => r.Result.Status == StepStatus.Succeeded);
        return good == records.Length ? RunStatus.Completed
            : cancelled ? RunStatus.Cancelled
            : good == 0 && records.All(r => r.Result.Status != StepStatus.Unverified) ? RunStatus.Failed
            : RunStatus.Partial;
    }
}
