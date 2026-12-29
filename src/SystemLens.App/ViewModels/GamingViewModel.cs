using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Controls;
using SystemLens.App.Services;
using SystemLens.Core.Changes;
using SystemLens.Core.Diagnostics;
using SystemLens.Core.Formatting;
using SystemLens.Core.Gaming;

namespace SystemLens.App.ViewModels;

public enum GamingTab { Sessions, Compare, Method }

public sealed record AppChoice(RunningApp App)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;

    public string Name => App.Name;
    public string Detail => App.GraphicsPercent >= 1 ? $"uses {Format.Percent(App.GraphicsPercent)} of the graphics card" : "";
}

/// <summary>One recorded session as a line of the table. Numbers are kept beside their text for sorting.</summary>
public sealed partial class SessionRow(GameSession session, LimitReport limit) : ObservableObject
{
    /// <summary>Only its name can change.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Label))]
    public partial GameSession Session { get; set; } = session;

    public LimitReport Limit { get; } = limit;
    public long Id => Session.Id;
    public string App => ShortName(Session.App);
    public string Name => Session.Name;
    public string StartedAt { get; } = When.Short(session.StartedAt);
    public DateTimeOffset SortedAt => Session.StartedAt;
    public string Length { get; } = Clock(session.CountedSeconds);
    public double LengthValue => Session.CountedSeconds;
    public string Average { get; } = Rate(session.Frames?.AverageRate);
    public double AverageValue => Session.Frames?.AverageRate ?? -1;
    public string Slowest { get; } = Rate(session.Frames?.SlowestRate);
    public double SlowestValue => Session.Frames?.SlowestRate ?? -1;
    public string Stutters { get; } = session.StuttersPerMinute?.ToString("0.0", CultureInfo.CurrentCulture) ?? "Missing";
    public double StuttersValue => Session.StuttersPerMinute ?? -1;
    public string LimitedBy => Limit.Limit switch
    {
        Core.Gaming.Limit.Graphics => "Graphics card",
        Core.Gaming.Limit.Processor => "Processor",
        Core.Gaming.Limit.Memory => "Memory",
        Core.Gaming.Limit.FrameRateLimit => "Frame rate limit",
        Core.Gaming.Limit.Display => "Display",
        _ => "Not clear",
    };

    /// <summary>For the two lists on the Compare tab.</summary>
    public string Label => $"{App}, {(Name.Length > 0 ? Name + ", " : "")}{StartedAt}{(Session.Frames is null ? "" : ", average " + Average)}";

    public override string ToString() => Label;

    internal static string ShortName(string app) => app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app[..^4] : app;

    internal static string Rate(double? rate) => rate is { } r ? r.ToString(r < 100 ? "0.0" : "0", CultureInfo.CurrentCulture) : "Missing";

    internal static string Clock(double seconds) => $"{(int)seconds / 60}:{(int)seconds % 60:00}";
}

public sealed record SessionReading(string Label, string Topic, string Value, string Unit);

public sealed partial class GamingViewModel : PageViewModel
{
    /// <summary>Longer recordings mix many scenes and say less.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(30);
    public const int LongestName = 60;
    private const string TargetSetting = "gaming.target";
    private readonly AppServices _services;
    private readonly SystemState _state;
    private readonly ChangeState _changes;
    private readonly ShellViewModel _shell;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(0.5) };
    private IRecording? _recording;
    private Task? _saving;
    private bool _loaded;
    private int _target;

    public GamingViewModel(AppServices services, SystemState state, ChangeState changes, ShellViewModel shell)
        : base("gaming", "Gaming", "\uE7FC")
    {
        _services = services;
        _state = state;
        _changes = changes;
        _shell = shell;
        _target = int.TryParse(services.History.GetSetting(TargetSetting), NumberStyles.None, CultureInfo.InvariantCulture, out int target) && IsTarget(target) ? target : SessionMetrics.UsualTarget;
        TargetText = _target.ToString(CultureInfo.CurrentCulture);
        _clock.Tick += (_, _) => _ = FollowAsync();
        services.Monitor.Sampled += (_, _) =>
        {
            if (IsShown && !IsRecording && !IsChoosing)
            {
                ListApps();
            }
        };
        changes.Changed += (_, _) =>
        {
            if (Tab == GamingTab.Compare)
            {
                Compare();
            }
        };
    }

    [ObservableProperty]
    public partial GamingTab Tab { get; set; }

    /// <summary>What this page is for, step by step. Open until there is a first session.</summary>
    [ObservableProperty]
    public partial bool IsIntroOpen { get; set; }

    /// <summary>Why frame rates are missing, or null.</summary>
    [ObservableProperty]
    public partial string? AccessProblem { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<AppChoice> Apps { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial AppChoice? SelectedApp { get; set; }

    /// <summary>True while the list of apps is open. It must not change under the pointer.</summary>
    [ObservableProperty]
    public partial bool IsChoosing { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(DiscardCommand))]
    public partial bool IsRecording { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(DiscardCommand))]
    public partial bool IsWorking { get; private set; }

    [ObservableProperty]
    public partial string RecordingTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string RecordingDetail { get; private set; } = "";

    /// <summary>What came of the last recording when there is no session to show for it.</summary>
    [ObservableProperty]
    public partial string? Outcome { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<SessionRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string? EmptyNote { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCompare))]
    public partial SessionRow? Current { get; set; }

    [ObservableProperty]
    public partial string CurrentName { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<SessionReading> Readings { get; private set; } = [];

    [ObservableProperty]
    public partial FrameChartData? FrameTimes { get; private set; }

    /// <summary>Everything else that is known about the session. Each group opens.</summary>
    public IReadOnlyList<SessionGroup> Groups { get; } = [.. Enum.GetValues<MetricGroup>().Select(k => new SessionGroup(k))];

    /// <summary>The frame rate that the person wants to reach.</summary>
    [ObservableProperty]
    public partial string TargetText { get; set; }

    /// <summary>Why the limit was named and how to check it.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DetailPart> LimitDetail { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DetailPart> Detail { get; private set; } = [];

    [ObservableProperty]
    public partial FindingAction? Action { get; private set; }

    [ObservableProperty]
    public partial bool IsConfirmingErase { get; set; }

    [ObservableProperty]
    public partial SessionRow? First { get; set; }

    [ObservableProperty]
    public partial SessionRow? Second { get; set; }

    [ObservableProperty]
    public partial string ComparisonHeadline { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ComparedMeasure> Measures { get; private set; } = [];

    /// <summary>Both on the same scale, so that the eye can compare them.</summary>
    [ObservableProperty]
    public partial FrameChartData? FirstFrames { get; private set; }

    [ObservableProperty]
    public partial FrameChartData? SecondFrames { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DetailPart> ComparisonDetail { get; private set; } = [];

    public bool CanCompare => Current is not null && Rows.Any(r => r.Id != Current.Id && r.Session.App == Current.Session.App);

    public IReadOnlyList<DetailPart> Method { get; } =
    [
        new("What is counted",
        [
            new DetailItem("Each picture that the app hands to Windows, with its time. Windows reports this itself through event tracing."),
            new DetailItem("Only time with the app in front counts. The first second after you switch to it is left out."),
            new DetailItem("A gap of a second or more is a pause, such as loading. It is counted apart and does not lower the frame rate."),
        ]),
        new("Staying out",
        [
            new DetailItem("SystemLens does not open the game, load anything into it, draw over it or install a driver. It reads what Windows offers to every tool that measures performance.", "No tool can promise how anti-cheat software will judge it."),
        ]),
        new("What reached the screen",
        [
            new DetailItem("Windows also reports which frames the display showed and when. SystemLens follows each frame until then. If that works for fewer than nine in ten frames, it says unknown."),
        ]),
        new("Graphics card",
        [
            new DetailItem("Load, memory, temperature and speed come from Windows. Power, fan and reasons for slowing down come from the library that the graphics driver of AMD or NVIDIA installs. SystemLens only reads from it.", "It worked with an AMD card. It has not been tried with NVIDIA, and Intel cards show only what Windows knows."),
        ]),
        new("Not visible",
        [
            new DetailItem("The time from your mouse or keyboard to the screen. Only the part from the finished frame to the display is measured."),
            new DetailItem("Whether a picture was drawn or generated. If gaps come in pairs, SystemLens says so, but frame generation can also look even. Pictures that the graphics driver adds by itself are not counted."),
            new DetailItem("The scene, the graphics settings of the game, and the resolution at which it draws before it enlarges the picture."),
            new DetailItem("The temperature of the processor. Windows gives it only to drivers, and SystemLens installs none."),
        ]),
        new("What it costs",
        [
            new DetailItem("Recording took about 2% of one processor thread on the PC where it was measured. The open window of SystemLens takes more, so minimise it while you play."),
        ]),
        new("What is kept",
        [
            new DetailItem($"The results and one line for each second, about 150 KB for half an hour, in the history file on this PC. Single frames are not kept. The newest {Core.History.HistoryStore.SessionsKept} sessions stay. Settings can erase them."),
        ]),
    ];

    /// <summary>For Settings, after everything was erased.</summary>
    public void Reload()
    {
        _loaded = false;
        if (IsShown)
        {
            _ = LoadAsync(null);
        }
    }

    /// <summary>Closing SystemLens keeps what was recorded so far.</summary>
    public void FinishBeforeExit()
    {
        if (_saving is { IsCompleted: false } saving)
        {
            // Saving does not need this thread, so waiting here cannot block it. What went wrong is reported where it was started.
            ((IAsyncResult)saving).AsyncWaitHandle.WaitOne();
        }
        else if (_recording is { } recording && !IsWorking)
        {
            _clock.Stop();
            _recording = null;
            using (recording)
            {
                try
                {
                    Save(recording);
                }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
                {
                    // Nobody is left to tell, and closing must not fail over it.
                }
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    public async Task StartAsync()
    {
        if (SelectedApp is not { } choice || !CanStart())
        {
            return;
        }

        Outcome = null;
        IsWorking = true;
        try
        {
            _recording = await Task.Run(() => _services.GameRecorder.Start(choice.App, _state.Profile));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Outcome = "The recording did not start. " + ex.Message;
            return;
        }
        finally
        {
            IsWorking = false;
        }

        RecordingTitle = "Recording " + choice.Name;
        IsRecording = true;
        ShowProgress(_recording.Progress);
        _clock.Start();
    }

    [RelayCommand(CanExecute = nameof(CanStop))]
    public Task StopAsync() => FinishAsync(null);

    [RelayCommand(CanExecute = nameof(CanStop))]
    public void Discard()
    {
        _clock.Stop();
        _recording?.Dispose();
        _recording = null;
        IsRecording = false;
        Outcome = "The recording was thrown away.";
    }

    [RelayCommand]
    public void ShowComparison()
    {
        if (Current is not { } current)
        {
            return;
        }

        // The latest earlier session with another name is most likely the "before". A repeated run comes next.
        SessionRow[] others = [.. Rows.Where(r => r.Id != current.Id && r.Session.App == current.Session.App)];
        SessionRow? other = others.Where(r => r.SortedAt < current.SortedAt && r.Name != current.Name).MaxBy(r => r.SortedAt) ?? others.MaxBy(r => r.SortedAt);
        (First, Second) = other is null || other.SortedAt < current.SortedAt ? (other, current) : (current, other);
        Tab = GamingTab.Compare;
    }

    /// <summary>For the page Profiles, which knows what happened between the two.</summary>
    public async Task CompareSessions(long first, long second)
    {
        await LoadAsync(second);
        First = Rows.FirstOrDefault(r => r.Id == first);
        Second = Rows.FirstOrDefault(r => r.Id == second);
        Tab = GamingTab.Compare;
    }

    [RelayCommand]
    public void AskErase() => IsConfirmingErase = true;

    [RelayCommand]
    public void KeepSession() => IsConfirmingErase = false;

    [RelayCommand]
    public async Task EraseAsync()
    {
        if (IsConfirmingErase && Current is { } row)
        {
            _services.History.RemoveSession(row.Id);
            await LoadAsync(null);
        }
    }

    [RelayCommand]
    public void SaveName()
    {
        string name = CurrentName.Trim();
        if (Current is { } row && name != row.Name)
        {
            _services.History.RenameSession(row.Id, name);
            row.Session = row.Session with { Name = name };
            Compare();
        }
    }

    /// <summary>Anything that is no usable frame rate leaves the old one in place.</summary>
    [RelayCommand]
    public void SaveTarget()
    {
        if (int.TryParse(TargetText.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out int target) && IsTarget(target) && target != _target)
        {
            _target = target;
            _services.History.SetSetting(TargetSetting, target.ToString(CultureInfo.InvariantCulture));
            if (Current is { } row)
            {
                ShowGroups(row.Session);
            }
        }

        TargetText = _target.ToString(CultureInfo.CurrentCulture);
    }

    [RelayCommand]
    public void ToggleIntro() => IsIntroOpen = !IsIntroOpen;

    [RelayCommand]
    public void Go(FindingAction action) => _shell.Navigate(action.Destination);

    [RelayCommand]
    public void OpenChanges() => _shell.Navigate("changes");

    protected override void OnShown()
    {
        FrameAccess access = _services.GameRecorder.CheckAccess();
        AccessProblem = access.IsAllowed ? null : access.Problem;
        ListApps();
        if (!_loaded)
        {
            _ = LoadAsync(null);
        }

        if (Tab == GamingTab.Compare)
        {
            _ = _changes.RefreshIfOlderAsync(ChangeState.LookEvery);
        }
    }

    protected override void OnHidden()
    {
        SaveName();
        IsConfirmingErase = false;
        Outcome = null;
    }

    partial void OnTabChanged(GamingTab value)
    {
        SaveName();
        if (value == GamingTab.Compare)
        {
            if (First is null && Second is null && (Current ?? (Rows.Count > 0 ? Rows[0] : null)) is { } row)
            {
                Current = row;
                ShowComparison();
            }

            Compare();
            _ = _changes.RefreshIfOlderAsync(ChangeState.LookEvery);
        }
    }

    partial void OnFirstChanged(SessionRow? value) => Compare();

    partial void OnSecondChanged(SessionRow? value) => Compare();

    partial void OnCurrentChanged(SessionRow? value)
    {
        IsConfirmingErase = false;
        CurrentName = value?.Name ?? "";
        Describe(value);
    }

    private bool CanStart() => SelectedApp is not null && !IsRecording && !IsWorking;

    private bool CanStop() => IsRecording && !IsWorking;

    private void ListApps()
    {
        RunningApp? selected = SelectedApp?.App;
        IReadOnlyList<RunningApp> apps = RunningApp.From(_services.GameRecorder.ProcessesWithWindow(), _services.Monitor.Processes);
        if (Apps.Select(a => a.App.Name).SequenceEqual(apps.Select(a => a.Name)) && Apps.Zip(apps).All(p => p.First.App.ProcessIds.SequenceEqual(p.Second.ProcessIds) && Math.Abs(p.First.App.GraphicsPercent - p.Second.GraphicsPercent) < 5))
        {
            return; // Nothing worth redrawing the list for.
        }

        Apps = [.. apps.Select(a => new AppChoice(a))];
        SelectedApp = Apps.FirstOrDefault(a => a.Name == selected?.Name) ?? (Apps.Count > 0 ? Apps[0] : null);
    }

    private async Task FollowAsync()
    {
        if (_recording is not { } recording || IsWorking)
        {
            return;
        }

        RecordingProgress progress = recording.Progress;
        ShowProgress(progress);
        if (progress.AppHasEnded)
        {
            await FinishAsync("The app was closed, so the recording ended.");
        }
        else if (progress.Seconds >= Longest.TotalSeconds)
        {
            await FinishAsync($"The recording ended after {Format.Duration(Longest)}, which is the longest SystemLens records.");
        }
    }

    private void ShowProgress(RecordingProgress progress) => RecordingDetail = progress.InFrontSeconds < 1
        ? "Switch to it now. Only time with it in front counts."
        : $"{SessionRow.Clock(progress.InFrontSeconds)} in front{(progress.Frames is { } frames ? $", {Format.Plural(frames, "frame", "frames")} seen" : "")}. Come back here to stop.";

    private async Task FinishAsync(string? reason)
    {
        if (_recording is not { } recording || IsWorking)
        {
            return;
        }

        _clock.Stop();
        IsWorking = true;
        RecordingDetail = "Working out the result";
        long? saved = null;
        try
        {
            Task<(long? Id, string? Problem)> saving = Task.Run(() => Save(recording));
            _saving = saving;
            (saved, string? problem) = await saving;
            Outcome = string.Join(" ", new[] { reason, problem }.OfType<string>()) is { Length: > 0 } text ? text : null;
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            Outcome = "The session could not be saved. " + ex.Message;
        }
        finally
        {
            recording.Dispose();
            _recording = null;
            IsRecording = false;
            IsWorking = false;
        }

        if (saved is not null)
        {
            Tab = GamingTab.Sessions;
            await LoadAsync(saved);
        }
    }

    private (long? Id, string? Problem) Save(IRecording recording)
    {
        GameSession session = SessionBuilder.Build(recording.Stop());
        return session.CountedSeconds < 1 ? (null, $"Nothing was saved, because {session.App} was not in front long enough. Start the recording, switch to it and stay there.")
            : (_services.History.AddSession(session).Id, null);
    }

    private async Task LoadAsync(long? select)
    {
        _loaded = true;
        long? wanted = select ?? Current?.Id;
        SessionRow[] rows;
        try
        {
            rows = await Task.Run(() => _services.History.Sessions().Select(s => new SessionRow(s, LimitReport.Of(s))).ToArray());
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            _loaded = false;
            EmptyNote = "The recorded sessions could not be read. " + ex.Message;
            return;
        }

        (long? first, long? second) = (First?.Id, Second?.Id);
        Rows = rows;
        IsIntroOpen |= rows.Length == 0;
        EmptyNote = rows.Length > 0 ? null : "No sessions yet.";
        Current = rows.FirstOrDefault(r => r.Id == wanted) ?? (rows.Length > 0 ? rows[0] : null);
        First = rows.FirstOrDefault(r => r.Id == first);
        Second = rows.FirstOrDefault(r => r.Id == second);
        OnPropertyChanged(nameof(CanCompare));
    }

    private void Describe(SessionRow? row)
    {
        if (row is null)
        {
            Readings = [];
            FrameTimes = null;
            Detail = [];
            LimitDetail = [];
            Action = null;
            return;
        }

        GameSession session = row.Session;
        static SessionReading Reading(string label, string topic, string? value, string unit) => new(label, topic, value ?? "Missing", value is null or "Missing" ? "" : unit);
        static string? Percent(double? value) => value is { } v ? Format.Percent(v) : null;
        Readings =
        [
            Reading("Average", "frame-rate", row.Average, "frames a second"),
            Reading("Slowest 1%", "slowest-frames", row.Slowest, "frames a second"),
            Reading("Stutters", "stutter", row.Stutters, "a minute"),
            Reading("Graphics card", "gpu", Percent(session.Average(s => s.Graphics)), "busy"),
            Reading("Busiest thread", "performance-limit", Percent(session.Average(s => s.BusiestThread)), "busy"),
        ];
        FrameTimes = Chart(session);
        ShowGroups(session);
        LimitDetail =
        [
            new("Why", [new DetailItem(SurenessText(row.Limit.Sureness)), .. row.Limit.Evidence.Select(e => new DetailItem(e))]),
            new("Does not prove", [new DetailItem(row.Limit.Limits)]),
            new("Check it yourself", [new DetailItem(row.Limit.HowToCheck)]),
        ];
        DetailItem[] notes = session.Frames is { } frames ? [.. Notes(session, frames).Select(n => new DetailItem(n))] : [new DetailItem("Frame rates are missing. " + session.FramesProblem)];
        Detail = notes.Length > 0 ? [new DetailPart("Keep in mind", notes)] : [];
        Action = row.Limit.Action;
    }

    private void ShowGroups(GameSession session)
    {
        foreach ((SessionGroup group, ReportGroup report) in Groups.Zip(SessionReport.Of(session, _target)))
        {
            group.Show(session, report);
        }
    }

    private static bool IsTarget(int rate) => rate is >= 10 and <= 1000;

    private static FrameChartData? Chart(GameSession session) => session.Frames is not { } frames ? null
        : new FrameChartData([.. session.Timeline.Select(s => new FrameChartSecond(s.Counts, s.Counts ? s.AverageMilliseconds : null, s.Counts ? s.LongestMilliseconds : null))], frames.MedianMilliseconds);

    private static IEnumerable<string> Notes(GameSession session, FrameSummary frames)
    {
        if (session.LostRecords > 0)
        {
            yield return $"{Format.Plural(session.LostRecords, "record", "records")} went missing during the recording, so these numbers can be wrong. Do not compare this session.";
        }

        if (frames.InPairs)
        {
            yield return "Short and long gaps take turns, as with frame generation. If it is on, only about half of these frames were drawn by the game itself.";
        }

        if (frames.SlowestRate is null)
        {
            yield return $"For the slowest 1% it takes at least {Format.Count(SessionBuilder.FewestForSlowest)} frames.";
        }

        if (frames.OtherSurfaces > 0)
        {
            yield return "The app drew into another window at the same time. Only the one with the most frames is shown.";
        }

        if (frames.Source == FrameSource.GraphicsKernel)
        {
            yield return "This app does not use DirectX, so its frames were counted where Windows passes them to the graphics card. This way of counting has not been checked with a real game yet.";
        }
    }

    private static string SurenessText(Sureness sureness) => sureness switch
    {
        Sureness.Likely => "The evidence fits well, but it was seen from outside.",
        Sureness.Possible => "The evidence points this way, but not clearly.",
        _ => "None of the usual reasons fits most of the time.",
    };

    private void Compare()
    {
        if (Tab != GamingTab.Compare)
        {
            return;
        }

        if (First is not { } first || Second is not { } second)
        {
            ComparisonHeadline = Rows.Count < 2 ? "It takes two sessions of the same app. Record one before a change and one after it." : "Choose two sessions of the same app.";
            Measures = [];
            ComparisonDetail = [];
            (FirstFrames, SecondFrames) = (null, null);
            return;
        }

        SessionComparison result = SessionComparison.Of(first.Session, second.Session, [.. Rows.Select(r => r.Session)]);
        ComparisonHeadline = result.Headline;
        Measures = result.Measures;
        if (result.Refusal is not null)
        {
            ComparisonDetail = [];
            (FirstFrames, SecondFrames) = (null, null);
            return;
        }

        FrameChartData a = Chart(first.Session)!;
        FrameChartData b = Chart(second.Session)!;
        double top = Math.Max(FrameChart.Top(a), FrameChart.Top(b));
        (FirstFrames, SecondFrames) = (a with { Top = top }, b with { Top = top });
        ComparisonDetail =
        [
            new("Limited by", [new DetailItem("First: " + first.Limit.Title + "."), new DetailItem("Second: " + second.Limit.Title + ".")]),
            new("Between them", Between(first.Session, second.Session)),
            new("Keep in mind", [.. result.Cautions.Select(c => new DetailItem(c))]),
            new("Normal", [new DetailItem(result.Basis)]),
        ];
    }

    private DetailItem[] Between(GameSession first, GameSession second)
    {
        if (_changes.Timeline is not { } timeline)
        {
            return [new DetailItem(_changes.Problem ?? "Reading what changed on this PC.")];
        }

        (IReadOnlyList<Change> shown, int others) = SessionComparison.Between(first, second, timeline);
        bool tooOld = first.StartedAt < timeline.From || second.StartedAt < timeline.From;
        DetailItem[] changes = [.. shown.Take(6).Select(c => new DetailItem(c.Parts.Count is > 0 and <= 3 ? $"{c.Title}: {string.Join(", ", c.Parts)}" : c.Title, When.Short(c.When)))];
        string rest = (shown.Count - changes.Length + others) is > 0 and var more ? $" {Format.Plural(more, "other change", "other changes")} between them can be seen on the page What changed?" : "";
        return
        [
            .. changes,
            new DetailItem((changes.Length > 0 ? "This happened between the two sessions. That does not make it the reason for a difference." : "No change of drivers, Windows, settings or this app was recorded between them.") + rest
                + (tooOld ? $" Records reach back {TimelineBuilder.Period.Days} days, and one of the sessions is older." : "")),
        ];
    }
}
