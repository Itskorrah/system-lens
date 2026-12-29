using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.ViewModels;

/// <summary>One processor thread that an app may use or not.</summary>
public sealed partial class ThreadChoice(int number, bool isOn, Action changed) : ObservableObject
{
    public int Number { get; } = number;

    [ObservableProperty]
    public partial bool IsOn { get; set; } = isOn;

    partial void OnIsOnChanged(bool value) => changed();
}

public sealed record PriorityChoice(ProcessPriority Priority)
{
    public override string ToString() => TuneStepHandler.Say(Priority);
}

/// <summary>Priority, efficiency mode and processors of an app. Nothing changes before the review.</summary>
public sealed partial class TuneViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly ShellViewModel _shell;
    private readonly RunningProcess[] _processes;
    private long? _priority;
    private long? _efficiency;
    private long? _threads;
    private bool _isSetting;
    private bool _mayChange;

    public TuneViewModel(AppServices services, ShellViewModel shell, string title, IReadOnlyList<RunningProcess> processes)
    {
        (_services, _shell, Title, _processes) = (services, shell, title, [.. processes]);
        Loading = LoadAsync();
    }

    public string Title { get; }
    public string About => _processes.Length == 1 ? "Counts for this one process, until it ends." : $"Counts for its {_processes.Length} processes, until they end.";
    public IReadOnlyList<PriorityChoice> Priorities { get; } = [.. new[] { ProcessPriority.High, ProcessPriority.AboveNormal, ProcessPriority.Normal, ProcessPriority.BelowNormal, ProcessPriority.Idle }.Select(p => new PriorityChoice(p))];

    /// <summary>Empty when Windows does not allow a choice on this PC.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThreads))]
    public partial IReadOnlyList<ThreadChoice> Threads { get; private set; } = [];

    public bool HasThreads => Threads.Count > 0;

    /// <summary>Null while its processes differ, or when Windows does not say.</summary>
    [ObservableProperty]
    public partial PriorityChoice? Priority { get; set; }

    [ObservableProperty]
    public partial bool? IsEfficient { get; set; }

    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>What the choice means, before anything happens.</summary>
    [ObservableProperty]
    public partial string? Warning { get; private set; }

    internal Task Loading { get; }

    [RelayCommand]
    public void Close() => _shell.Tune = null;

    [RelayCommand]
    public void AllThreads()
    {
        foreach (ThreadChoice thread in Threads)
        {
            thread.IsOn = true;
        }
    }

    private bool CanReview() => _mayChange && Changes().Count > 0;

    [RelayCommand(CanExecute = nameof(CanReview))]
    public async Task ReviewAsync()
    {
        IReadOnlyList<(TuneKind, long)> changes = Changes();
        ProposedPlan plan = await Task.Run(() => _services.Plans.Tune(Title, _processes, changes));
        _shell.Tune = null;
        _shell.Dialog = new PlanDialogViewModel(_services, plan, "Change", _ => _shell.Dialog = null);
    }

    partial void OnPriorityChanged(PriorityChoice? value) => Update();

    partial void OnIsEfficientChanged(bool? value)
    {
        if (!_isSetting && value is { } isOn)
        {
            // Task Manager does the same: the thrifty way alone changes little for a program that is busy all the time.
            Priority = isOn ? Priorities[^1] : Choice(_priority == (long)ProcessPriority.Idle ? (long)ProcessPriority.Normal : _priority);
        }

        Update();
    }

    private async Task LoadAsync()
    {
        (long?[] priorities, long?[] efficiency, long?[] threads, bool[] allowed) = await Task.Run(() => (Values(TuneKind.Priority), Values(TuneKind.Efficiency), Values(TuneKind.Processors), _services.Tasks.Running(_processes).Select(_services.Tuner.MayChange).ToArray()));
        _mayChange = allowed.Contains(true);
        (_priority, _efficiency, _threads) = (One(priorities), One(efficiency), One(threads));
        _isSetting = true;
        Priority = Choice(_priority);
        IsEfficient = _efficiency is { } on ? on == 1 : null;
        Threads = [.. Enumerable.Range(0, _services.Tuner.Processors).Select(i => new ThreadChoice(i, _threads is not { } mask || (mask >> i & 1) != 0, Update))];
        _isSetting = false;
        Note = priorities.Length == 0 ? "It has ended."
            : !_mayChange ? _shell.Rights.CanGet ? "Windows lets only administrators change this app. You can get the rights in Settings." : "Windows does not let anybody change this app."
            : allowed.Contains(false) ? "Windows does not let you change some of its processes. The others change."
            : priorities.Length > 1 || efficiency.Length > 1 || threads.Length > 1 ? "Its processes differ now. What you choose here counts for all of them." : null;
        Update();
    }

    private long?[] Values(TuneKind kind) => [.. _services.Tasks.Running(_processes).Select(p => _services.Tuner.Get(p, kind)).Distinct()];

    private static long? One(long?[] values) => values is [{ } one] ? one : null;

    private PriorityChoice? Choice(long? value) => Priorities.FirstOrDefault(p => (long)p.Priority == value);

    private long Mask() => Threads.Where(t => t.IsOn).Aggregate(0L, (mask, t) => mask | (1L << t.Number));

    private List<(TuneKind Kind, long Value)> Changes()
    {
        var changes = new List<(TuneKind, long)>();
        if (Priority is { } priority && (long)priority.Priority != _priority)
        {
            changes.Add((TuneKind.Priority, (long)priority.Priority));
        }

        if (IsEfficient is { } isOn && (_efficiency is null || isOn != (_efficiency == 1)))
        {
            changes.Add((TuneKind.Efficiency, isOn ? 1 : 0));
        }

        // Different masks look like all of them here, and choosing all is then no change that somebody made.
        if (HasThreads && Mask() is not 0 and var mask && mask != (_threads ?? TuneStepHandler.All(Threads.Count)))
        {
            changes.Add((TuneKind.Processors, mask));
        }

        return changes;
    }

    private void Update()
    {
        if (_isSetting)
        {
            return;
        }

        Warning = HasThreads && Mask() == 0 ? "It needs at least one processor thread." : string.Join(" ", PlanFactory.WhatTuningMeans(Changes())) is { Length: > 0 } text ? text : null;
        ReviewCommand.NotifyCanExecuteChanged();
    }
}
