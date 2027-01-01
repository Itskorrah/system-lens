using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Controls;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Experiments;
using SystemLens.Core.Formatting;
using SystemLens.Core.Gaming;
using SystemLens.Core.Machine;
using SystemLens.Core.Settings;

namespace SystemLens.App.ViewModels;

/// <summary>A change that can be tried. Without a setting or an entry it is something the user does.</summary>
public sealed record ChangeOption(string Name, string Detail, SettingRequest? Setting = null, StartupEntry? Startup = null)
{
    public bool IsOwn => Setting is null && Startup is null;

    public override string ToString() => Name;
}

/// <summary>One line in the list at the left.</summary>
public sealed record ExperimentRow(Experiment Experiment, ExperimentResult? Result)
{
    public string Title => Experiment.Change?.Name ?? Experiment.How.Name;
    public string Detail => Experiment.How.Name + (Experiment.Target is { } target ? ", " + target : "");
    public string State => Experiment.IsAbandoned ? "Ended early"
        : Result is null ? Experiment.Step switch
        {
            ExperimentStep.Before => $"Run {Experiment.Next} of {Experiment.Runs} before",
            ExperimentStep.Change => "Ready for the change",
            _ => $"Run {Experiment.Next} of {Experiment.Runs} after",
        }
        : Result.Headline + (Experiment.Decision switch { Decision.Kept => ", kept", Decision.Undone => ", undone", _ => "" });
    public string When => ViewModels.When.Short(Experiment.Started);

    /// <summary>The theme colour of the mark. Only a real gain or loss gets one.</summary>
    public string Mark => Result?.Verdict switch { Verdict.Better => "Done", Verdict.Worse => "Attention", _ => "ControlLine" };

    public override string ToString() => $"{Title}, {Detail}, {State}";
}

/// <summary>One measure in the detail. The dots show the runs, the words say what they mean.</summary>
public sealed record MeasureRow(string Name, string Explanation, string Summary, string Verdict, string VerdictBrush, RunDotsData Dots)
{
    public override string ToString() => $"{Name}, {Summary}, {Verdict}";
}

public sealed record StepMark(string Title, string Detail, bool IsNow, bool IsDone)
{
    public override string ToString() => $"{Title}, {Detail}{(IsDone ? ", done" : IsNow ? ", now" : "")}";
}

/// <summary>Finds out whether a change really helps on this PC: some runs, one change, the same runs again.</summary>
public sealed partial class ExperimentsViewModel : PageViewModel
{
    private readonly AppServices _services;
    private readonly SystemState _state;
    private readonly ShellViewModel _shell;
    private CancellationTokenSource? _stop;
    private TaskCompletionSource? _stopwatch;

    public ExperimentsViewModel(AppServices services, SystemState state, ShellViewModel shell)
        : base("experiments", "Experiments", "\uF196")
    {
        (_services, _state, _shell) = (services, state, shell);
        Plan = TrialPlan.All[0];
    }

    public override string SearchWords => "experiment test measure compare before after faster slower speed benchmark prove tweak does it help boot start drive speed test ssd speed processor benchmark";
    public override IEnumerable<PagePlace> Places => TrialPlan.All.Select(p => new PagePlace("Measure: " + p.Name, p.Question, () => Begin(p)));

    public IReadOnlyList<TrialPlan> Plans => TrialPlan.All;

    [ObservableProperty]
    public partial IReadOnlyList<ExperimentRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDetail))]
    public partial ExperimentRow? Current { get; set; }

    /// <summary>What the finished experiments say together.</summary>
    [ObservableProperty]
    public partial string Headline { get; private set; } = "Experiments";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDetail), nameof(ShowsNothing))]
    public partial bool IsSettingUp { get; private set; }

    public bool ShowsDetail => Current is not null && !IsSettingUp;
    public bool ShowsNothing => Current is null && !IsSettingUp;

    // Setting one up.

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsProgram), nameof(NeedsDrive), nameof(NeedsTask), nameof(CanStart))]
    public partial TrialPlan Plan { get; set; }

    public bool NeedsProgram => Plan.Kind == TrialKind.AppStart;
    public bool NeedsDrive => Plan.Kind == TrialKind.Drive;
    public bool NeedsTask => Plan.Kind == TrialKind.Stopwatch;

    [ObservableProperty]
    public partial IReadOnlyList<string> Targets { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart))]
    public partial string Target { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ChangeOption> Changes { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart), nameof(IsOwnChange))]
    public partial ChangeOption? Change { get; set; }

    public bool IsOwnChange => Change?.IsOwn == true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart))]
    public partial string OwnChange { get; set; } = "";

    public IReadOnlyList<int> RunChoices { get; } = [3, 5, 8];

    [ObservableProperty]
    public partial int RunCount { get; set; } = 5;

    public bool CanStart => Change is not null && (!IsOwnChange || OwnChange.Trim().Length > 0) && (!Plan.NeedsTarget || Target.Trim().Length > 0);

    // The one that is open.

    [ObservableProperty]
    public partial IReadOnlyList<MeasureRow> Measures { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<StepMark> Steps { get; private set; } = [];

    [ObservableProperty]
    public partial string ResultTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string ResultText { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    [ObservableProperty]
    public partial string NotesTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsRunning { get; private set; }

    public bool IsIdle => !IsRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShare))]
    public partial TrialProgress? Progress { get; private set; }

    public bool HasShare => Progress?.Share is not null;

    public bool CanRun => IsIdle && Current?.Experiment.Step is ExperimentStep.Before or ExperimentStep.After;
    public bool CanChange => IsIdle && Current?.Experiment.Step is ExperimentStep.Change;
    public bool CanTakeBack => IsIdle && Current?.Experiment is { } e && e.WithoutLast() != e;
    public bool CanDecide => Current?.Experiment is { Ended: null, Step: ExperimentStep.Done };
    public bool CanEnd => IsIdle && Current?.Experiment is { Ended: null, Step: not ExperimentStep.Done };
    public bool IsTiming => IsRunning && Current?.Experiment.Kind == TrialKind.Stopwatch;
    public string RunLabel => Current is not { } row ? "" : row.Experiment.Kind == TrialKind.Stopwatch ? "Start the clock" : $"Start run {row.Experiment.Next}";
    public string ChangeLabel => Current?.Experiment.Change is { Kind: not ChangeKind.Own } ? "Review the change" : "I have changed it";
    public string UndoLabel => Current?.Experiment.Plan is null ? "I put it back" : "Undo the change";
    public string DeleteLabel => "Forget this experiment";

    internal override async Task WalkAsync(Func<string, Task> look)
    {
        foreach (ExperimentRow row in Rows.ToList())
        {
            Current = row;
            await look("result-" + row.Experiment.Id);
        }

        foreach (TrialPlan plan in Plans)
        {
            Begin(plan);
            await look("new-" + plan.Kind.ToString().ToLowerInvariant());
        }

        StopSettingUp();
        ExperimentRow? underway = Rows.FirstOrDefault(r => r.Experiment.Step == ExperimentStep.Before);
        if (underway is not null)
        {
            Current = underway;
            Task run = RunAsync();
            while (Progress is null)
            {
                await Task.Delay(10);
            }

            await look("running");
            Stop();
            await run;
        }

        Current = Rows.Count > 0 ? Rows[0] : null;
    }

    protected override void OnShown() => Load();

    private void Load(long? select = null)
    {
        long? wanted = select ?? Current?.Experiment.Id;
        Rows = [.. _services.History.Experiments().Select(e => new ExperimentRow(e, e.IsAbandoned ? null : ExperimentResult.Of(e)))];
        int judged = Rows.Count(r => r.Result is not null), better = Rows.Count(r => r.Result?.Verdict == Verdict.Better);
        Headline = judged == 0 ? "Find out what really helps on this PC"
            : better == 0 ? $"None of {Format.Plural(judged, "change", "changes")} made a real gain here so far"
            : $"{better} of {Format.Plural(judged, "change", "changes")} made a real gain on this PC";
        Current = Rows.FirstOrDefault(r => r.Experiment.Id == wanted) ?? (Rows.Count > 0 ? Rows[0] : null);
    }

    [RelayCommand]
    public void New() => Begin(Plan);

    private void Begin(TrialPlan plan)
    {
        IsSettingUp = true;
        Plan = plan;
        Fill();
    }

    [RelayCommand]
    public void StopSettingUp() => IsSettingUp = false;

    partial void OnPlanChanged(TrialPlan value)
    {
        if (IsSettingUp)
        {
            Fill();
        }
    }

    /// <summary>Offers only what differs from how this PC is set now.</summary>
    private void Fill()
    {
        Targets = Plan.Kind switch
        {
            TrialKind.Drive => [.. (_state.Profile?.Volumes ?? []).Select(v => v.Root)],
            TrialKind.AppStart => [.. _services.History.AppUses(DateOnly.FromDateTime(DateTime.Today.AddDays(-30))).OrderByDescending(u => u.ProcessorTime).Select(u => u.Program).Where(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).Take(30)],
            _ => [],
        };
        Target = Targets.Count > 0 ? Targets[0] : "";
        var options = new List<ChangeOption>();
        IReadOnlyList<SettingState> states = SettingsCheck.Of(_services.Settings, _services.WindowsSettings);
        foreach (string id in Plan.Settings)
        {
            if (states.FirstOrDefault(s => s.Setting.Id == id) is { } state)
            {
                options.AddRange(state.Offered.Select(choice => new ChangeOption($"{state.Setting.Name}: {choice.Name}", choice.Effect, new SettingRequest(state.Setting, choice))));
            }
        }

        if (Plan.Kind is TrialKind.Quiet or TrialKind.Battery)
        {
            options.AddRange(_state.Startup.Where(e => e.IsEnabled && (_services.Rights.Has || !e.RequiresAdmin))
                .Select(e => new ChangeOption($"{e.Name}: do not start with Windows", "You need to restart Windows before the second half.", Startup: e)));
        }

        options.Add(new ChangeOption("Something I do myself", "A new driver, another power mode, a moved router or anything else. SystemLens measures before and after it."));
        Changes = options;
        Change = options[0];
    }

    [RelayCommand]
    public void Start()
    {
        if (!CanStart)
        {
            return;
        }

        TriedChange change = Change switch
        {
            { Setting: { } request } => new TriedChange(ChangeKind.Setting, Change.Name, request.Setting.Id, request.Choice.Data),
            { Startup: { } entry } => new TriedChange(ChangeKind.StartupApp, Change.Name, IdOf(entry)),
            _ => new TriedChange(ChangeKind.Own, OwnChange.Trim()),
        };
        Experiment started = _services.History.SaveExperiment(Experiment.Start(DateTimeOffset.Now, Plan.Kind, Plan.NeedsTarget ? Target.Trim() : null, RunCount, change));
        IsSettingUp = false;
        OwnChange = "";
        Load(started.Id);
    }

    private static string IdOf(StartupEntry entry) => entry.Source + "|" + entry.Name;

    partial void OnCurrentChanged(ExperimentRow? value)
    {
        if (!IsRunning)
        {
            Problem = "";
        }

        ShowCurrent();
    }

    private void ShowCurrent()
    {
        if (Current is not { Experiment: var e } row)
        {
            (Measures, Steps, Notes) = ([], [], []);
            return;
        }

        string runs = Format.Plural(e.Runs, "run", "runs");
        ExperimentStep step = e.Step;
        Steps =
        [
            new("Before", e.Before.Count < e.Runs ? $"{e.Before.Count} of {runs}" : runs, step == ExperimentStep.Before, e.Before.Count >= e.Runs),
            new("Change", e.ChangedAt is { } at ? When.Short(at) : e.Change?.Kind == ChangeKind.Own ? "You make it" : "Reviewed first", step == ExperimentStep.Change, e.ChangedAt is not null),
            new("After", e.After.Count < e.Runs ? $"{e.After.Count} of {runs}" : runs, step == ExperimentStep.After, e.After.Count >= e.Runs),
            new("Answer", row.Result is null ? "Still open" : row.Result.Headline, step == ExperimentStep.Done && e.Ended is null, e.Ended is not null),
        ];
        Measures = [.. e.How.Measures.Select(m => Row(m, e, row.Result))];
        (ResultTitle, ResultText) = row.Result is { } result ? (result.Headline, result.Meaning)
            : e.IsAbandoned ? ("Ended early", "It has too few runs for an answer.")
            : step switch
            {
                ExperimentStep.Before => ($"Measure how it is now, run {e.Next} of {e.Runs}", e.How.How),
                ExperimentStep.Change => ("Now make the change", e.Change?.Kind == ChangeKind.Own ? $"{e.Change.Name}. Change nothing else, then come back." : $"{e.Change?.Name}. You see first what it does, and you can undo it here afterwards."),
                _ => ($"Measure again, run {e.Next} of {e.Runs}", e.How.How),
            };
        NotesTitle = row.Result is not null ? "How sure is this?" : "Keep the same each time";
        Notes = row.Result?.Cautions ?? (e.IsAbandoned ? [] : [.. Waits(e), .. e.How.Keep, .. e.How.Cost is { } cost ? [cost] : Array.Empty<string>()]);
        Refresh();
    }

    /// <summary>What has to happen first, before the second half means anything.</summary>
    private IEnumerable<string> Waits(Experiment e)
    {
        if (e.Step != ExperimentStep.After || e.After.Count > 0)
        {
            yield break;
        }

        if (e.Change is { Kind: ChangeKind.StartupApp })
        {
            yield return "Restart Windows now. Without that, the app still runs.";
        }
        else if (e.Change is { Kind: ChangeKind.Setting, Id: { } id } && _services.Settings.Find(id)?.Takes is { } takes)
        {
            string? what = takes switch
            {
                SettingTakes.Restart => "Restart Windows now. The change takes effect then.",
                SettingTakes.SignOut or SettingTakes.Explorer => "Sign out and in again now. The change takes effect then.",
                SettingTakes.App => "Close the app and start it once. The change takes effect then.",
                _ => null,
            };
            if (what is not null)
            {
                yield return what;
            }
        }
    }

    private static MeasureRow Row(Measure measure, Experiment e, ExperimentResult? result)
    {
        static double[] Values(IReadOnlyList<Trial> trials, string key) => [.. trials.Where(t => t.Values.ContainsKey(key)).Select(t => t.Values[key]).Where(double.IsFinite)];
        MeasuredChange? change = result?.Changes.FirstOrDefault(c => c.Measure.Key == measure.Key);
        double[] before = Values(e.Before, measure.Key), after = Values(e.After, measure.Key);
        string summary = change is not null ? $"{change.BeforeText} before, {change.AfterText} after"
            : before.Length > 0 ? $"{measure.Show(before.Average())} so far" : "No runs yet";
        return new MeasureRow(measure.Name, measure.Explanation, summary, change?.VerdictText ?? "",
            change?.Verdict switch { Verdict.Better => "Done", Verdict.Worse => "Attention", _ => "InkMuted" },
            new RunDotsData(before, after, change?.Difference.Normal, measure.Show));
    }

    [RelayCommand]
    public async Task RunAsync()
    {
        if (!CanRun || Current is not { Experiment: var e })
        {
            return;
        }

        using var stop = new CancellationTokenSource();
        _stop = stop;
        (IsRunning, Problem) = (true, "");
        Refresh();
        try
        {
            Progress = new TrialProgress(null, "Looking at how busy the PC is");
            TrialConditions now = await _services.Trials.ReadConditionsAsync(stop.Token);
            if (e.Refuse(now) is { } reason)
            {
                Problem = reason;
                return;
            }

            IReadOnlyDictionary<string, double> values = e.Kind == TrialKind.Stopwatch ? await TimeAsync(stop.Token)
                : await _services.Trials.RunAsync(e.Kind, e.Target, new Progress<TrialProgress>(p => Progress = IsRunning ? p : null), stop.Token);
            _services.History.SaveExperiment(e.Add(new Trial(DateTimeOffset.Now, values, now)));
        }
        catch (TrialException ex)
        {
            Problem = ex.Message;
        }
        catch (OperationCanceledException)
        {
            Problem = "You stopped this run. It does not count.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or System.ComponentModel.Win32Exception or Microsoft.Data.Sqlite.SqliteException)
        {
            Problem = "This run did not work. " + ex.Message;
        }
        finally
        {
            _stop = null;
            string said = Problem;
            (IsRunning, Progress) = (false, null);
            Load(e.Id);
            Problem = said;
            Refresh();
        }
    }

    private async Task<IReadOnlyDictionary<string, double>> TimeAsync(CancellationToken cancellation)
    {
        _stopwatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long started = Stopwatch.GetTimestamp();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        void Tell(object? sender, EventArgs args) => Progress = new TrialProgress(null, $"{Stopwatch.GetElapsedTime(started).TotalSeconds:0.0} seconds");
        timer.Tick += Tell;
        timer.Start();
        Tell(null, EventArgs.Empty);
        try
        {
            await _stopwatch.Task.WaitAsync(cancellation);
            return new Dictionary<string, double> { ["time"] = Stopwatch.GetElapsedTime(started).TotalSeconds };
        }
        finally
        {
            timer.Stop();
            _stopwatch = null;
        }
    }

    /// <summary>The task that the user times is done.</summary>
    [RelayCommand]
    public void StopClock() => _stopwatch?.TrySetResult();

    [RelayCommand]
    public void Stop() => _stop?.Cancel();

    [RelayCommand]
    public void TakeBack()
    {
        if (CanTakeBack)
        {
            Save(Current!.Experiment.WithoutLast());
        }
    }

    [RelayCommand]
    public void MakeChange()
    {
        if (!CanChange || Current is not { Experiment: { Change: { } change } e })
        {
            return;
        }

        if (change.Kind == ChangeKind.Own)
        {
            Save(e with { ChangedAt = DateTimeOffset.Now });
            return;
        }

        ProposedPlan? plan = change.Kind == ChangeKind.Setting
            ? _services.Settings.Find(change.Id!) is { } setting && setting.Choices.FirstOrDefault(c => c.Data == change.Value) is { } choice ? _services.Plans.ChangeSettings([new SettingRequest(setting, choice)]) : null
            : _state.Startup.FirstOrDefault(s => IdOf(s) == change.Id) is { } entry ? _services.Plans.Startup(entry, false) : null;
        if (plan is null)
        {
            Problem = "This change is not available any more. End this experiment and start another one.";
            return;
        }

        _shell.Dialog = new PlanDialogViewModel(_services, plan, "Change it", run =>
        {
            _shell.Dialog = null;
            if (run?.Steps.Any(s => s.Result.Status == StepStatus.Succeeded) == true)
            {
                Save(e with { ChangedAt = DateTimeOffset.Now, Plan = run.Plan.Id });
                _ = _state.RefreshStartupAsync();
            }
        });
    }

    [RelayCommand]
    public void Keep()
    {
        if (CanDecide)
        {
            Save(Current!.Experiment with { Decision = Decision.Kept, Ended = DateTimeOffset.Now });
        }
    }

    /// <summary>A change that SystemLens made goes back through the same review as everywhere.</summary>
    [RelayCommand]
    public void Undo()
    {
        if (Current is not { Experiment: var e } || (!CanDecide && !CanEnd))
        {
            return;
        }

        Experiment undone = e with { Decision = Decision.Undone, Ended = DateTimeOffset.Now };
        if (e.Plan is not { } id)
        {
            Save(undone);
            return;
        }

        if (_services.History.RunOf(id) is not { } made)
        {
            Problem = "The history does not hold this change any more, so it cannot be undone from here. Change it back under Windows settings.";
            return;
        }

        _shell.Dialog = new PlanDialogViewModel(_services, made, run =>
        {
            _shell.Dialog = null;
            if (run is not null)
            {
                Save(undone);
                _ = _state.RefreshStartupAsync();
            }
        });
    }

    /// <summary>Ends one that is not complete. A change that was made already is undone first, when the user wants that.</summary>
    [RelayCommand]
    public void End()
    {
        if (CanEnd)
        {
            Save(Current!.Experiment with { Ended = DateTimeOffset.Now });
        }
    }

    [RelayCommand]
    public void Forget()
    {
        if (IsIdle && Current is { Experiment: var e })
        {
            _shell.Confirm = new ConfirmViewModel("Forget this experiment?", "Its runs and its answer are deleted from the history of SystemLens. The change itself stays as it is.", "Forget it", "", _ =>
            {
                _services.History.DeleteExperiment(e.Id);
                Load();
            }, () => _shell.Confirm = null);
        }
    }

    private void Save(Experiment experiment)
    {
        try
        {
            _services.History.SaveExperiment(experiment);
            Load(experiment.Id);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            Problem = "This could not be saved. " + ex.Message;
        }
    }

    private void Refresh()
    {
        foreach (string name in new[] { nameof(CanRun), nameof(CanChange), nameof(CanTakeBack), nameof(CanDecide), nameof(CanEnd), nameof(IsTiming), nameof(RunLabel), nameof(ChangeLabel), nameof(UndoLabel) })
        {
            OnPropertyChanged(name);
        }
    }
}
