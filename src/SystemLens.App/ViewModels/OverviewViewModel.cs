using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Controls;
using SystemLens.App.Services;
using SystemLens.Core.Diagnostics;
using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.ViewModels;

/// <summary>One live measure with its recent history.</summary>
public sealed partial class MeasureViewModel(string title, string topicId, ValueKind kind, double? maximum, Func<SystemSample, double?> read, Func<SystemSample, string> detail) : ObservableObject
{
    public string Title { get; } = title;
    public string TopicId { get; } = topicId;

    [ObservableProperty]
    public partial string Value { get; private set; } = "";

    [ObservableProperty]
    public partial string Detail { get; private set; } = "";

    [ObservableProperty]
    public partial ChartData? Chart { get; private set; }

    public void Update(IReadOnlyList<SystemSample> samples, TimeSpan window)
    {
        if (samples.Count == 0)
        {
            return;
        }

        SystemSample latest = samples[^1];
        double? value = read(latest);
        Value = value is { } v ? LineChart.Describe(v, kind) : "No data";
        Detail = value is null ? "Windows did not report this" : detail(latest);
        DateTimeOffset from = latest.At - window;
        Chart = new ChartData([.. samples.Where(s => s.At >= from).Select(s => new ChartPoint(s.At, read(s)))], from, latest.At, TimeSpan.FromSeconds(12), maximum, kind);
    }

    public static IReadOnlyList<MeasureViewModel> CreateAll() =>
    [
        new("Processor", "cpu", ValueKind.Percent, 100, s => s.CpuPercent, _ => "of total capacity"),
        new("Memory", "memory", ValueKind.Percent, 100, s => s.Memory.InUsePercent, s => $"{Format.Bytes(s.Memory.AvailableBytes)} available"),
        new("Disk", "disk-activity", ValueKind.Percent, 100, s => s.DiskActivePercent, s => $"{Format.Rate((s.DiskReadBytesPerSecond ?? 0) + (s.DiskWriteBytesPerSecond ?? 0))} in total"),
        new("Graphics", "gpu", ValueKind.Percent, 100, s => s.GpuPercent, _ => "busiest engine"),
        new("Network", "network-activity", ValueKind.Rate, null, s => s.NetworkReceiveBytesPerSecond + s.NetworkSendBytesPerSecond, s => $"{Format.Rate(s.NetworkReceiveBytesPerSecond ?? 0)} in, {Format.Rate(s.NetworkSendBytesPerSecond ?? 0)} out"),
    ];
}

public sealed partial class FindingViewModel(Finding finding, bool isOpen) : ObservableObject
{
    public Finding Finding { get; } = finding;
    public string Level { get; } = finding.Level switch { FindingLevel.Attention => "Needs attention", FindingLevel.Opportunity => "Could be better", _ => "Good to know" };
    public string Icon { get; } = finding.Level switch { FindingLevel.Attention => "\uE7BA", FindingLevel.Opportunity => "\uE82F", _ => "\uE946" };
    public string Basis { get; } = finding.Confidence == Confidence.Measured ? "Reported directly by Windows" : "Concluded from measurements, so other causes are possible";

    [ObservableProperty]
    public partial bool IsOpen { get; set; } = isOpen;
}

public sealed record VolumeViewModel(string Name, string Free, string Detail, double UsedShare, bool IsLow);

public sealed record TopApp(string Name, string Cpu, string Memory, string? TopicId);

public sealed partial class OverviewViewModel : PageViewModel
{
    private readonly AppServices _services;
    private readonly SystemState _state;
    private DateTimeOffset _lastDiagnosis;

    public OverviewViewModel(AppServices services, SystemState state, ShellViewModel shell)
        : base("overview", "Overview", "\uE80F")
    {
        _services = services;
        _state = state;
        Shell = shell;
        state.Changed += (_, _) => Diagnose();
        services.Monitor.Sampled += (_, _) => Update();
    }

    public ShellViewModel Shell { get; }
    public IReadOnlyList<MeasureViewModel> Measures { get; } = MeasureViewModel.CreateAll();
    public ObservableCollection<FindingViewModel> Findings { get; } = [];
    public ObservableCollection<FindingViewModel> Hidden { get; } = [];

    [ObservableProperty]
    public partial string HiddenLabel { get; private set; } = "";

    [ObservableProperty]
    public partial bool ShowsHidden { get; private set; }

    [ObservableProperty]
    public partial string Headline { get; private set; } = "Looking at your PC";

    [ObservableProperty]
    public partial string Subtitle { get; private set; } = "Reading hardware, recent errors and startup apps. Nothing is changed.";

    [ObservableProperty]
    public partial IReadOnlyList<VolumeViewModel> Volumes { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<TopApp> TopApps { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsChecked { get; private set; }

    [ObservableProperty]
    public partial string? MonitorFailure { get; private set; }

    [RelayCommand]
    public void Hide(FindingViewModel row)
    {
        // Something may have happened since the row was drawn, and the user hides what is true now.
        _services.HiddenFindings.Hide(_state.Diagnose().FirstOrDefault(f => f.RuleId == row.Finding.RuleId && f.Subject == row.Finding.Subject) ?? row.Finding);
        Diagnose();
    }

    [RelayCommand]
    public void Unhide(FindingViewModel row)
    {
        _services.HiddenFindings.Show(row.Finding);
        Diagnose();
    }

    [RelayCommand]
    public void ToggleHidden()
    {
        ShowsHidden = !ShowsHidden;
        Diagnose();
    }

    protected override void OnShown() => Update();

    private void Update()
    {
        if (!IsShown)
        {
            return;
        }

        MonitorFailure = _services.Monitor.Failure;
        IReadOnlyList<SystemSample> samples = _services.Monitor.Samples.Snapshot();
        foreach (MeasureViewModel measure in Measures)
        {
            measure.Update(samples, TimeSpan.FromMinutes(1));
        }

        TopApps = [.. ProcessGroups.ByName(_services.Monitor.Processes)
            .OrderByDescending(g => g.CpuPercent >= 1 ? g.CpuPercent : 0).ThenByDescending(g => g.MemoryBytes)
            .Take(5)
            .Select(g => new TopApp(g.Name, Format.Percent(g.CpuPercent), Format.Bytes(g.MemoryBytes), _services.Knowledge.ForProcess(g.Name)?.Id))];

        if (_state.Profile is not null && DateTimeOffset.Now - _lastDiagnosis > TimeSpan.FromSeconds(15))
        {
            Diagnose();
        }
    }

    private void Diagnose()
    {
        if (_state.Profile is not { } profile)
        {
            if (_state.LoadedAt is not null)
            {
                Headline = "SystemLens could not read this PC";
                Subtitle = string.Join(" ", _state.Problems);
            }

            return;
        }

        _lastDiagnosis = DateTimeOffset.Now;
        IReadOnlyList<Finding> all = _state.Diagnose();
        ILookup<bool, Finding> split = all.ToLookup(_services.HiddenFindings.Hides);
        Finding[] findings = [.. split[false]];
        Finding[] hidden = [.. split[true]];
        Redraw(Findings, findings);
        Redraw(Hidden, hidden);
        ShowsHidden &= hidden.Length > 0;
        HiddenLabel = hidden.Length == 0 ? "" : ShowsHidden ? "Close hidden findings" : "Show " + Format.Plural(hidden.Length, "hidden finding", "hidden findings");

        int attention = findings.Count(f => f.Level == FindingLevel.Attention);
        int other = findings.Length - attention;
        (int checks, IReadOnlyList<string> missing) = _state.Coverage();
        Headline = (attention, other) switch
        {
            (0, 0) when missing.Count > 0 => "Nothing found in what could be checked",
            (0, 0) => "Nothing needs your attention",
            (0, 1) => "Nothing urgent, and one thing worth knowing",
            (0, _) => $"Nothing urgent, and {other} things worth knowing",
            (1, _) => "One thing needs your attention",
            _ => $"{attention} things need your attention",
        };
        Subtitle = $"{SystemState.Describe(profile.OperatingSystem)}, running for {Format.Duration(DateTimeOffset.Now - profile.OperatingSystem.BootedAt)}. "
            + $"{Format.Plural(checks, "check", "checks")} made, from readings taken at {(_state.LoadedAt ?? _lastDiagnosis).LocalDateTime:t}."
            + (missing.Count > 0 ? $" Not checked, because Windows did not report it: {string.Join(", ", missing)}." : "")
            + (_state.Problems.Count > 0 ? " " + string.Join(" ", _state.Problems) : "");
        IsChecked = true;
        Volumes = [.. profile.Volumes.Select(v => new VolumeViewModel(
            v.DisplayName,
            Format.Bytes(v.FreeBytes) + " free",
            $"{Format.Bytes(v.UsedBytes)} used of {Format.Bytes(v.TotalBytes)}",
            v.TotalBytes > 0 ? (double)v.UsedBytes / v.TotalBytes : 0,
            all.Any(f => f.RuleId == "storage.low-space" && f.Title.StartsWith(v.Root.TrimEnd('\\'), StringComparison.Ordinal))))];
    }

    /// <summary>Replacing equal rows would close what the user has open, so only a real difference redraws the list.</summary>
    private static void Redraw(ObservableCollection<FindingViewModel> rows, IReadOnlyList<Finding> findings)
    {
        if (findings.Select(f => (f.Title, f.Subject)).SequenceEqual(rows.Select(f => (f.Finding.Title, f.Finding.Subject))))
        {
            return;
        }

        HashSet<string> open = [.. rows.Where(f => f.IsOpen).Select(f => f.Finding.Title)];
        rows.Clear();
        foreach (Finding finding in findings)
        {
            rows.Add(new FindingViewModel(finding, open.Contains(finding.Title)));
        }
    }
}
