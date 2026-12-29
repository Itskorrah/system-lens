using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Controls;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;
using SystemLens.Core.History;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.ViewModels;

/// <param name="key">The program file name of an app, and that with the number for one of its processes.</param>
/// <param name="program">The file name of the program.</param>
public sealed partial class ProcessRow(string key, string name, string program, bool isChild, string? topicId = null) : ObservableObject
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;

    public const string NotMeasured = "–";
    public string Program { get; } = program;

    /// <summary>Set for a single process of an app.</summary>
    public int? Id { get; init; }

    /// <summary>Of an app with only one process.</summary>
    public int? ProcessId { get; set; }
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>Shows the taskbar and the desktop, so it is restarted instead of ended.</summary>
    public bool IsShell => !IsChild && Key.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    public partial string? Path { get; set; }

    [ObservableProperty]
    public partial string? Maker { get; set; }

    [ObservableProperty]
    public partial System.Windows.Media.ImageSource? Icon { get; set; }

    /// <summary>It is being ended right now.</summary>
    [ObservableProperty]
    public partial bool IsEnding { get; set; }

    public string? TopicId { get; } = topicId;
    public string Key { get; } = key;

    /// <summary>What its maker calls it, once that is known.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = name;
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

    /// <summary>A line when it is not measured, and never zero then.</summary>
    [ObservableProperty]
    public partial string Network { get; set; } = NotMeasured;

    [ObservableProperty]
    public partial string Gpu { get; set; } = "";

    /// <summary>Lightly marks the cells that stand out, by share of the whole machine.</summary>
    [ObservableProperty]
    public partial double CpuShare { get; set; }

    [ObservableProperty]
    public partial double MemoryShare { get; set; }
}

public enum ProcessSort { Name, Cpu, Memory, Disk, Network, Gpu }

public enum ProcessKind { All, Apps, Background, Windows }

public enum ActivityTab { Processes, Performance, Apps, Users, Services, Day }

public sealed partial class ActivityViewModel : PageViewModel
{
    private readonly AppServices _services;
    private readonly ShellViewModel _shell;
    private readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<int, ProcessFacts> _facts = new Dictionary<int, ProcessFacts>();
    private readonly bool _seesNetwork;
    private bool _isDescribing;

    public ActivityViewModel(AppServices services, SystemState state, ShellViewModel shell)
        : base("activity", "Activity", "\uE9D9")
    {
        _services = services;
        _shell = shell;
        _seesNetwork = services.IsDemo || services.Rights.Has;
        Performance = new PerformanceViewModel(services, state);
        Services = new ServicesViewModel(services, shell, Find);
        Users = new UsersViewModel(services, shell, NameOf);
        AppHistory = new AppHistoryViewModel(services, shell);
        services.Monitor.Sampled += (_, _) => Update();
    }

    public IReadOnlyList<MeasureViewModel> Measures { get; } = MeasureViewModel.CreateAll();
    public ObservableCollection<ProcessRow> Rows { get; } = [];

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    /// <summary>Apps have a window. Everything else runs in the background, as part of Windows or not.</summary>
    [ObservableProperty]
    public partial ProcessKind Kind { get; set; }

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

    public PerformanceViewModel Performance { get; }
    public ServicesViewModel Services { get; }
    public UsersViewModel Users { get; }
    public AppHistoryViewModel AppHistory { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPerformance), nameof(ShowsServices), nameof(ShowsUsers), nameof(ShowsApps), nameof(ShowsProcesses), nameof(ShowsDay), nameof(ShowsNow))]
    public partial ActivityTab Tab { get; set; }

    public bool ShowsPerformance => Tab == ActivityTab.Performance;
    public bool ShowsServices => Tab == ActivityTab.Services;
    public bool ShowsUsers => Tab == ActivityTab.Users;
    public bool ShowsApps => Tab == ActivityTab.Apps;
    public bool ShowsProcesses => ShowsNow || ShowsDay;
    public bool ShowsNow => Tab == ActivityTab.Processes;
    public bool ShowsDay => Tab == ActivityTab.Day;

    [ObservableProperty]
    public partial IReadOnlyList<DayChart> DayCharts { get; private set; } = [];

    [ObservableProperty]
    public partial string DayNote { get; private set; } = "";

    /// <summary>Shows one program and selects it, for example from search.</summary>
    public void Find(string program)
    {
        (Tab, Kind, Filter) = (ActivityTab.Processes, ProcessKind.All, program);
        Selected = Rows.FirstOrDefault(r => r.Key.Equals(program, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Shows the first part of one kind, such as "drive".</summary>
    public void OpenPart(string kind)
    {
        Tab = ActivityTab.Performance;
        Performance.Open(kind);
    }

    public void SortBy(ProcessSort column) => SortBy(column, column == Sort ? !Descending : column != ProcessSort.Name);

    public void SortBy(ProcessSort column, bool descending)
    {
        Descending = descending;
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

    protected override void OnHidden() => _services.Monitor.WantsNetwork = false;

    partial void OnFilterChanged(string value) => Refresh(reorder: true);

    partial void OnKindChanged(ProcessKind value) => Refresh(reorder: true);

    partial void OnTabChanged(ActivityTab value)
    {
        LoadDay();
        Update();
    }

    private void Update()
    {
        if (!IsShown)
        {
            return;
        }

        _services.Monitor.WantsNetwork = ShowsProcesses || ShowsUsers;
        MonitorFailure = _services.Monitor.Failure;
        if (ShowsServices)
        {
            _ = Services.ReadAsync();
            return;
        }

        if (ShowsApps)
        {
            return; // Loaded when it opens. It changes once a minute at most.
        }

        if (ShowsUsers)
        {
            _ = Users.ReadAsync();
            _ = DescribeAsync();
            return;
        }

        if (ShowsPerformance)
        {
            _ = Performance.ReadAsync();
            return;
        }

        IReadOnlyList<SystemSample> samples = _services.Monitor.Samples.Snapshot();
        foreach (MeasureViewModel measure in Measures)
        {
            measure.Update(samples, TimeSpan.FromMinutes(2));
        }

        Refresh(reorder: !HoldOrder);
        _ = DescribeAsync();
    }

    /// <summary>Finds out names, icons and windows beside the interface, because that opens files.</summary>
    private async Task DescribeAsync()
    {
        if (_isDescribing)
        {
            return; // The next reading asks again.
        }

        _isDescribing = true;
        try
        {
            IReadOnlyList<ProcessReading> processes = _services.Monitor.Processes;
            IReadOnlyDictionary<int, ProcessFacts> facts = await Task.Run(() =>
            {
                IReadOnlyDictionary<int, ProcessFacts> found = _services.Processes.Describe(processes);
                foreach (string path in _services.IsDemo ? [] : found.Values.Select(f => f.Path).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    _ = ProgramIcons.Of(path);
                }

                return found;
            });
            bool isFirst = _facts.Count == 0;
            _facts = facts;
            Refresh(reorder: isFirst && !HoldOrder);
        }
        finally
        {
            _isDescribing = false;
        }
    }

    private void LoadDay()
    {
        if (ShowsApps)
        {
            AppHistory.Load();
        }

        if (!ShowsDay)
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

        // What was just ended is still in the last reading.
        _gone.RemoveWhere(g => !processes.Any(p => IsSame(p, g)));
        processes = _gone.Count == 0 ? processes : [.. processes.Where(p => !_gone.Any(g => IsSame(p, g)))];

        long totalMemory = Math.Max(1, _services.Monitor.Samples.Latest?.Memory.TotalBytes ?? 1);
        var groups = ProcessGroups.ByName(processes).Where(g => (Kind == ProcessKind.All || KindOf(g) == Kind)
            && (g.Name.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase) || NameOf(g).Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase))).ToList();
        IEnumerable<ProcessGroup> sorted = Sort switch
        {
            ProcessSort.Name => groups.OrderBy(NameOf, StringComparer.CurrentCultureIgnoreCase),
            ProcessSort.Cpu => groups.OrderBy(g => g.CpuPercent).ThenBy(g => g.MemoryBytes),
            ProcessSort.Memory => groups.OrderBy(g => g.MemoryBytes),
            ProcessSort.Disk => groups.OrderBy(g => g.IoBytesPerSecond).ThenBy(g => g.MemoryBytes),
            ProcessSort.Network => groups.OrderBy(g => g.NetworkBytesPerSecond ?? -1).ThenBy(g => g.MemoryBytes),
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
            ProcessRow row = existing.GetValueOrDefault(group.Name) ?? new ProcessRow(group.Name, group.Name, group.Name, false, _services.Knowledge.ForProcess(group.Name)?.Id);
            ProcessFacts? facts = FactsOf(group);
            row.Name = NameOf(group);
            (row.Path, row.Maker) = (facts?.Path, facts?.Maker);
            row.Icon = facts?.Path is { } path && !_services.IsDemo ? ProgramIcons.Of(path) : null;
            row.CanExpand = group.Members.Count > 1;
            row.IsExpanded = row.CanExpand && _expanded.Contains(group.Name);
            row.Detail = group.Members.Count > 1 ? "(" + Format.Count(group.Members.Count) + ")" : "";
            row.ProcessId = group.Members.Count > 1 ? null : group.Members[0].Id;
            Fill(row, group.CpuPercent, group.MemoryBytes, group.IoBytesPerSecond, group.NetworkBytesPerSecond, group.GpuPercent, totalMemory);
            wanted.Add(row);
            if (!row.IsExpanded)
            {
                continue;
            }

            foreach (ProcessReading member in group.Members)
            {
                string key = group.Name + "/" + member.Id;
                ProcessRow child = existing.GetValueOrDefault(key) ?? new ProcessRow(key, "ID " + member.Id, group.Name, true) { Id = member.Id, StartedAt = member.StartedAt };
                (child.Path, child.Maker) = (_facts.GetValueOrDefault(member.Id)?.Path, _facts.GetValueOrDefault(member.Id)?.Maker);
                child.Detail = member.StartedAt is { } started ? "Started " + Format.Ago(started, DateTimeOffset.Now) : "";
                Fill(child, member.CpuPercent, member.PrivateWorkingSetBytes, member.IoBytesPerSecond, member.NetworkBytesPerSecond, member.GpuPercent, totalMemory);
                wanted.Add(child);
            }
        }

        Apply(wanted, reorder);
        if (Selected is { } selected && !Rows.Contains(selected))
        {
            Selected = null; // Never the next row instead, because Delete would end that one.
        }

        OnPropertyChanged(nameof(SelectionTitle));
        OnPropertyChanged(nameof(SelectionText));
        Summary = $"{Format.Plural(groups.Count, "app", "apps")} with {Format.Plural(groups.Sum(g => g.Members.Count), "process", "processes")}" + (_seesNetwork ? "" : ". Windows shows what each app does on the network only to administrators.");
    }

    private static bool IsSame(ProcessReading process, RunningProcess other) => process.Id == other.Id && (process.StartedAt?.ToFileTime() ?? 0) == other.StartedAt;

    /// <summary>What speaks for the whole app: the process with a window, or else the largest.</summary>
    private ProcessFacts? FactsOf(ProcessGroup group) =>
        group.Members.Select(m => _facts.GetValueOrDefault(m.Id)).OfType<ProcessFacts>().OrderByDescending(f => f.HasWindow).ThenByDescending(f => f.Path is not null).FirstOrDefault();

    private string NameOf(ProcessGroup group) => FactsOf(group)?.Title ?? group.Name;

    private ProcessKind KindOf(ProcessGroup group) => FactsOf(group) switch
    {
        { HasWindow: true } => ProcessKind.Apps,
        { IsOfWindows: true } => ProcessKind.Windows,
        _ => ProcessKind.Background,
    };

    private static void Fill(ProcessRow row, double cpu, long memory, double disk, double? network, double gpu, long totalMemory)
    {
        row.Cpu = cpu < 0.05 ? "0%" : cpu < 10 ? cpu.ToString("0.0") + "%" : Format.Percent(cpu);
        row.Memory = Format.Bytes(memory);
        row.Disk = disk < 1024 ? "0" : Format.Rate(disk);
        row.Network = network is not { } moved ? ProcessRow.NotMeasured : moved < 100 ? "0" : Format.Rate(moved);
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
