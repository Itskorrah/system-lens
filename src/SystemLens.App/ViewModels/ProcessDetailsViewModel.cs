using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.ViewModels;

/// <summary>One process of the app that the details are about.</summary>
public sealed record ProcessChoice(ProcessReading Process, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Everything about one process at a time.</summary>
public sealed partial class ProcessDetailsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly ShellViewModel _shell;
    private readonly ProcessFacts? _facts;
    private ProcessDetails? _details;
    private string? _hosted;
    private ProcessReading? _last;
    private bool _isGone;
    private bool _isReading;

    public ProcessDetailsViewModel(AppServices services, ShellViewModel shell, string title, IReadOnlyList<ProcessReading> processes, ProcessFacts? facts)
    {
        (_services, _shell, Title, _facts) = (services, shell, title, facts);
        Maker = facts?.Maker is { } maker ? "By " + maker : null;
        Choices = [.. processes.OrderByDescending(p => p.PrivateWorkingSetBytes).Select(p => new ProcessChoice(p, $"ID {p.Id}, {Format.Bytes(p.PrivateWorkingSetBytes)}"))];
        Selected = Choices[0];
        services.Monitor.Sampled += OnSampled;
    }

    public string Title { get; }
    public string? Maker { get; }
    public IReadOnlyList<ProcessChoice> Choices { get; }
    public bool HasChoices => Choices.Count > 1;
    public ObservableCollection<LiveFact> Facts { get; } = [];

    [ObservableProperty]
    public partial ProcessChoice Selected { get; set; }

    /// <summary>Why something is missing. Null when nothing is.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>The first reading, which the page waits for.</summary>
    internal Task Loading { get; private set; } = Task.CompletedTask;

    [RelayCommand]
    public void Close()
    {
        _services.Monitor.Sampled -= OnSampled;
        _shell.Details = null;
    }

    public string AsText() => string.Join(Environment.NewLine, Facts.Select(f => f.ToString()).Prepend(Title));

    partial void OnSelectedChanged(ProcessChoice value)
    {
        if (value is not null)
        {
            (_details, _isGone, _last, _hosted) = (null, false, null, null);
            Loading = LoadAsync(value);
        }
    }

    /// <summary>What a process has done so far grows, and its priority can change.</summary>
    private void OnSampled(object? sender, EventArgs e)
    {
        Show();
        if (!_isReading && !_isGone)
        {
            _ = LoadAsync(Selected);
        }
    }

    private async Task LoadAsync(ProcessChoice choice)
    {
        ProcessReading process = choice.Process;
        _isReading = true;
        ProcessDetails? details;
        string hosted;
        try
        {
            (details, hosted) = await Task.Run(() => (_services.Processes.Read(new RunningProcess(process.Id, process.StartedAt?.ToFileTime() ?? 0, process.Name)),
                string.Join(", ", _services.ServiceControl.Read()?.Where(s => s.ProcessId == process.Id).Select(s => s.DisplayName) ?? [])));
        }
        finally
        {
            _isReading = false;
        }

        if (choice == Selected)
        {
            (_details, _isGone) = (details ?? _details, details is null);
            _hosted = _isGone ? _hosted : hosted;
            Show();
        }
    }

    private void Show()
    {
        ProcessReading process = Selected.Process;
        IReadOnlyList<ProcessReading> all = _services.Monitor.Processes;
        ProcessReading? now = all.FirstOrDefault(p => p.Id == process.Id && p.StartedAt == process.StartedAt);
        ProcessReading last = _last = now ?? _last ?? process;

        // Numbers are given out again, so only one that was there before can have started it.
        string? parent = all.FirstOrDefault(p => p.Id == process.ParentId && p.Id != 0 && p.StartedAt <= process.StartedAt)?.Name;
        LiveFact.Fill(Facts,
        [
            ("Program file", _facts?.Path),
            ("Services in it", _hosted),
            ("Started with", _details?.CommandLine),
            ("Account", _details?.User),
            ("Administrator rights", _details?.IsElevated switch { true => "Yes", false => "No", null => null }),
            ("Process ID", process.Id.ToString(CultureInfo.CurrentCulture)),
            ("Started by", parent is null ? "A program that has ended" : $"{parent} (ID {process.ParentId})"),
            ("Started", process.StartedAt is { } started ? $"{started.LocalDateTime:g}, {Format.Ago(started, DateTimeOffset.Now)}" : null),
            ("Priority", Name(_details?.Priority)),
            ("Built for", _details?.Architecture),
            ("Processor", last.CpuPercent.ToString("0.0", CultureInfo.CurrentCulture) + "%" + (_details?.ProcessorTime is { } time ? $", {Format.Duration(time)} of work so far" : "")),
            ("Memory", $"{Format.Bytes(last.PrivateWorkingSetBytes)}, {Format.Bytes(last.CommitBytes)} promised"),
            ("Read and written", _details is { ReadBytes: { } read, WrittenBytes: { } written } ? $"{Format.Bytes(read)} and {Format.Bytes(written)} so far" : null),
            ("Network", last.NetworkBytesPerSecond is { } moved ? Format.Rate(moved) : null),
            ("Threads", Format.Count(last.ThreadCount)),
            ("Handles", Format.Count(last.HandleCount)),
        ]);
        Note = _isGone || (now is null && all.Count > 0) ? "It has ended. These are its last readings."
            : _details is null ? "Asking Windows"
            : _details.User is null || _details.CommandLine is null ? _shell.Rights.CanGet ? "Windows tells the rest only with administrator rights." : "Windows does not tell the rest." : null;
    }

    internal static string? Name(ProcessPriority? priority) => priority switch
    {
        ProcessPriority.Idle => "Low",
        ProcessPriority.BelowNormal => "Below normal",
        ProcessPriority.Normal => "Normal",
        ProcessPriority.AboveNormal => "Above normal",
        ProcessPriority.High => "High",
        ProcessPriority.Realtime => "Realtime",
        _ => null,
    };
}
