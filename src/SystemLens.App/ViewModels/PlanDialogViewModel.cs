using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;

namespace SystemLens.App.ViewModels;

public enum PlanPhase { Review, Running, Done }

public sealed partial class PlanStepViewModel(int index, PlanStep step, string before, string after) : ObservableObject
{
    public int Index { get; } = index;
    public string Target { get; } = step.Target;
    public string Before { get; } = before;
    public string After { get; } = after;
    public string? KeptCopy { get; } = step is RecycleStep { KeptCopyPath: { } kept } ? "Keeping " + kept : null;

    [ObservableProperty]
    public partial StepResult? Result { get; set; }

    [ObservableProperty]
    public partial string Outcome { get; set; } = "";

    [ObservableProperty]
    public partial bool IsProblem { get; set; }

    partial void OnResultChanged(StepResult? value)
    {
        Outcome = value is null ? "" : value.Status switch
        {
            StepStatus.Succeeded => "Done",
            StepStatus.AlreadyDone => "Nothing to do",
            StepStatus.Restored => "Put back",
            StepStatus.NotRun => "Not started",
            _ => value.Message,
        };
        IsProblem = value?.Status is StepStatus.Failed or StepStatus.Unverified or StepStatus.SkippedChanged;
    }
}

/// <summary>Shows exactly what will change, runs only that, and reports what happened. Used for changes and for undoing them.</summary>
public sealed partial class PlanDialogViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly Action<ActionRun?> _closed;
    private readonly ActionRun? _restoring;
    private readonly string _reviewedFingerprint;
    private readonly CancellationTokenSource _cancel = new();
    private ActionRun? _finished;

    public PlanDialogViewModel(AppServices services, ProposedPlan proposed, string confirmLabel, Action<ActionRun?> closed)
    {
        _services = services;
        _closed = closed;
        Plan = proposed.Plan;
        _reviewedFingerprint = Plan.Fingerprint;
        ConfirmLabel = confirmLabel;
        LeftOut = [.. proposed.LeftOut.Select(l => l.Target + ": " + l.Reason)];
        Steps = [.. Plan.Steps.Select((s, i) => new PlanStepViewModel(i, s, s.Before.Description, s.ProposedState))];
        Title = Plan.Title;
        Why = Plan.Why;
    }

    public PlanDialogViewModel(AppServices services, ActionRun restoring, Action<ActionRun?> closed)
    {
        _services = services;
        _closed = closed;
        _restoring = restoring;
        Plan = restoring.Plan;
        _reviewedFingerprint = "";
        IReadOnlyList<StepRecord> undoable = [.. restoring.Steps.Where(s => s.Result is { RestoreData: not null, Status: StepStatus.Succeeded or StepStatus.Unverified })];
        ConfirmLabel = undoable.Count == 1 ? "Put it back" : $"Put {Format.Count(undoable.Count)} items back";
        Steps = [.. undoable.Select(s => new PlanStepViewModel(s.Index, s.Step, s.Step.ProposedState, s.Step.Before.Description))];
        Title = "Undo: " + Plan.Title;
        Why = "This reverses only what SystemLens changed at " + When.Text(restoring.StartedAt) + ". If something has changed since, that item is left alone.";
    }

    public ActionPlan Plan { get; }
    public string Title { get; }
    public string Why { get; }
    public string ConfirmLabel { get; }
    public IReadOnlyList<string> LeftOut { get; } = [];
    public ObservableCollection<PlanStepViewModel> Steps { get; }
    public bool IsRestore => _restoring is not null;
    public bool CanConfirm => Steps.Count > 0;
    public string StepCount => Format.Plural(Steps.Count, "change", "changes");
    public string Privileges => Plan.RequiresAdmin ? "Needs administrator rights." : "Does not need administrator rights.";
    public string Restart => Plan.RequiresRestart ? "Takes effect after a restart." : "No restart needed.";

    [ObservableProperty]
    public partial PlanPhase Phase { get; private set; }

    [ObservableProperty]
    public partial int Completed { get; private set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial bool OfferRecycleBin { get; private set; }

    [RelayCommand]
    public async Task ConfirmAsync()
    {
        if (Phase != PlanPhase.Review || !CanConfirm)
        {
            return;
        }

        Phase = PlanPhase.Running;
        var progress = new Progress<StepRecord>(Show);
        try
        {
            _finished = _restoring is null
                ? await _services.Executor.RunAsync(Plan.Approve(_reviewedFingerprint), progress, _cancel.Token)
                : await _services.Executor.RestoreAsync(_restoring, progress, _cancel.Token);
            foreach (StepRecord record in _finished.Steps)
            {
                Show(record);
            }

            Summary = Summarise(_finished);
            OfferRecycleBin = !IsRestore && !_services.IsDemo && _finished.Steps.Any(s => s is { Step: RecycleStep, Result.Status: StepStatus.Succeeded });
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or Microsoft.Data.Sqlite.SqliteException)
        {
            Summary = "Nothing was changed. " + ex.Message;
        }

        Phase = PlanPhase.Done;
    }

    /// <summary>Before running this closes the dialog. While running it stops after the current item.</summary>
    [RelayCommand]
    public void Cancel()
    {
        if (Phase == PlanPhase.Running)
        {
            _cancel.Cancel();
        }
        else
        {
            _closed(_finished);
        }
    }

    [RelayCommand]
    public void OpenRecycleBin() => WindowsLinks.OpenRecycleBin();

    private void Show(StepRecord record)
    {
        if (Steps.FirstOrDefault(s => s.Index == record.Index) is { } step)
        {
            step.Result = record.Result;
            Completed = Steps.Count(s => s.Result is not null and not { Status: StepStatus.NotRun });
        }
    }

    private string Summarise(ActionRun run)
    {
        if (IsRestore)
        {
            int restored = Steps.Count(s => s.Result?.Status == StepStatus.Restored);
            return restored == Steps.Count ? "Everything is back as it was." : $"{Format.Count(restored)} of {Format.Count(Steps.Count)} put back. The others explain why below.";
        }

        int done = run.Steps.Count(s => s.Result.Status is StepStatus.Succeeded or StepStatus.AlreadyDone);
        return run.Status switch
        {
            RunStatus.Completed => run.Steps.Count == 1 ? "Done and checked." : $"All {Format.Count(run.Steps.Count)} changes were made and checked.",
            RunStatus.Cancelled => $"Stopped. {Format.Count(done)} of {Format.Count(run.Steps.Count)} changes were made before that.",
            RunStatus.Failed => "Nothing was changed. The reason is below.",
            _ => $"{Format.Count(done)} of {Format.Count(run.Steps.Count)} changes were made. The others explain why below.",
        };
    }
}
