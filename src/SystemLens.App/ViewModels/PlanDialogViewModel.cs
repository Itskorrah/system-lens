using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Connection;
using SystemLens.Core.Features;
using SystemLens.Core.Formatting;
using SystemLens.Core.Profiles;
using SystemLens.Core.Repair;

namespace SystemLens.App.ViewModels;

public enum PlanPhase { Review, Running, Done }

public sealed partial class PlanStepViewModel(int index, PlanStep step, string before, string after, bool isUndo = false, string? note = null) : ObservableObject
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Target}, {Before} to {After}{(Outcome.Length > 0 ? ", " + Outcome : "")}";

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
        MoveStep move => isUndo ? "Back from " + move.Destination : move.IsRename ? "New name: " + Path.GetFileName(move.Destination) : "To " + move.Destination,
        StartupStep startup => startup.Command,
        AutoStartStep own => own.Command,
        UpdateStep update => "From the WinGet catalogue" + Accepts(update.Agreements),
        UninstallStep uninstall => uninstall.Publisher.Length > 0 ? "By " + uninstall.Publisher : null,
        RemoveAppStep remove => isUndo ? "Without the settings and data it had" : "By " + remove.Maker + ". " + remove.Consequence,
        SettingStep setting => isUndo ? note : setting.Effect,
        FeatureStep feature => isUndo ? null : feature.Effect,
        RepairStep repair => isUndo ? null : repair.Effect,
        NameServerStep names => isUndo ? null : names.Effect,
        InstallStep install => $"By {install.Publisher}, from the WinGet catalogue. Licence: {install.License ?? "not stated"}" + Accepts(install.Agreements),
        _ => null,
    };

    internal static string Accepts(IReadOnlyList<PublisherAgreement>? agreements) => agreements is null ? "" : ". Accepted for you: " + string.Join(", ", agreements);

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
        bool leftAlone = value?.Message.StartsWith(ActionExecutor.LeftAlone, StringComparison.Ordinal) == true;
        bool undoFailed = leftAlone || value?.Message.StartsWith(ActionExecutor.UndoFailed, StringComparison.Ordinal) == true;
        if (undoFailed && step is SettingStep)
        {
            Detail = null; // The outcome says what is the case now.
        }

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
    private readonly Profile? _profile;
    private readonly string? _profileName;
    private ActionRun? _endedBefore;
    private readonly Action? _reviewDeletion;

    /// <summary>Says whose account changes, when that is not the one signed in to Windows.</summary>
    public string? AccountTitle => _services.OtherAccount is { } other ? "This runs as " + other.RunsAs : null;
    public string AccountNote => _services.OtherAccount is { } other
        ? $"{other.SignedIn} is signed in to Windows. Settings, startup apps and Store apps change for {other.RunsAs} only. Files change for everyone who uses them." : "";

    /// <summary>The review of a move to the Recycle Bin. For items that Windows has no bin for, it leads to a review of its own.</summary>
    public PlanDialogViewModel(AppServices services, ProposedPlan proposed, string confirmLabel, Action<ActionRun?> closed, Action<IReadOnlyList<RecycleRequest>> reviewDeletion)
        : this(services, proposed, confirmLabel, closed)
    {
        if (proposed.OnlyDeletable is { Count: > 0 } items)
        {
            _reviewDeletion = () => reviewDeletion(items);
            NoBinNote = $"Windows has no Recycle Bin for {(items.Count == 1 ? Path.GetFileName(items[0].Path) : Format.Plural(items.Count, "item", "items"))}. That is normal on USB sticks, and for something larger than the bin. You can keep {(items.Count == 1 ? "it" : "them")}, or delete {(items.Count == 1 ? "it" : "them")} for good after a separate review.";
            Title = CanConfirm ? Title : "Windows has no Recycle Bin for this";
            Why = CanConfirm ? Why : "So nothing was moved, and nothing has changed.";
        }
    }

    /// <summary>The review of a profile. One that is on already ends first, and that is shown as well.</summary>
    public PlanDialogViewModel(AppServices services, ProposedPlan proposed, string confirmLabel, Profile profile, ActiveProfile? ending, Action<ActionRun?> closed)
        : this(services, proposed, confirmLabel, closed)
    {
        _profile = profile;
        _profileName = profile.Name;
        if (ending is not null)
        {
            FirstTitle = $"First, {ending.Name} ends";
            First = [.. ending.Items.Select(i => $"{i.Step.Name}: " + (i.Status == ActiveItemStatus.Changed ? $"stays {i.Now}, because it was changed since" : "back to " + i.Step.Before.Description))];
        }
    }

    /// <summary>Ends the profile that is on.</summary>
    public PlanDialogViewModel(AppServices services, ActiveProfile active, Action<ActionRun?> closed)
        : this(services, active.Run, closed)
    {
        _profileName = active.Name;
        Title = "End " + active.Name;
        Why = $"This puts back what {active.Name} changed at {When.Text(active.Since)}. What was changed since then stays as it is.";
        ConfirmLabel = "End " + active.Name;
        Steps = [.. active.Items.Select(i => new PlanStepViewModel(i.Index, i.Step, i.Now, i.Afterwards, isUndo: true, ActiveRow.Explain(i)))];
        Total = Steps.Count;
    }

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
        DeleteStep[] deleted = [.. Plan.Steps.OfType<DeleteStep>()];
        IsDeletion = deleted.Length > 0;
        Warning = IsDeletion ? $"{Format.Plural(deleted.Sum(d => d.Files), "file", "files")}, {Format.Bytes(deleted.Sum(d => d.Bytes))}, will be deleted for good. They do not go to the Recycle Bin." : "";
    }

    public PlanDialogViewModel(AppServices services, ActionRun restoring, Action<ActionRun?> closed)
    {
        _services = services;
        _closed = closed;
        _restoring = restoring;
        Plan = restoring.Plan;
        _reviewedFingerprint = "";
        IReadOnlyList<StepRecord> undoable = [.. restoring.Steps.Where(s => s.Result.CanRestore)];
        ConfirmLabel = undoable.Count == 1 ? "Put it back" : $"Put {Format.Count(undoable.Count)} items back";
        Steps = [.. undoable.Select(s => new PlanStepViewModel(s.Index, s.Step, s.Step.ProposedState, s.Step.RestoredState, isUndo: true))];
        Title = "Undo: " + Plan.Title;
        Why = "This reverses only what SystemLens changed at " + When.Text(restoring.StartedAt) + ". If something has changed since, that item is left alone."
            + (RemovesApps ? " Windows sets the app up as new from its own copy, without the internet. Settings and data from before do not come back." : "");
        Total = Steps.Count;
    }

    public ActionPlan Plan { get; }
    public string Title { get; }
    public string Why => StartsAtOnce ? "It started right after your click, as you chose in the settings. One app that fails does not stop the others." : field;

    /// <summary>The user allowed installations and updates to start without this review.</summary>
    public bool StartsAtOnce { get; init; }
    public string ConfirmLabel { get; }
    public IReadOnlyList<string> LeftOut { get; } = [];

    /// <summary>What happens before the changes, or null.</summary>
    public string? FirstTitle { get; }
    public IReadOnlyList<string> First { get; } = [];
    public ObservableCollection<PlanStepViewModel> Steps { get; }

    /// <summary>Deletes for good. The review then warns, and its button is not the usual one.</summary>
    public bool IsDeletion { get; }
    public string Warning { get; } = "";

    /// <summary>Why some items cannot go to the Recycle Bin, or null.</summary>
    public string? NoBinNote { get; }
    public bool OffersDeletion => _reviewDeletion is not null && Phase != PlanPhase.Running;
    public bool ConfirmsNormally => CanConfirm && !IsDeletion;
    public bool IsRestore => _restoring is not null;
    public bool CanConfirm => Steps.Count > 0;
    public bool ShowsDetails => !IsRestore && CanConfirm;
    public string CancelLabel => CanConfirm ? "Cancel" : "Close";
    private bool RemovesApps => Plan.Steps.Any(s => s is RemoveAppStep);
    public string StepCount => IsRestore && _profileName is not null ? Format.Plural(Steps.Count, "setting", "settings") : Format.Plural(Steps.Count, "change", "changes");
    private bool InstallsApps => Plan.UsesInternet && !Plan.Steps.Any(s => s is FeatureStep or RepairStep);
    private bool RunsUninstaller => Plan.Steps.Any(s => s is UninstallStep { Kind: Core.Machine.AppKind.Desktop });
    public string Privileges => RunsUninstaller ? "Windows may ask you to approve the uninstaller as administrator. SystemLens itself does not get those rights."
        : InstallsApps
        ? "Uses the internet. " + (Plan.RequiresAdmin ? "Windows may ask you to approve an installer as administrator. SystemLens itself does not get those rights." : "Does not need administrator rights.")
        : (Plan.UsesInternet ? "Uses the internet. " : "") + (Plan.RequiresAdmin ? "Needs administrator rights." : "Does not need administrator rights.");
    public string Restart => Plan.RequiresRestart ? "Takes effect after a restart." : RunsUninstaller ? "The uninstaller may ask for a restart to finish." : InstallsApps ? "An installer may ask for a restart to finish." : Plan.Steps.Any(s => s is FeatureStep or RepairStep { Kind: not RepairKind.WinGet }) ? "Windows may need a restart to finish." : "No restart needed.";
    public string StopLabel => RunsUninstaller ? "Stop waiting" : InstallsApps || RemovesApps ? "Stop after this app" : Plan.Steps.Any(s => s is MoveStep { Copies: true } or DeleteStep or RepairStep { Kind: RepairKind.WindowsFiles }) ? "Stop" : "Stop after this item";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersDeletion))]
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
            await RunAsync((progress, stop) => _restoring is not null ? RestoreAsync(_restoring, progress, stop)
                : _profile is not null ? SwitchOnAsync(_profile, progress, stop)
                : _services.Executor.RunAsync(Plan.Approve(_reviewedFingerprint), progress, stop));
        }
    }

    private async Task<ActionRun> SwitchOnAsync(Profile profile, IProgress<StepRecord> progress, CancellationToken stop)
    {
        (_endedBefore, ActionRun started) = await _services.Profiles.SwitchOnAsync(profile, Plan.Approve(_reviewedFingerprint), progress, stop);
        return started;
    }

    private Task<ActionRun> RestoreAsync(ActionRun run, IProgress<StepRecord> progress, CancellationToken stop) =>
        _profileName is null ? _services.Executor.RestoreAsync(run, progress, stop) : _services.Profiles.EndAsync(run, progress, stop);

    /// <summary>Works from memory, so it is available even when the record could not be saved.</summary>
    [RelayCommand]
    public async Task UndoAsync()
    {
        if (Phase == PlanPhase.Done && _finished is { CanRestore: true } finished)
        {
            _undone = true;
            Total = Steps.Count(s => s.Result is { RestoreData: not null });
            await RunAsync((progress, stop) => RestoreAsync(finished, progress, stop));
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
            Summary = (_undone || IsRestore ? "It was not put back. " : FirstTitle is not null ? "" : "Nothing was changed. ") + ex.Message;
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

    /// <summary>Closes this review and opens the one for deleting. Nothing is deleted here.</summary>
    [RelayCommand]
    public void ReviewDeletion()
    {
        if (OffersDeletion)
        {
            _closed(_finished);
            _reviewDeletion!();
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

    private static int Newer(ActionRun run) => run.Steps.Count(s => s.Result.Message.StartsWith(ActionExecutor.LeftAlone, StringComparison.Ordinal));

    private string Summarise(ActionRun run)
    {
        if ((IsRestore || _undone) && _profileName is not null)
        {
            int left = run.Steps.Count(s => s.Result.CanRestore);
            int newer = Newer(run);
            return left > 0 ? $"{_profileName} has not ended completely. {Format.Plural(left, "setting is", "settings are")} left." + (_cancel.IsCancellationRequested ? " You stopped it before the end." : " The reason is above.")
                : newer == 0 ? $"{_profileName} has ended. The settings are back as they were."
                : $"{_profileName} has ended. {Format.Plural(newer, "setting stays", "settings stay")} as changed since" + (newer == Total ? "." : ", and the rest is back as it was.");
        }

        if (IsRestore || _undone)
        {
            int restored = Total - run.Steps.Count(s => s.Result.CanRestore);
            return restored < Total ? $"{Format.Count(restored)} of {Format.Count(Total)} put back." + (_cancel.IsCancellationRequested ? " You stopped it before the end." : " The reason is above.")
                : Plan.Steps.All(s => s is SettingStep) ? "The settings are back as they were."
                : !RemovesApps ? "Everything is back as it was."
                : Total == 1 ? "The app is back, as new." : "The apps are back, as new.";
        }

        int done = run.Steps.Count(s => s.Result.Status == StepStatus.Succeeded);
        string before = _endedBefore is null ? "" : FirstTitle!["First, ".Length..].Replace(" ends", " has ended", StringComparison.Ordinal) + (Newer(_endedBefore) > 0 ? ", except for what was changed since. " : ". ");
        if (IsDeletion && run.Steps.Any(s => s.Result.Status == StepStatus.Unverified))
        {
            return "Not everything was deleted. What is gone and what is left is above.";
        }

        return before + run.Status switch
        {
            RunStatus.Completed when IsDeletion => run.Steps.Count == 1 ? "Deleted for good and checked." : $"All {Format.Count(run.Steps.Count)} items were deleted for good and checked.",
            RunStatus.Completed when _profileName is not null => $"{_profileName} is on. " + (run.Steps.Count == 1 ? "The setting was changed and checked." : $"All {Format.Count(run.Steps.Count)} settings were changed and checked."),
            RunStatus.Completed => run.Steps.Count == 1 ? "Done and checked." : $"All {Format.Count(run.Steps.Count)} changes were made and checked.",
            RunStatus.Cancelled => $"Stopped. {Format.Count(done)} of {Format.Count(run.Steps.Count)} changes were made before that.",
            RunStatus.Failed when _profileName is not null => $"{_profileName} was not switched on. The reason is above.",
            RunStatus.Failed => "Nothing was changed. The reason is above.",
            _ => $"{Format.Count(done)} of {Format.Count(run.Steps.Count)} changes were made and checked. The others explain why above.",
        }
        + (StartsAtOnce && LeftOut.Count > 0 ? $" {Format.Plural(LeftOut.Count, "app was", "apps were")} left out, for the reason above." : "");
    }
}
