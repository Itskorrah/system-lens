using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Controls;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Changes;
using SystemLens.Core.Formatting;
using SystemLens.Core.History;
using SystemLens.Core.Machine;
using SystemLens.Core.Profiles;

namespace SystemLens.App.ViewModels;

public sealed record StartupRow(StartupEntry Entry, bool IsAdministrator)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Name}, {State}";

    public string Name => Entry.Source is StartupSource.UserFolder or StartupSource.MachineFolder ? System.IO.Path.GetFileNameWithoutExtension(Entry.Name) : Entry.Name;
    public string Publisher => Entry.Publisher ?? (Entry.TargetExists == false ? "Program not found" : "Publisher not stated");
    public bool IsEnabled => Entry.IsEnabled;
    public string State => Entry.IsEnabled ? "On" : "Off";
    public bool CanChange => IsAdministrator || !Entry.RequiresAdmin;
    public string Scope => Entry.RequiresAdmin ? "All users" : "Only you";
    public string Action => Entry.IsEnabled ? "Turn off" : "Turn on";
}

public sealed partial class StartupViewModel : PageViewModel
{
    private readonly AppServices _services;
    private readonly SystemState _state;
    private readonly ShellViewModel _shell;

    public StartupViewModel(AppServices services, SystemState state, ShellViewModel shell)
        : base("startup", "Startup apps", "\uE7E8")
    {
        _services = services;
        _state = state;
        _shell = shell;
        state.Changed += (_, _) => Load();
    }

    [ObservableProperty]
    public partial IReadOnlyList<StartupRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = "Reading startup entries";

    public string AllUsersNote => _services.Rights.Has ? "Entries for all users change for everybody who uses this PC."
        : "Entries for all users need administrator rights. Change those in Windows Settings, or give SystemLens the rights in its settings.";

    [RelayCommand]
    public void Change(StartupRow row)
    {
        ProposedPlan plan = _services.Plans.Startup(row.Entry, !row.IsEnabled);
        _shell.Dialog = new PlanDialogViewModel(_services, plan, row.Action, run =>
        {
            _shell.Dialog = null;
            if (run is not null)
            {
                _ = _state.RefreshStartupAsync();
            }
        });
    }

    [RelayCommand]
    public void OpenWindowsSettings() => _shell.Navigate("ms-settings:startupapps");

    private void Load()
    {
        Rows = [.. _state.Startup.Select(e => new StartupRow(e, _services.Rights.Has)).OrderByDescending(r => r.IsEnabled).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
        int on = Rows.Count(r => r.IsEnabled);
        Summary = Rows.Count == 0 ? "No apps are set to start when you sign in." : $"{on} of {Rows.Count} start when you sign in";
    }
}

public sealed record Fact(string Label, string Value, string? TopicId = null)
{
    public bool HasTopic => TopicId is not null;
}

public sealed record FactGroup(string Title, IReadOnlyList<Fact> Facts);

public sealed partial class MachineViewModel : PageViewModel
{
    private readonly SystemState _state;

    public MachineViewModel(SystemState state)
        : base("machine", "This PC", "\uE977")
    {
        _state = state;
        state.Changed += (_, _) => Load();
    }

    [ObservableProperty]
    public partial IReadOnlyList<FactGroup> Groups { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> Unavailable { get; private set; } = [];

    /// <summary>Plain text for a support request. It holds no serial numbers, names or addresses.</summary>
    public string AsText()
    {
        var text = new StringBuilder();
        foreach (FactGroup group in Groups)
        {
            text.AppendLine(group.Title);
            foreach (Fact fact in group.Facts)
            {
                text.Append("  ").Append(fact.Label).Append(": ").AppendLine(fact.Value);
            }
        }

        return text.ToString();
    }

    private void Load()
    {
        if (_state.Profile is not { } p)
        {
            return;
        }

        var groups = new List<FactGroup>();
        void Add(string title, params Fact?[] facts)
        {
            Fact[] known = [.. facts.OfType<Fact>().Where(f => f.Value.Length > 0)];
            if (known.Length > 0)
            {
                groups.Add(new FactGroup(title, known));
            }
        }

        static Fact? Optional(string label, string? value, string? topic = null) => string.IsNullOrWhiteSpace(value) ? null : new Fact(label, value, topic);

        OperatingSystemInfo os = p.OperatingSystem;
        Add("Windows",
            new Fact("Version", SystemState.Describe(os), "windows-version"),
            new Fact("Type", os.Architecture == "arm64" ? "64-bit, Arm processor" : "64-bit"),
            Optional("Installed", os.InstalledAt?.LocalDateTime.ToString("d MMMM yyyy", CultureInfo.CurrentCulture)),
            new Fact("Last full start", When.Text(os.BootedAt), "restart"));
        if (p.Processor is { } cpu)
        {
            Add("Processor",
                new Fact("Model", cpu.Name),
                new Fact("Cores", $"{cpu.Cores} cores, {cpu.LogicalProcessors} threads", "cpu"),
                Optional("Base speed", cpu.BaseMegahertz is { } mhz ? (mhz / 1000.0).ToString("0.0", CultureInfo.CurrentCulture) + " GHz" : null));
        }

        Add("Memory",
        [
            new Fact("Installed", Format.Bytes(p.MemoryModules.Count > 0 ? p.MemoryModules.Sum(m => m.CapacityBytes) : p.TotalMemoryBytes), "memory"),
            Optional("Slots", p.MemorySlots is { } slots && p.MemoryModules.Count > 0 ? $"{p.MemoryModules.Count} of {slots} in use" : null),
            .. p.MemoryModules.Select(m => new Fact(m.Slot, Format.Bytes(m.CapacityBytes) + (m.ConfiguredMegatransfers is { } speed ? $" at {speed} MT/s" : ""), "memory-speed")),
        ]);
        foreach (GraphicsAdapter gpu in p.Graphics)
        {
            Add(p.Graphics.Count == 1 ? "Graphics" : "Graphics, " + gpu.Name,
                new Fact("Model", gpu.Name, "gpu"),
                Optional("Own memory", gpu.DedicatedMemoryBytes is { } bytes ? Format.Bytes(bytes) : null),
                Optional("Driver", gpu.DriverVersion is null ? null : gpu.DriverVersion + (gpu.DriverDate is { } date ? $", dated {date:d MMM yyyy}" : "")));
        }

        Add("Displays", [.. p.Displays.Select(d => new Fact(d.Name, $"{d.Width} × {d.Height} at {d.RefreshHertz} Hz" + (d.HighestRefreshHertzAtResolution > d.RefreshHertz + 9 ? $", up to {d.HighestRefreshHertzAtResolution} Hz" : ""), "refresh-rate"))]);
        Add("Drives", [.. p.Drives.Select(d => new Fact(d.Model,
            string.Join(", ", new[]
            {
                Format.Bytes(d.SizeBytes),
                (d.Bus + " " + (d.Media switch { DriveMedia.SolidState => "solid-state drive", DriveMedia.HardDisk => "hard disk", _ => "drive" })).Trim(),
                d.Health switch { DriveHealth.Healthy => "reports healthy", DriveHealth.Unknown => "health not reported", _ => "reports a problem" },
            }), "drive-health"))]);
        if (p.Battery is { } battery)
        {
            Add("Battery",
                new Fact("Charge", (battery.ChargePercent is { } charge ? charge + "%" : "Not reported") + (battery.OnMains ? ", plugged in" : "")),
                Optional("Capacity", battery.HealthPercent is { } health ? Format.Percent(health) + " of the original" : null, "battery"));
        }

        Add("System", Optional("Model", p.SystemModel), Optional("Motherboard", p.Motherboard), Optional("Firmware", p.Firmware));
        Groups = groups;
        Unavailable = p.Unavailable;
    }
}

public sealed partial class RunViewModel(ActionRun run) : ObservableObject
{
    public ActionRun Run { get; } = run;
    public string Title { get; } = run.Plan.Title;
    public string StartedAt { get; } = ViewModels.When.Text(run.StartedAt);
    public IReadOnlyList<PlanStepViewModel> Steps { get; } = [.. run.Steps.Select(s => new PlanStepViewModel(s.Index, s.Step, s.Step.Before.Description, s.Step.ProposedState) { Result = Told(run, s.Result) })];
    public bool CanRestore { get; } = run.CanRestore;
    /// <summary>Shown instead of the steps when the record cannot be read.</summary>
    public string? Note { get; } = run.IsReadable ? null
        : "This record is damaged or was written by another version of SystemLens, so it can be neither shown nor undone here. It is kept as it is. The version that wrote it can still read it.";
    public string Status { get; } = !run.IsReadable ? "Cannot be read" : run.Steps.Any(s => s.Result.Status == StepStatus.Restored)
        ? run.CanRestore ? "Partly put back" : run.Steps.Any(s => IsLeftAlone(s.Result)) ? "Put back, except newer choices" : "Put back"
        : run.Status switch
        {
            RunStatus.Completed => "Done",
            RunStatus.Partial => "Partly done",
            RunStatus.Failed => "Nothing changed",
            RunStatus.Cancelled => "Stopped",
            RunStatus.Interrupted => "SystemLens closed before this finished",
            _ => "Running",
        };

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>For something that was being deleted for good when SystemLens stopped, says what is gone and what is left now.</summary>
    public async Task LookAsync(Func<PlanStep, StepState> look)
    {
        foreach (PlanStepViewModel row in Steps.Where(_ => Run.Status == RunStatus.Interrupted))
        {
            if (Run.Steps.First(s => s.Index == row.Index) is { Step: DeleteStep step, Result.Status: StepStatus.Started } record)
            {
                string message = await Task.Run(() => Compare(step, look));
                row.Result = record.Result with { Message = message };
            }
        }
    }

    private static string Compare(DeleteStep step, Func<PlanStep, StepState> look)
    {
        StepState now;
        try
        {
            now = look(step);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "SystemLens stopped while deleting this. What is left could not be checked: " + ex.Message;
        }

        return now.Token == step.Before.Token ? "SystemLens stopped before anything was deleted. Everything is still there."
            : now.Token == "unreadable" ? "SystemLens stopped while deleting this. Some folders in it cannot be read, so what is left could not be counted."
            : now.Token != "missing" ? $"SystemLens stopped in the middle. Before: {step.Before.Description}. Still there: {now.Description}. The rest was deleted for good."
            : Directory.Exists(Path.GetPathRoot(step.Path)) ? $"SystemLens stopped here, and nothing is left. {step.Before.Description} were deleted for good."
            : "SystemLens stopped while deleting this. The drive is not connected, so what is left cannot be checked.";
    }

    private static bool IsLeftAlone(StepResult result) => result.Message.StartsWith(ActionExecutor.LeftAlone, StringComparison.Ordinal);

    private static StepResult Told(ActionRun run, StepResult result) => run.Status == RunStatus.Interrupted && result.Status == StepStatus.Started && !result.Message.StartsWith(ActionExecutor.UndoFailed, StringComparison.Ordinal)
        ? result with { Message = "SystemLens stopped here, so it is not certain that this was changed." + (result.CanRestore ? " It can still be undone." : "") }
        : result;
}

public sealed record StabilityRow(string When, string What, string Detail)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{What}, {When}";
}

public enum HistoryTab { Changes, Snapshots, Moving, Problems, Space }

public sealed partial class HistoryViewModel : PageViewModel
{
    internal const int PageSize = 100;
    private int _listed = PageSize;
    private readonly AppServices _services;
    private readonly SystemState _state;
    private readonly ShellViewModel _shell;

    public HistoryViewModel(AppServices services, SystemState state, ShellViewModel shell)
        : base("history", "History", "\uE81C")
    {
        _services = services;
        _state = state;
        _shell = shell;
        Snapshots = new SnapshotsViewModel(services, state, shell);
        Moving = new MovingViewModel(services, state, shell);
        state.Changed += (_, _) =>
        {
            if (IsShown)
            {
                Load();
            }
        };
    }

    public SnapshotsViewModel Snapshots { get; }
    public MovingViewModel Moving { get; }

    public override string SearchWords => "recovery recover restore undo back";

    public override IEnumerable<PagePlace> Places =>
    [
        new("Snapshots", "configuration snapshot compare before after what is different restore point save settings recovery", () => Tab = HistoryTab.Snapshots),
        new("Move to another PC", "new computer migrate migration transfer setup export import workstation template reinstall checklist", () => Tab = HistoryTab.Moving),
    ];

    internal override async Task WalkAsync(Func<string, Task> look)
    {
        Tab = HistoryTab.Snapshots;
        await Snapshots.CompareAsync();
        await look("snapshots");
        Tab = HistoryTab.Moving;
        await look("moving");
        await Moving.MakeAsync();
        await look("moving-make");
        await Moving.OpenAsync();
        await look("moving-open");
        Moving.Back();
        Tab = HistoryTab.Changes;
    }

    [ObservableProperty]
    public partial HistoryTab Tab { get; set; }

    partial void OnTabChanged(HistoryTab value)
    {
        if (value == HistoryTab.Snapshots)
        {
            Snapshots.Load();
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<RunViewModel> Runs { get; private set; } = [];

    /// <summary>True while the history holds changes that are not listed yet.</summary>
    [ObservableProperty]
    public partial bool HasOlder { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<StabilityRow> Problems { get; private set; } = [];

    [ObservableProperty]
    public partial string ProblemNote { get; private set; } = "";

    [ObservableProperty]
    public partial ChartData? FreeSpace { get; private set; }

    [ObservableProperty]
    public partial string FreeSpaceStart { get; private set; } = "";

    [ObservableProperty]
    public partial string FreeSpaceNote { get; private set; } = "";

    [RelayCommand]
    public void Restore(RunViewModel run)
    {
        ActiveProfile? on = null;
        try
        {
            on = _services.Profiles.Read();
        }
        catch (InvalidDataException)
        {
            // The damaged record belongs to the profile. This change can be read, so it is another one and can still be undone.
        }

        if (on is { } active && active.Run.Id == run.Run.Id)
        {
            _shell.Profiles.End(active, _ => Load()); // Undoing the profile that is on is the same as ending it.
            return;
        }

        _shell.Dialog = new PlanDialogViewModel(_services, run.Run, OnRestored);
    }

    private void OnRestored(ActionRun? finished)
    {
        _shell.Dialog = null;
        Load();
        if (finished is not null)
        {
            _shell.Storage.MarkOutdated();
            _ = _state.RefreshAsync();
        }
    }

    [RelayCommand]
    public void ShowOlder()
    {
        _listed += PageSize;
        Load();
    }

    protected override void OnShown()
    {
        _listed = PageSize;
        Load();
    }

    private void Load()
    {
        HashSet<Guid> open = [.. Runs.Where(r => r.IsOpen).Select(r => r.Run.Id)];
        IReadOnlyList<ActionRun> found = _services.History.Recent(_listed + 1); // One more shows whether there are older ones.
        HasOlder = found.Count > _listed;
        Runs = [.. found.Take(_listed).Select(r => new RunViewModel(r) { IsOpen = open.Contains(r.Id) })];
        foreach (RunViewModel run in Runs)
        {
            _ = run.LookAsync(_services.Executor.Observe);
        }

        Problems = [.. (_state.Stability ?? []).Take(300).Select(e => new StabilityRow(
            When.Text(e.At),
            TimelineBuilder.Title(e),
            e.Detail ?? ""))];
        ProblemNote = _state.LoadedAt is null ? "Reading the Windows event log"
            : _state.Stability is null ? "Windows did not let SystemLens read the event log."
            : Problems.Count == 0 ? "Windows recorded no crashes, hangs or unclean shutdowns in the last 30 days."
            : "From the Windows event log, last 30 days";

        VolumeInfo? system = _state.Profile?.Volumes.FirstOrDefault(v => v.IsSystem);
        IReadOnlyList<VolumeRecord> days = system is null ? [] : _services.History.Volumes(system.Root);
        if (days.Count < 2)
        {
            FreeSpace = null;
            FreeSpaceNote = "SystemLens saves one reading for each day you open it. The chart starts on the second day.";
            return;
        }

        static DateTimeOffset At(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue));
        FreeSpace = new ChartData([.. days.Select(d => new ChartPoint(At(d.Day), d.FreeBytes))], At(days[0].Day), At(days[^1].Day), TimeSpan.FromDays(14), null, ValueKind.Bytes);
        FreeSpaceStart = days[0].Day.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
        long change = days[^1].FreeBytes - days[0].FreeBytes;
        FreeSpaceNote = $"{Format.Bytes(days[^1].FreeBytes)} free on the Windows drive, {Format.Bytes(Math.Abs(change))} {(change >= 0 ? "more" : "less")} than on {days[0].Day:d MMM yyyy}. {Format.Plural(days.Count, "daily reading", "daily readings")}.";
    }
}

public enum ThemeChoice { System, Light, Dark, Custom }

/// <summary>The parts of the page, in its order.</summary>
public enum SettingsPart { Look, Installing, Ending, Rights, Measurements, Noticing, Recording, Sessions, Privacy, About }

public sealed partial class SettingsViewModel : PageViewModel
{
    public const string ThemeSetting = "theme";
    private readonly AppServices _services;
    private readonly ShellViewModel _shell;
    private bool _isShowing;

    public SettingsViewModel(AppServices services, ShellViewModel shell)
        : base("settings", "Settings", "\uE713")
    {
        _services = services;
        _shell = shell;
        Look = new LookViewModel(services.History, ShowLook);
        Theme = Enum.TryParse(services.History.GetSetting(ThemeSetting), out ThemeChoice theme) ? theme : ThemeChoice.System;
        IsRecording = services.Monitor.IsRecording;
        KeepsApps = services.Monitor.KeepsApps;
        IsNoticing = services.Memory.IsOn;
    }

    public AutoRecordingViewModel Auto => _shell.Auto;
    public RightsViewModel Rights => _shell.Rights;

    /// <summary>The part that the page should bring into view. The page takes it back once it has.</summary>
    [ObservableProperty]
    public partial SettingsPart? Wanted { get; set; }

    /// <summary>Shows one part of the page, for example from search.</summary>
    public void Open(SettingsPart part)
    {
        _shell.SelectedPage = this;
        Wanted = null; // The same part can be asked for again.
        Wanted = part;
    }

    /// <summary>What the recorded sessions take up.</summary>
    [ObservableProperty]
    public partial string SessionSpace { get; private set; } = "";

    public string DataFolder => _services.IsDemo ? "The demo keeps nothing" : _services.DataFolder;

    public string Version { get; } = typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3) ?? "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustom))]
    public partial ThemeChoice Theme { get; set; }

    public bool IsCustom => Theme == ThemeChoice.Custom;

    public LookViewModel Look { get; }

    /// <summary>Off once someone chose not to be asked again.</summary>
    public bool AsksBeforeEnding
    {
        get => _services.History.GetSetting(ActivityViewModel.AskSetting) != "off";
        set
        {
            _services.History.SetSetting(ActivityViewModel.AskSetting, value ? "on" : "off");
            OnPropertyChanged();
        }
    }

    public bool InstallsAtOnce
    {
        get => _services.AppChoices.StartsAtOnce;
        set => Choose(AppChoices.AtOnceSetting, value, nameof(InstallsAtOnce));
    }

    public bool AcceptsAgreements
    {
        get => _services.AppChoices.AcceptsAgreements;
        set => Choose(AppChoices.AgreementsSetting, value, nameof(AcceptsAgreements));
    }

    private void Choose(string setting, bool on, string property)
    {
        _services.History.SetSetting(setting, on ? "on" : "off");
        OnPropertyChanged(property);
    }

    [ObservableProperty]
    public partial bool IsRecording { get; set; }

    [ObservableProperty]
    public partial string? ClearNote { get; private set; }

    [ObservableProperty]
    public partial bool IsConfirmingClear { get; set; }

    [RelayCommand]
    public void AskClear()
    {
        ClearNote = null;
        IsConfirmingClear = true;
    }

    [RelayCommand]
    public void KeepMeasurements() => IsConfirmingClear = false;

    [RelayCommand]
    public void Clear()
    {
        if (!IsConfirmingClear)
        {
            return;
        }

        _services.Monitor.EraseMeasurements();
        IsConfirmingClear = false;
        ClearNote = "Recorded measurements were erased. The list of changes made by SystemLens is kept, because it holds what is needed to undo them.";
    }

    /// <summary>What each app uses, by day. It holds names of apps, so it is a choice of its own.</summary>
    [ObservableProperty]
    public partial bool KeepsApps { get; set; }

    partial void OnKeepsAppsChanged(bool value) => _services.Monitor.KeepsApps = value;

    [ObservableProperty]
    public partial bool IsNoticing { get; set; }

    [ObservableProperty]
    public partial string? ForgetNote { get; private set; }

    [ObservableProperty]
    public partial bool IsConfirmingForget { get; set; }

    [RelayCommand]
    public void AskForget()
    {
        ForgetNote = null;
        IsConfirmingForget = true;
    }

    [RelayCommand]
    public void KeepNoticed() => IsConfirmingForget = false;

    [RelayCommand]
    public void Forget()
    {
        if (!IsConfirmingForget)
        {
            return;
        }

        _services.Memory.Erase();
        IsConfirmingForget = false;
        ForgetNote = "Erased." + (IsNoticing ? " SystemLens starts again from how this PC looks the next time it checks." : "");
        _ = _shell.Changes.RefreshAsync();
    }

    [ObservableProperty]
    public partial string? SessionsNote { get; private set; }

    [ObservableProperty]
    public partial bool IsConfirmingSessions { get; set; }

    [RelayCommand]
    public void AskEraseSessions()
    {
        SessionsNote = null;
        IsConfirmingSessions = true;
    }

    [RelayCommand]
    public void KeepSessions() => IsConfirmingSessions = false;

    [RelayCommand]
    public void EraseSessions()
    {
        if (IsConfirmingSessions)
        {
            _services.History.ClearSessions();
            IsConfirmingSessions = false;
            SessionsNote = "Erased.";
            ReadSpace();
            _shell.Gaming.Reload();
        }
    }

    [RelayCommand]
    public void OpenProject()
    {
        if (_shell.CanLeaveApp())
        {
            WindowsLinks.OpenWeb("https://github.com/Itskorrah/system-lens");
        }
    }

    protected override void OnShown()
    {
        Auto.Refresh();
        ReadSpace();
    }

    private void ReadSpace() => SessionSpace = _services.History.SessionBytes() is > 0 and var bytes ? $"All sessions together take up {Format.Bytes(bytes)}." : "No session is saved.";

    protected override void OnHidden()
    {
        IsConfirmingClear = false;
        IsConfirmingForget = false;
        IsConfirmingSessions = false;
    }

    partial void OnThemeChanged(ThemeChoice value)
    {
        _services.History.SetSetting(ThemeSetting, value.ToString());
        if (value == ThemeChoice.Custom)
        {
            Look.StartFrom((System.Windows.Application.Current as App)?.IsDark ?? true);
        }

        (System.Windows.Application.Current as App)?.ShowTheme(value, Look.Current);
    }

    /// <summary>A slider moves faster than a whole window can be drawn, so changes that come together are shown once.</summary>
    private void ShowLook()
    {
        if (_isShowing || System.Windows.Application.Current is not App app)
        {
            return;
        }

        _isShowing = true;
        app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            _isShowing = false;
            if (IsCustom)
            {
                app.ShowTheme(Theme, Look.Current);
            }
        });
    }

    partial void OnIsNoticingChanged(bool value)
    {
        if (value != _services.Memory.IsOn)
        {
            _services.Memory.IsOn = value;
            _ = _shell.Changes.RefreshAsync();
        }
    }

    partial void OnIsRecordingChanged(bool value)
    {
        _services.Monitor.IsRecording = value;
        _services.History.SetSetting(MonitorService.RecordSetting, value ? "on" : "off");
    }
}
