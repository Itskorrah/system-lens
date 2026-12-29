using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.ViewModels;

/// <summary>A short question before something that cannot be undone, without a review.</summary>
/// <param name="option">What the box below it says.</param>
/// <param name="accepted">Gets whether the box was ticked.</param>
public sealed partial class ConfirmViewModel(string title, string text, string accept, string option, Action<bool> accepted, Action close) : ObservableObject
{
    public string CancelLabel { get; init; } = "Cancel";
    public string Option { get; } = option;
    public string Title { get; } = title;
    public string Text { get; } = text;
    public string AcceptLabel { get; } = accept;

    [ObservableProperty]
    public partial bool IsOptionOn { get; set; }

    [RelayCommand]
    public void Accept()
    {
        close();
        accepted(IsOptionOn);
    }

    [RelayCommand]
    public void Cancel() => close();
}

/// <summary>What can be done with the selected app or process.</summary>
public sealed partial class ActivityViewModel
{
    /// <summary>"off" when ending a task no longer asks first.</summary>
    public const string AskSetting = "activity.ask";

    private readonly HashSet<RunningProcess> _gone = [];

    /// <summary>Asked to close and still open. Ending it again no longer asks anything, until something else is selected.</summary>
    private string? _stillOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectionTitle), nameof(SelectionText), nameof(EndLabel), nameof(CanEndTree), nameof(IsKnownPlace), nameof(IsKnownTopic), nameof(ShowsSummary), nameof(ShowsPath), nameof(ShowsEnd))]
    [NotifyCanExecuteChangedFor(nameof(EndCommand), nameof(EndTreeCommand), nameof(OpenPlaceCommand), nameof(PropertiesCommand), nameof(SearchOnlineCommand), nameof(ExplainCommand), nameof(ShowDetailsCommand), nameof(TuneCommand))]
    public partial ProcessRow? Selected { get; set; }

    /// <summary>How the last end went. Null when nothing was ended since something else was selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSummary), nameof(ShowsPath))]
    public partial string? Outcome { get; private set; }

    /// <summary>It was not ended, and administrator rights could change that.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsEnd))]
    public partial bool NeedsRights { get; private set; }

    public RightsViewModel Rights => _shell.Rights;

    public bool HasSelection => Selected is not null;
    public bool ShowsEnd => HasSelection && !NeedsRights;
    public bool ShowsSummary => Selected is null && Outcome is null;
    public bool ShowsPath => Selected is not null && Outcome is null;
    public string SelectionTitle => Selected is not { } row ? "" : row.IsChild ? $"{row.Program}, {row.Name}" : row.Name;
    public string SelectionText => Selected is not { } row ? "" : string.Join(". ", new[] { row.ProcessId is { } id ? "ID " + id : null, row.Maker is { } maker ? "By " + maker : null, row.Path }.OfType<string>());
    public string EndLabel => Selected is { IsShell: true } ? "Restart" : Selected is { } row && _stillOpen == row.Key ? "End it now" : "End task";
    public bool CanEndTree => Selected is { IsShell: false };
    public bool IsKnownPlace => Selected?.Path is not null;
    public bool IsKnownTopic => Selected?.TopicId is not null;

    private bool AsksFirst => _services.History.GetSetting(AskSetting) != "off";

    partial void OnSelectedChanged(ProcessRow? value)
    {
        // The row goes away when its task has ended. What happened to it stays readable until something else is selected.
        if (value is not null)
        {
            (Outcome, NeedsRights, _stillOpen) = (null, false, null);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    public Task EndAsync() => Selected is not { } row ? Task.CompletedTask
        : row.IsShell ? AskOrAsync("Restart Windows Explorer?", "The taskbar and the desktop go away for a moment, and open folder windows close.", "Restart", () => RestartExplorerAsync(row))
        : EndAsync(row, MembersOf(row), row.IsChild ? $"{row.Program} ({row.Name})" : row.Name);

    /// <summary>Also ends every process that it started, and what those started.</summary>
    [RelayCommand(CanExecute = nameof(CanEndTree))]
    public Task EndTreeAsync() => Selected is { IsShell: false } row
        ? EndAsync(row, ProcessTree.With(MembersOf(row), _services.Monitor.Processes), (row.IsChild ? $"{row.Program} ({row.Name})" : row.Name) + " and what it started") : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(IsKnownPlace))]
    public void OpenPlace()
    {
        if (Selected?.Path is { } path && _shell.CanLeaveApp() && !WindowsLinks.ShowInExplorer(path))
        {
            Outcome = "Its file is no longer there.";
        }
    }

    [RelayCommand(CanExecute = nameof(IsKnownPlace))]
    public void Properties()
    {
        if (Selected?.Path is { } path && _shell.CanLeaveApp())
        {
            Windows.Actions.FileProperties.Show(path);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    public void SearchOnline()
    {
        if (Selected is { } row && _shell.CanLeaveApp())
        {
            WindowsLinks.OpenWeb("https://duckduckgo.com/?q=" + Uri.EscapeDataString(row.Program == row.Name || row.IsChild ? row.Program : $"{row.Program} {row.Name}"));
        }
    }

    [RelayCommand(CanExecute = nameof(IsKnownTopic))]
    public void Explain()
    {
        if (Selected?.TopicId is { } topic)
        {
            _shell.Explain.Open(topic);
        }
    }

    /// <summary>Everything about the processes of the selected app, one at a time.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    public void ShowDetails()
    {
        if (Selected is { } row && !_shell.HasLayer && MembersOf(row) is { Count: > 0 } processes)
        {
            _shell.Details = new ProcessDetailsViewModel(_services, _shell, SelectionTitle, processes, FactsOf(new ProcessGroup(row.Program, processes)));
        }
    }

    /// <summary>Priority, efficiency mode and processors. Explorer is left out, because it starts most other programs.</summary>
    [RelayCommand(CanExecute = nameof(CanEndTree))]
    public void Tune()
    {
        if (Selected is { } row && !_shell.HasLayer && MembersOf(row) is { Count: > 0 } processes)
        {
            _shell.Tune = new TuneViewModel(_services, _shell, SelectionTitle, [.. processes.Select(p => new RunningProcess(p.Id, p.StartedAt?.ToFileTime() ?? 0, p.Name))]);
        }
    }

    [RelayCommand]
    public void OpenStartup() => _shell.Navigate("startup");

    /// <summary>Opens the window of Windows that starts a program by its name.</summary>
    [RelayCommand]
    public void RunNew()
    {
        if (_shell.CanLeaveApp() && !Windows.Actions.DesktopShell.AskWhatToRun())
        {
            _shell.Notice = "Windows could not open that window. Press the Windows key and R instead.";
        }
    }

    private async Task EndAsync(ProcessRow row, IReadOnlyList<ProcessReading> processes, string name)
    {
        RunningProcess[] running = [.. processes.Select(p => new RunningProcess(p.Id, p.StartedAt?.ToFileTime() ?? 0, p.Name))];
        if (_stillOpen == row.Key)
        {
            await EndNowAsync(row, name, running, EndWay.AtOnce);
        }
        else if (AsksFirst && (await Task.Run(() => _services.Plans.EndTask(name, running, EndWay.AskFirst))).LeftOut is [(_, { } reason), ..])
        {
            Outcome = $"{name} was not ended. {reason}"; // Nobody has to agree to what will not happen.
        }
        else
        {
            await AskOrAsync($"End {name}?", WhatEndingMeans(row, processes), "End task", () => EndNowAsync(row, name, running, EndWay.AskFirst));
        }
    }

    /// <summary>What it is, whether work can be lost and whether Windows needs it.</summary>
    private string WhatEndingMeans(ProcessRow row, IReadOnlyList<ProcessReading> processes)
    {
        ProcessFacts[] facts = [.. processes.Select(p => _facts.GetValueOrDefault(p.Id)).OfType<ProcessFacts>()];
        string what = _services.Knowledge.ForProcess(row.Program)?.Summary + " ";
        string end = facts.Any(f => f.HasWindow) ? "It is asked to close first. If it does not, it is ended, and work that was not saved in it is lost."
            : "It has no window, so it is ended at once. What it is doing right now is cut off.";
        string part = facts.Any(f => f.IsOfWindows) ? " It is part of Windows, which can go on without it. Something may stop working until Windows starts it again, at the latest when you restart the PC." : "";
        return (what + end + part).TrimStart();
    }

    private Task AskOrAsync(string title, string text, string accept, Func<Task> act)
    {
        if (!AsksFirst)
        {
            return act();
        }

        _shell.Confirm = new ConfirmViewModel(title, text, accept, "Don’t ask again", notAgain =>
        {
            if (notAgain)
            {
                _shell.Settings.AsksBeforeEnding = false;
            }

            _ = act();
        }, () => _shell.Confirm = null);
        return Task.CompletedTask;
    }

    private async Task EndNowAsync(ProcessRow row, string name, RunningProcess[] processes, EndWay way)
    {
        _stillOpen = null;
        row.IsEnding = true;
        (Outcome, NeedsRights) = (null, false);
        try
        {
            ProposedPlan proposed = await Task.Run(() => _services.Plans.EndTask(name, processes, way));
            if (proposed.LeftOut is [(_, { } reason), ..])
            {
                Outcome = $"{name} was not ended. {reason}";
                return;
            }

            StepResult result = await RunAsync(proposed.Plan);
            if (result.Status == StepStatus.Succeeded)
            {
                _gone.UnionWith(processes);
                Outcome = name + (result.Message == "Ended." ? " has ended." : " has ended. " + result.Message);
            }
            else if (result.Message == EndTaskStepHandler.StillOpen)
            {
                _stillOpen = row == Selected ? row.Key : null;
                Outcome = $"{name}: {result.Message} Save it there, or end it now and lose what is not saved.";
            }
            else
            {
                Outcome = $"{name} was not ended. {result.Message}";
                NeedsRights = _shell.Rights.CanGet && result.Message.EndsWith(EndTaskStepHandler.NeedsRights, StringComparison.Ordinal);
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            Outcome = $"{name} was not ended, because SystemLens could not write it in its history. {ex.Message}";
        }
        finally
        {
            row.IsEnding = false;
            OnPropertyChanged(nameof(EndLabel));
            Refresh(reorder: false);
        }
    }

    private async Task RestartExplorerAsync(ProcessRow row)
    {
        row.IsEnding = true;
        Outcome = null;
        try
        {
            StepResult result = await RunAsync(await Task.Run(_services.Plans.RestartExplorer));
            Outcome = result.Status == StepStatus.Succeeded ? "Windows Explorer has started again." : "Windows Explorer was not restarted. " + result.Message;
        }
        catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            Outcome = "Windows Explorer was not restarted. " + ex.Message;
        }
        finally
        {
            row.IsEnding = false;
        }
    }

    /// <summary>The question on screen, or the switch in the settings, takes the place of the review. Everything else is as for any change.</summary>
    private async Task<StepResult> RunAsync(ActionPlan plan) => (await _services.Quick.RunAsync(plan.Approve(plan.Fingerprint), null, CancellationToken.None)).Steps[0].Result;

    private IReadOnlyList<ProcessReading> MembersOf(ProcessRow row) =>
        [.. _services.Monitor.Processes.Where(p => row.Id is { } id ? p.Id == id && p.StartedAt == row.StartedAt : p.Id != 0 && string.Equals(p.Name, row.Key, StringComparison.OrdinalIgnoreCase))];
}
