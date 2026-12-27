using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;

namespace SystemLens.App.ViewModels;

public enum PlanPhase { Review, Running, Done }

public sealed partial class PlanStepViewModel(int index, PlanStep step, string before, string after, bool isUndo = false) : ObservableObject
{
    public int Index { get; } = index;
    public string Target { get; } = step.Target;

    [ObservableProperty]
    public partial string Before { get; private set; } = before;

    [ObservableProperty]
    public partial string After { get; private set; } = after;

    [ObservableProperty]
    public partial string? Detail { get; private set; } = step switch
    {
        RecycleStep { KeptCopyPath: { } kept } => "Keeping " + kept,
        MoveStep move => isUndo ? "Back from " + move.Destination : move.IsRename ? "New name: " + System.IO.Path.GetFileName(move.Destination) : "To " + move.Destination,
        StartupStep startup => startup.Command,
        UpdateStep => "From the WinGet catalogue",
        RemoveAppStep remove => isUndo ? "Without the settings and data it had" : "By " + remove.Maker + ". " + remove.Consequence,
        SettingStep setting => isUndo ? null : setting.Effect,
        InstallStep install => $"By {install.Publisher}, from the WinGet catalogue. Licence: {install.License ?? "not stated"}",
        _ => null,
    };

    [ObservableProperty]
    public partial StepResult? Result { get; set; }

    [ObservableProperty]
    public partial string Outcome { get; set; } = "";

    [ObservableProperty]
    public partial bool IsProblem { get; set; }

    /// <summary>What a long step is doing at the moment.</summary>
    [ObservableProperty]
    public partial string Activity { get; set; } = "";

    /// <summary>After an undo in the same dialog, the line shows the way back instead of the change.</summary>
    public void ShowWayBack()
    {
        Before = step.ProposedState;
        After = step.RestoredState;
        Detail = step is SettingStep ? null : Detail; // It says what the change does, which no longer holds.
    }

    partial void OnResultChanged(StepResult? value)
    {
        bool undoFailed = value?.Message.StartsWith(ActionExecutor.UndoFailed, StringComparison.Ordinal) == true;
        Outcome = value is null ? "" : value.Status switch
        {
            StepStatus.Succeeded when !undoFailed => "Done",
            StepStatus.Restored => "Put back",
            StepStatus.NotRun => value.Message,
            _ => value.Message,
        };
        IsProblem = undoFailed || value?.Status is StepStatus.Failed or StepStatus.Unverified or StepStatus.SkippedChanged;
        Activity = value is { Status: StepStatus.Started } ? value.Message : "";
    }
}

/// <summary>Shows exactly what will change, runs only that, and reports what happened. Used for changes and for undoing them.</summary>
public sealed partial class PlanDialogViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly Action<ActionRun?> _closed;
    private readonly ActionRun? _restoring;
    private readonly string _reviewedFingerprint;
    private readonly HashSet<int> _reported = [];
    private CancellationTokenSource _cancel = new();
    private ActionRun? _finished;
    private bool _undone;

    public PlanDialogViewModel(AppServices services, ProposedPlan proposed, string confirmLabel, Action<ActionRun?> closed)
    {
        _services = services;
        _closed = closed;
        Plan = proposed.Plan;
        _reviewedFingerprint = Plan.Fingerprint;
        ConfirmLabel = confirmLabel;
        LeftOut = [.. proposed.LeftOut.Select(l => l.Target + ": " + l.Reason)];
        Steps = [.. Plan.Steps.Select((s, i) => new PlanStepViewModel(i, s, s.Before.Description, s.ProposedState))];
        Title = CanConfirm ? Plan.Title : "Nothing here can be changed";
        Why = CanConfirm ? Plan.Why : "SystemLens left out everything you chose, for the reasons below.";
        Total = Steps.Count;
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
        Steps = [.. undoable.Select(s => new PlanStepViewModel(s.Index, s.Step, s.Step.ProposedState, s.Step.RestoredState, isUndo: true))];
        Title = "Undo: " + Plan.Title;
        Why = "This reverses only what SystemLens changed at " + When.Text(restoring.StartedAt) + ". If something has changed since, that item is left alone."
            + (RemovesApps ? " Windows sets the app up as new from its own copy, without the internet. Settings and data from before do not come back." : "");
        Total = Steps.Count;
    }

    public ActionPlan Plan { get; }
    public string Title { get; }
    public string Why { get; }
    public string ConfirmLabel { get; }
    public IReadOnlyList<string> LeftOut { get; } = [];
    public ObservableCollection<PlanStepViewModel> Steps { get; }
    public bool IsRestore => _restoring is not null;
    public bool CanConfirm => Steps.Count > 0;
    public bool ShowsDetails => !IsRestore && CanConfirm;
    public string CancelLabel => CanConfirm ? "Cancel" : "Close";
    private bool RemovesApps => Plan.Steps.Any(s => s is RemoveAppStep);
    public string StepCount => Format.Plural(Steps.Count, "change", "changes");
    public string Privileges => Plan.UsesInternet
        ? "Uses the internet. " + (Plan.RequiresAdmin ? "Windows may ask you to approve an installer as administrator. SystemLens itself does not get those rights." : "Does not need administrator rights.")
        : Plan.RequiresAdmin ? "Needs administrator rights." : "Does not need administrator rights.";
    public string Restart => Plan.RequiresRestart ? "Takes effect after a restart." : Plan.UsesInternet ? "An installer may ask for a restart to finish." : "No restart needed.";
    public string StopLabel => Plan.UsesInternet || RemovesApps ? "Stop after this app" : Plan.Steps.Any(s => s is MoveStep { Copies: true }) ? "Stop" : "Stop after this item";

    [ObservableProperty]
    public partial PlanPhase Phase { get; private set; }

    [ObservableProperty]
    public partial int Completed { get; private set; }

    /// <summary>How many steps the current run works on. An undo can have fewer than the change had.</summary>
    [ObservableProperty]
    public partial int Total { get; private set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial bool OfferRecycleBin { get; private set; }

    [ObservableProperty]
    public partial bool CanUndo { get; private set; }

    [RelayCommand]
    public async Task ConfirmAsync()
    {
        if (Phase == PlanPhase.Review && CanConfirm)
        {
            await RunAsync((progress, stop) => _restoring is null
                ? _services.Executor.RunAsync(Plan.Approve(_reviewedFingerprint), progress, stop)
                : _services.Executor.RestoreAsync(_restoring, progress, stop));
        }
    }

    /// <summary>Works from memory, so it is available even when the record could not be saved.</summary>
    [RelayCommand]
    public async Task UndoAsync()
    {
        if (Phase == PlanPhase.Done && _finished is { CanRestore: true } finished)
        {
            _undone = true;
            Total = Steps.Count(s => s.Result is { RestoreData: not null });
            await RunAsync((progress, stop) => _services.Executor.RestoreAsync(finished, progress, stop));
        }
    }

    private async Task RunAsync(Func<IProgress<StepRecord>, CancellationToken, Task<ActionRun>> work)
    {
        _reported.Clear();
        Completed = 0;
        _cancel.Dispose();
        _cancel = new CancellationTokenSource();
        OfferRecycleBin = false;
        CanUndo = false;
        Phase = PlanPhase.Running;
        var progress = new Progress<StepRecord>(Show);
        try
        {
            _finished = await work(progress, _cancel.Token);
            foreach (StepRecord record in _finished.Steps)
            {
                Show(record);
            }

            Summary = Summarise(_finished) + (_finished.RecordProblem is null ? ""
                : (IsRestore || _undone ? " This could not be saved, so History still shows the change as made. (" : " This could not be saved to History, so undo it here if you want it back. (") + _finished.RecordProblem + ")");
            OfferRecycleBin = !IsRestore && !_services.IsDemo && _finished.Steps.Any(s => s is { Step: RecycleStep, Result.Status: StepStatus.Succeeded });
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or Microsoft.Data.Sqlite.SqliteException)
        {
            Summary = (_undone ? "It was not put back. " : "Nothing was changed. ") + ex.Message;
        }

        CanUndo = !IsRestore && _finished is { CanRestore: true };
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
            if (record.Result.Status == StepStatus.Started && _reported.Contains(record.Index))
            {
                return; // Late news about a step that has already ended.
            }

            step.Result = record.Result;
            if (record.Result.Status == StepStatus.Restored)
            {
                step.ShowWayBack();
            }

            if (Phase == PlanPhase.Running && record.Result.Status is not (StepStatus.NotRun or StepStatus.Started) && _reported.Add(record.Index))
            {
                Completed = Math.Min(Total, _reported.Count);
            }
        }
    }

    private string Summarise(ActionRun run)
    {
        if (IsRestore || _undone)
        {
            int restored = Total - run.Steps.Count(s => s.Result is { RestoreData: not null, Status: StepStatus.Succeeded or StepStatus.Unverified });
            return restored < Total ? $"{Format.Count(restored)} of {Format.Count(Total)} put back." + (_cancel.IsCancellationRequested ? " You stopped it before the end." : " The reason is above.")
                : Plan.Steps.All(s => s is SettingStep) ? "The settings are back as they were."
                : !RemovesApps ? "Everything is back as it was."
                : Total == 1 ? "The app is back, as new." : "The apps are back, as new.";
        }

        int done = run.Steps.Count(s => s.Result.Status == StepStatus.Succeeded);
        return run.Status switch
        {
            RunStatus.Completed => run.Steps.Count == 1 ? "Done and checked." : $"All {Format.Count(run.Steps.Count)} changes were made and checked.",
            RunStatus.Cancelled => $"Stopped. {Format.Count(done)} of {Format.Count(run.Steps.Count)} changes were made before that.",
            RunStatus.Failed => "Nothing was changed. The reason is above.",
            _ => $"{Format.Count(done)} of {Format.Count(run.Steps.Count)} changes were made and checked. The others explain why above.",
        };
    }
}
