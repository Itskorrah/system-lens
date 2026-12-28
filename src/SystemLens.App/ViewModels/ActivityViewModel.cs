using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Controls;
using SystemLens.App.Services;
using SystemLens.Core.Formatting;
using SystemLens.Core.History;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.ViewModels;

public sealed partial class ProcessRow(string key, string name, bool isChild, string? topicId = null) : ObservableObject
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;

    public string? TopicId { get; } = topicId;
    public string Key { get; } = key;
    public string Name { get; } = name;
    public bool IsChild { get; } = isChild;

    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    [ObservableProperty]
    public partial bool CanExpand { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial string Cpu { get; set; } = "";

    [ObservableProperty]
    public partial string Memory { get; set; } = "";

    [ObservableProperty]
    public partial string Disk { get; set; } = "";

    [ObservableProperty]
    public partial string Gpu { get; set; } = "";

    /// <summary>Lightly marks the cells that stand out, by share of the whole machine.</summary>
    [ObservableProperty]
    public partial double CpuShare { get; set; }

    [ObservableProperty]
    public partial double MemoryShare { get; set; }
}

public enum ProcessSort { Name, Cpu, Memory, Disk, Gpu }

public sealed partial class ActivityViewModel : PageViewModel
{
    private readonly AppServices _services;
    private readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);

    public ActivityViewModel(AppServices services)
        : base("activity", "Activity", "\uE9D9")
    {
        _services = services;
        services.Monitor.Sampled += (_, _) => Update();
    }

    public IReadOnlyList<MeasureViewModel> Measures { get; } = MeasureViewModel.CreateAll();
    public ObservableCollection<ProcessRow> Rows { get; } = [];

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    public partial ProcessSort Sort { get; set; } = ProcessSort.Memory;

    [ObservableProperty]
    public partial bool Descending { get; set; } = true;

    [ObservableProperty]
    public partial string Summary { get; private set; } = "Waiting for the first reading";

    /// <summary>The order freezes while the pointer is over the list, so a row does not move away from a click.</summary>
    public bool HoldOrder { get; set; }

    [ObservableProperty]
    public partial string? MonitorFailure { get; private set; }

    [ObservableProperty]
    public partial bool ShowDay { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<DayChart> DayCharts { get; private set; } = [];

    [ObservableProperty]
    public partial string DayNote { get; private set; } = "";

    public void SortBy(ProcessSort column)
    {
        Descending = column == Sort ? !Descending : column != ProcessSort.Name;
        Sort = column;
        Refresh(reorder: true);
    }

    [RelayCommand]
    public void Toggle(ProcessRow row)
    {
        if (!_expanded.Remove(row.Key))
        {
            _expanded.Add(row.Key);
        }

        Refresh(reorder: true);
    }

    protected override void OnShown()
    {
        Update();
        LoadDay();
    }

    partial void OnFilterChanged(string value) => Refresh(reorder: true);

    partial void OnShowDayChanged(bool value) => LoadDay();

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
            measure.Update(samples, TimeSpan.FromMinutes(2));
        }

        Refresh(reorder: !HoldOrder);
    }

    private void LoadDay()
    {
        if (!ShowDay)
        {
            return;
        }

        DateTimeOffset now = DateTimeOffset.Now;
        DateTimeOffset from = now.AddDays(-1);
        IReadOnlyList<MinuteRecord> minutes = _services.History.Minutes(from);
        DayChart Chart(string title, string topic, Func<MinuteRecord, double?> read) => new(title, topic,
            new ChartData([.. minutes.Select(m => new ChartPoint(m.Minute, read(m)))], from, now, TimeSpan.FromMinutes(3), 100, ValueKind.Percent));
        DayCharts =
        [
            Chart("Processor", "cpu", m => m.CpuPercent),
            Chart("Memory", "memory", m => m.MemoryPercent),
            Chart("Disk", "disk-activity", m => m.DiskActivePercent),
            Chart("Graphics", "gpu", m => m.GpuPercent),
        ];
        DayNote = minutes.Count == 0
            ? "Nothing recorded yet. SystemLens saves one average per minute while it is open."
            : $"{Format.Plural(minutes.Count, "minute", "minutes")} recorded in the last 24 hours. Gaps are times when SystemLens was closed.";
    }

    private void Refresh(bool reorder)
    {
        IReadOnlyList<ProcessReading> processes = _services.Monitor.Processes;
        if (processes.Count == 0)
        {
            return;
        }

        long totalMemory = Math.Max(1, _services.Monitor.Samples.Latest?.Memory.TotalBytes ?? 1);
        var groups = ProcessGroups.ByName(processes).Where(g => g.Name.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        IEnumerable<ProcessGroup> sorted = Sort switch
        {
            ProcessSort.Name => groups.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase),
            ProcessSort.Cpu => groups.OrderBy(g => g.CpuPercent).ThenBy(g => g.MemoryBytes),
            ProcessSort.Memory => groups.OrderBy(g => g.MemoryBytes),
            ProcessSort.Disk => groups.OrderBy(g => g.IoBytesPerSecond).ThenBy(g => g.MemoryBytes),
            _ => groups.OrderBy(g => g.GpuPercent).ThenBy(g => g.MemoryBytes),
        };
        if (Descending)
        {
            sorted = sorted.Reverse();
        }

        var existing = Rows.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);
        var wanted = new List<ProcessRow>();
        foreach (ProcessGroup group in sorted)
        {
            ProcessRow row = existing.GetValueOrDefault(group.Name) ?? new ProcessRow(group.Name, group.Name, false, _services.Knowledge.ForProcess(group.Name)?.Id);
            row.CanExpand = group.Members.Count > 1;
            row.IsExpanded = row.CanExpand && _expanded.Contains(group.Name);
            row.Detail = group.Members.Count > 1 ? Format.Count(group.Members.Count) + " processes" : "ID " + group.Members[0].Id;
            Fill(row, group.CpuPercent, group.MemoryBytes, group.IoBytesPerSecond, group.GpuPercent, totalMemory);
            wanted.Add(row);
            if (!row.IsExpanded)
            {
                continue;
            }

            foreach (ProcessReading member in group.Members)
            {
                string key = group.Name + "/" + member.Id;
                ProcessRow child = existing.GetValueOrDefault(key) ?? new ProcessRow(key, "ID " + member.Id, true);
                child.Detail = member.StartedAt is { } started ? "Started " + Format.Ago(started, DateTimeOffset.Now) : "";
                Fill(child, member.CpuPercent, member.PrivateWorkingSetBytes, member.IoBytesPerSecond, member.GpuPercent, totalMemory);
                wanted.Add(child);
            }
        }

        Apply(wanted, reorder);
        Summary = $"{Format.Plural(groups.Count, "app", "apps")} with {Format.Plural(groups.Sum(g => g.Members.Count), "process", "processes")}";
    }

    private static void Fill(ProcessRow row, double cpu, long memory, double disk, double gpu, long totalMemory)
    {
        row.Cpu = cpu < 0.05 ? "0%" : cpu < 10 ? cpu.ToString("0.0") + "%" : Format.Percent(cpu);
        row.Memory = Format.Bytes(memory);
        row.Disk = disk < 1024 ? "0" : Format.Rate(disk);
        row.Gpu = gpu < 0.5 ? "0%" : Format.Percent(gpu);
        row.CpuShare = cpu / 100;
        row.MemoryShare = (double)memory / totalMemory;
    }

    /// <summary>Edits the list in place, so selection, focus and scroll position survive each update.</summary>
    private void Apply(List<ProcessRow> wanted, bool reorder)
    {
        HashSet<ProcessRow> keep = [.. wanted];
        for (int i = Rows.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(Rows[i]))
            {
                Rows.RemoveAt(i);
            }
        }

        if (!reorder)
        {
            HashSet<ProcessRow> present = [.. Rows];
            foreach (ProcessRow row in wanted.Where(r => !r.IsChild && !present.Contains(r)))
            {
                Rows.Add(row);
            }

            return;
        }

        for (int i = 0; i < wanted.Count; i++)
        {
            if (i < Rows.Count && ReferenceEquals(Rows[i], wanted[i]))
            {
                continue;
            }

            int at = Rows.IndexOf(wanted[i]);
            if (at >= 0)
            {
                Rows.Move(at, i);
            }
            else
            {
                Rows.Insert(i, wanted[i]);
            }
        }
    }
}

public sealed record DayChart(string Title, string TopicId, ChartData Data);
