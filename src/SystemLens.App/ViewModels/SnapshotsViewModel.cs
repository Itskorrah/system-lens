using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;
using SystemLens.Core.History;
using SystemLens.Core.Machine;
using SystemLens.Core.Recovery;
using SystemLens.Core.Settings;

namespace SystemLens.App.ViewModels;

public sealed record SnapshotRow(Snapshot Snapshot)
{
    public string Name => Snapshot.Name;
    public string Detail => $"{When.Text(Snapshot.At)}, {Format.Plural(Snapshot.Items.Count, "fact", "facts")}";
    public override string ToString() => $"{Name}, {Detail}";
}

/// <summary>What the chosen snapshot is compared with.</summary>
public sealed record CompareWith(string Name, Snapshot? Snapshot)
{
    public override string ToString() => Name;
}

public sealed partial class DifferenceRow(SnapshotDifference difference, bool canPutBack, Action changed) : ObservableObject
{
    public SnapshotDifference Difference { get; } = difference;
    public string Name => Difference.Name;
    public string Then => Difference.Then;
    public string Now => Difference.Now;
    public bool CanPutBack { get; } = canPutBack;
    public string Note => CanPutBack ? "" : Difference.WhyNot ?? "";
    public string Kind => Difference.Kind switch { DifferenceKind.Added => "New", DifferenceKind.Gone => "Gone", _ => "Changed" };

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    partial void OnIsChosenChanged(bool value) => changed();

    public override string ToString() => $"{Name}, {Then} then, {Now} now";
}

public sealed record DifferenceGroup(string Name, string Count, IReadOnlyList<DifferenceRow> Rows)
{
    public override string ToString() => $"{Name}, {Count}";
}

/// <summary>Keeps how the PC is set up under a name, and shows later what is different.</summary>
public sealed partial class SnapshotsViewModel(AppServices services, SystemState state, ShellViewModel shell) : ObservableObject
{
    private static readonly CompareWith Today = new("How this PC is now", null);
    private Snapshot? _now;
    private int _comparing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNone), nameof(IsFull), nameof(CanTake))]
    public partial IReadOnlyList<SnapshotRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent))]
    public partial SnapshotRow? Current { get; set; }

    [ObservableProperty]
    public partial string NewName { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<CompareWith> Others { get; private set; } = [Today];

    [ObservableProperty]
    public partial CompareWith? Other { get; set; } = Today;

    [ObservableProperty]
    public partial IReadOnlyList<DifferenceGroup> Groups { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial string Unknown { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTake))]
    public partial bool IsReading { get; private set; }

    public bool HasNone => Rows.Count == 0;
    public bool HasCurrent => Current is not null;
    public bool IsFull => Rows.Count >= HistoryStore.MostSnapshots;
    public bool CanTake => !IsReading && !IsFull;

    private IEnumerable<DifferenceRow> Chosen => Groups.SelectMany(g => g.Rows).Where(r => r.IsChosen);
    public bool CanReview => Chosen.Any();
    public string ReviewLabel => Chosen.Count() is var count and > 0 ? $"Review {Format.Plural(count, "change", "changes")}" : "Review";
    public bool CanPutAnythingBack => Groups.Any(g => g.Rows.Any(r => r.CanPutBack));

    internal void Load()
    {
        long? wanted = Current?.Snapshot.Id;
        _now = null;
        Rows = [.. services.History.Snapshots().Select(s => new SnapshotRow(s))];
        Current = Rows.FirstOrDefault(r => r.Snapshot.Id == wanted) ?? (Rows.Count > 0 ? Rows[0] : null);
    }

    [RelayCommand]
    public async Task TakeAsync()
    {
        if (!CanTake)
        {
            return;
        }

        string name = NewName.Trim() is { Length: > 0 } given ? given : $"Snapshot of {DateTime.Now:d MMM}";
        Snapshot taken = services.History.AddSnapshot(await ReadAsync(name));
        NewName = "";
        Load();
        Current = Rows.FirstOrDefault(r => r.Snapshot.Id == taken.Id);
        shell.Notice = $"Saved the snapshot {taken.Name}. It describes the PC and holds none of your files, so it is not a backup.";
    }

    [RelayCommand]
    public void Delete()
    {
        if (Current?.Snapshot is { } snapshot)
        {
            shell.Confirm = new ConfirmViewModel($"Delete the snapshot {snapshot.Name}?", "Only this description is deleted. Nothing on the PC changes.", "Delete", "", _ =>
            {
                services.History.DeleteSnapshot(snapshot.Id);
                Current = null;
                Load();
            }, () => shell.Confirm = null);
        }
    }

    [RelayCommand]
    public void Review()
    {
        DifferenceRow[] chosen = [.. Chosen];
        if (Current?.Snapshot is not { } snapshot || chosen.Length == 0)
        {
            return;
        }

        IReadOnlyList<SettingRequest> settings = [.. chosen.Where(r => r.Difference.Area == SnapshotArea.Settings)
            .Select(r => services.Settings.Find(r.Difference.Key) is { } setting && setting.Choices.FirstOrDefault(c => c.Data == r.Difference.Number) is { } choice ? new SettingRequest(setting, choice) : null).OfType<SettingRequest>()];
        IReadOnlyList<(StartupEntry, bool)> startup = [.. chosen.Where(r => r.Difference.Area == SnapshotArea.Startup)
            .SelectMany(r => state.Startup.Where(e => SnapshotFacts.StartupKey(e) == r.Difference.Key).Take(1).Select(e => (e, r.Difference.Number == 1)))];
        shell.Dialog = new PlanDialogViewModel(services, services.Plans.SetAsIn($"the snapshot {snapshot.Name}", settings, startup), "Set them", Closed);
    }

    private void Closed(ActionRun? run)
    {
        shell.Dialog = null;
        if (run is not null)
        {
            _ = AfterAsync();
        }

        async Task AfterAsync()
        {
            await state.RefreshAsync();
            _now = null;
            await CompareAsync();
        }
    }

    partial void OnCurrentChanged(SnapshotRow? value)
    {
        // A snapshot is not compared with itself, and always with something older or newer that still exists.
        Others = [Today, .. Rows.Where(r => r != value).Select(r => new CompareWith(r.Name, r.Snapshot))];
        Other = Today;
        _ = CompareAsync();
    }

    partial void OnOtherChanged(CompareWith? value) => _ = CompareAsync();

    internal async Task CompareAsync()
    {
        int turn = ++_comparing;
        if (Current?.Snapshot is not { } then || Other is not { } other)
        {
            Groups = [];
            Summary = Unknown = "";
            ReportChosen();
            return;
        }

        Snapshot now = other.Snapshot ?? (_now ??= await ReadAsync("Now"));
        if (turn != _comparing)
        {
            return;
        }

        SnapshotComparison found = SnapshotComparison.Of(then, now);
        bool isToday = other.Snapshot is null;
        HashSet<string> offered = [.. isToday ? SettingsCheck.Of(services.Settings, services.WindowsSettings).Where(s => s.CanChange).Select(s => s.Setting.Id) : []];
        bool CanPutBack(SnapshotDifference d) => isToday && d.CanPutBack && (d.Area != SnapshotArea.Settings || offered.Contains(d.Key));
        Groups = [.. found.Differences.GroupBy(d => d.Area).Select(g => new DifferenceGroup(NameOf(g.Key), Format.Plural(g.Count(), "difference", "differences"), [.. g.Select(d => new DifferenceRow(d, CanPutBack(d), ReportChosen))]))];
        Summary = found.Differences.Count == 0 ? $"Nothing is different. All {Format.Count(found.Same)} facts are the same."
            : $"{Format.Plural(found.Differences.Count, "thing is", "things are")} different and {Format.Count(found.Same)} are the same.";
        Unknown = found.Unknown.Count == 0 ? "" : $"Not compared, because one of the two could not read it: {string.Join(", ", found.Unknown.Select(NameOf))}.";
        ReportChosen();
    }

    private async Task<Snapshot> ReadAsync(string name)
    {
        IsReading = true;
        try
        {
            if (state.Profile is null)
            {
                await state.RefreshAsync();
            }

            MachineProfile? profile = state.Profile;
            IReadOnlyList<StartupEntry>? startup = state.LoadedAt is null ? null : state.Startup;
            IReadOnlyList<Core.Devices.DeviceInfo>? devices = state.Devices;
            return await Task.Run(() => new SnapshotFacts
            {
                Settings = SettingsCheck.Of(services.Settings, services.WindowsSettings),
                Startup = startup,
                Apps = services.Machine.ReadApps(),
                Services = services.ServiceControl.Read(),
                Devices = devices,
                Profile = profile,
            }.Take(name, DateTimeOffset.Now));
        }
        finally
        {
            IsReading = false;
        }
    }

    private void ReportChosen()
    {
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(ReviewLabel));
        OnPropertyChanged(nameof(CanPutAnythingBack));
    }

    private static string NameOf(SnapshotArea area) => area switch
    {
        SnapshotArea.Settings => "Windows settings",
        SnapshotArea.Startup => "Startup apps",
        SnapshotArea.Apps => "Apps",
        SnapshotArea.Services => "Services",
        SnapshotArea.Drivers => "Drivers",
        SnapshotArea.Hardware => "Hardware",
        SnapshotArea.Windows => "Windows",
        _ => "Drives",
    };
}
