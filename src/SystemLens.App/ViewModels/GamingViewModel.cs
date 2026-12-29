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
using SystemLens.Core.Gaming.Automatic;

namespace SystemLens.App.ViewModels;

public enum GamingTab { Sessions, Compare, Games, Method }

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

    /// <summary>The name of the game where it is known, and otherwise that of its program.</summary>
    public string Game => GameOf(Session);
    internal static string GameOf(GameSession session) => session.Game ?? ShortName(session.App);
    public string Name => Session.Name;
    public string StartedAt { get; } = When.Short(session.StartedAt);
    public DateTimeOffset SortedAt => Session.StartedAt;
    public string Length { get; } = Clock(session.CountedSeconds);
    public double LengthValue => Session.CountedSeconds;
    public string Average { get; } = session.IsPlayTimeOnly ? "Time only" : Rate(session.Frames?.AverageRate);
    public double AverageValue => Session.Frames?.AverageRate ?? -1;
    public string Slowest { get; } = session.IsPlayTimeOnly ? "" : Rate(session.Frames?.SlowestRate);
    public double SlowestValue => Session.Frames?.SlowestRate ?? -1;
    public string Stutters { get; } = session.IsPlayTimeOnly ? "" : session.StuttersPerMinute?.ToString("0.0", CultureInfo.CurrentCulture) ?? "Missing";
    public double StuttersValue => Session.StuttersPerMinute ?? -1;
    public string LimitedBy => Session.IsPlayTimeOnly ? "" : Limit.Limit switch
    {
        Core.Gaming.Limit.Graphics => "Graphics card",
        Core.Gaming.Limit.Processor => "Processor",
        Core.Gaming.Limit.Memory => "Memory",
        Core.Gaming.Limit.FrameRateLimit => "Frame rate limit",
        Core.Gaming.Limit.Display => "Display",
        _ => "Not clear",
    };

    /// <summary>For the two lists on the Compare tab.</summary>
    public string Label => $"{Game}, {(Name.Length > 0 ? Name + ", " : "")}{StartedAt}{(Session.Frames is null ? "" : ", average " + Average)}";

    public override string ToString() => Label;

    internal static string ShortName(string app) => app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app[..^4] : app;

    internal static string Rate(double? rate) => rate is { } r ? r.ToString(r < 100 ? "0.0" : "0", CultureInfo.CurrentCulture) : "Missing";

    internal static string Clock(double seconds) => seconds < 3600 ? $"{(int)seconds / 60}:{(int)seconds % 60:00}" : $"{(int)seconds / 3600}:{(int)seconds / 60 % 60:00}:{(int)seconds % 60:00}";
}

public sealed record SessionReading(string Label, string Topic, string Value, string Unit);

public sealed partial class GamingViewModel : PageViewModel
{
    /// <summary>Longer recordings mix many scenes and say less.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(30);
    public const int LongestName = 60;
    private static readonly SessionFilter AllGames = new("All games");
    private static readonly SessionFilter AllTime = new("All time");
    private const string TargetSetting = "gaming.target";
    private readonly AppServices _services;
    private readonly SystemState _state;
    private readonly ChangeState _changes;
    private readonly ShellViewModel _shell;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(0.5) };
    private IRecording? _recording;
    private Task<(long? Id, string? Problem)>? _saving;
    private bool _loaded;
    private int _target;
    private long _newest;
    private int _looks;
    private IDisposable? _holdBack;
    private Judgement? _game;

    public GamingViewModel(AppServices services, SystemState state, ChangeState changes, ShellViewModel shell)
        : base("gaming", "Gaming", "\uE7FC")
    {
        _services = services;
        _state = state;
        _changes = changes;
        _shell = shell;
        _target = int.TryParse(services.History.GetSetting(TargetSetting), NumberStyles.None, CultureInfo.InvariantCulture, out int target) && IsTarget(target) ? target : SessionMetrics.UsualTarget;
        TargetText = _target.ToString(CultureInfo.CurrentCulture);
        Auto = shell.Auto;
        Trend = new TrendViewModel(services, changes);
        _clock.Tick += (_, _) => _ = FollowAsync();
        services.Monitor.Sampled += (_, _) =>
        {
            if (IsShown && !IsRecording && !IsChoosing)
            {
                ListApps();
            }

            if (IsShown && ++_looks % 5 == 0)
            {
                Look();
            }
        };
        changes.Changed += (_, _) =>
        {
            if (Tab == GamingTab.Compare)
            {
                Compare();
            }

            Trend.Refresh();
        };
    }

    [ObservableProperty]
    public partial GamingTab Tab { get; set; }

    public AutoRecordingViewModel Auto { get; }

    /// <summary>Everything that compares more than two sessions.</summary>
    public TrendViewModel Trend { get; }

    /// <summary>How the chosen session differs from the ones before it, in a sentence.</summary>
    [ObservableProperty]
    public partial string? UsualHeadline { get; private set; }

    [ObservableProperty]
    public partial MetricTable? UsualTable { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DetailPart> UsualDetail { get; private set; } = [];

    [ObservableProperty]
    public partial string NotedResolution { get; set; } = "";

    [ObservableProperty]
    public partial string NotedSettings { get; set; } = "";

    [ObservableProperty]
    public partial string NotedText { get; set; } = "";

    /// <summary>The notes in short, for when they are closed.</summary>
    public string NotesSummary => Current?.Session.Notes is { IsEmpty: false } notes ? string.Join(", ", new[] { notes.Resolution, notes.Settings, notes.Text }.Where(n => n.Length > 0)) : "resolution, graphics settings and your own words";

    [ObservableProperty]
    public partial IReadOnlyList<NumberPair> Numbers { get; private set; } = [];

    /// <summary>For different games they are all there is, so they open by themselves.</summary>
    [ObservableProperty]
    public partial bool IsNumbersOpen { get; set; }

    /// <summary>Programs that filled the screen and might be games.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GameChoice> Questions { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<GameRow> Games { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GameModeNote), nameof(CanChooseMode))]
    public partial GameRow? CurrentGame { get; set; }

    public bool CanChooseMode => CurrentGame?.Place is not null;

    /// <summary>What the choice means for this game.</summary>
    public string GameModeNote => CurrentGame switch
    {
        null => "",
        { Place: null } => "SystemLens does not know where this program is, so it records it only when you start that yourself. Add it as a game to change that.",
        { AntiCheat: { } name, Mode: RecordMode.Everything } => $"This game uses {name}. SystemLens stays outside the game, but nobody has tried it with this protection, and only its maker decides what it accepts. If you are not sure, choose the play time only.",
        { AntiCheat: { } name } => $"This game uses {name}. So SystemLens records only the play time, until you choose otherwise. It stays outside every game, but nobody has tried it with this protection, and a wrong judgement could cost you your account.",
        { Mode: RecordMode.Everything } => "Frame rates, stutters and how busy the PC was.",
        { Mode: RecordMode.PlayTime } => "Only when you played and for how long.",
        _ => "SystemLens leaves this program alone.",
    };

    [ObservableProperty]
    public partial string? GamesNote { get; private set; }

    /// <summary>What an administrator can enter once to allow frame rates. Null when they are allowed already.</summary>
    [ObservableProperty]
    public partial string? AccessCommand { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<SessionFilter> GameFilters { get; private set; } = [AllGames];

    [ObservableProperty]
    public partial SessionFilter GameFilter { get; set; } = AllGames;

    public IReadOnlyList<SessionFilter> TimeFilters { get; } = [AllTime, new("Last 7 days", Days: 7), new("Last 30 days", Days: 30), new("Last 12 months", Days: 365)];

    [ObservableProperty]
    public partial SessionFilter TimeFilter { get; set; } = AllTime;

    /// <summary>How many sessions are shown, how long they took and how much space all of them use.</summary>
    [ObservableProperty]
    public partial string FilterNote { get; private set; } = "";

    /// <summary>Every session, whatever the filters say. The lists on the Compare tab use it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Comparable))]
    public partial IReadOnlyList<SessionRow> AllRows { get; private set; } = [];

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
    [NotifyPropertyChangedFor(nameof(CanCompare), nameof(HasReadings))]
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

    public bool CanCompare => Current is { Session.IsPlayTimeOnly: false } && Comparable.Any(r => r.Id != Current.Id && r.Session.App == Current.Session.App);

    /// <summary>Whether there is more to show than when it was played.</summary>
    public bool HasReadings => Current is { Session.IsPlayTimeOnly: false };

    public IReadOnlyList<SessionRow> Comparable => [.. AllRows.Where(r => !r.Session.IsPlayTimeOnly)];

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
        new("At a stutter",
        [
            new DetailItem($"SystemLens looks once a second at what else goes on: apps that use {OtherUse.BusyProcessor}% of the processor, {OtherUse.BusyGraphics}% of the graphics card or {OtherUse.BusyMegabytes} MB a second, much reading from drives, full memory, and speeds more than {100 - (100 * StutterReport.Slower):0}% below what is usual in the session."),
            new DetailItem("It then compares the seconds with a stutter with all others. What happens at the same time can be the reason, a result of the stutter, or chance. An app that ran for less than a second can be missed."),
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
            new DetailItem($"The results and one line for each second, about 150 KB for half an hour, in the history file on this PC. Single frames are not kept. After {Core.History.HistoryStore.SecondsRetention.Days} days only the results stay, about 2 KB, unless you keep a session in full. Settings can erase them."),
            new DetailItem("The names of other apps, only if they were busy during a stutter. They go after 30 days with the other details. The part “Stutters and pauses” of each session lists them."),
            new DetailItem("Which games you played and when, also for games of which only the play time is recorded. Nothing leaves this PC."),
        ]),
    ];

    /// <summary>For Settings, after everything was erased.</summary>
    public void Reload()
    {
        Trend.Erased(_ => true);
        _loaded = false;
        if (IsShown)
        {
            _ = LoadAsync(null);
        }
    }

    /// <summary>Closing SystemLens keeps what was recorded so far.</summary>
    public void FinishBeforeExit()
    {
        if (_saving is { } saving)
        {
            // Saving does not need this thread, so waiting here cannot block it. What went wrong is reported where it was started.
            ((IAsyncResult)saving).AsyncWaitHandle.WaitOne();
            if (saving.IsCompletedSuccessfully)
            {
                CountRunBeforeExit(saving.Result.Id);
            }
        }
        else if (_recording is { } recording && !IsWorking)
        {
            _clock.Stop();
            _recording = null;
            using (recording)
            {
                try
                {
                    CountRunBeforeExit(Save(recording).Id);
                }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
                {
                    // Nobody is left to tell, and closing must not fail over it.
                }
            }
        }
    }

    private void CountRunBeforeExit(long? saved)
    {
        try
        {
            CountRun(saved);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            // The session itself is saved, and closing must not fail over the rest.
        }
    }

    /// <summary>A benchmark may wait for the session that was just saved.</summary>
    private void CountRun(long? saved)
    {
        if (saved is { } id && _services.History.Session(id) is { } session && Trend.Offer(session) is { } name)
        {
            _services.History.RenameSession(id, name);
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
            _holdBack = _services.Auto.Background.HoldBack();
            (_recording, _game) = await Task.Run(() => (_services.GameRecorder.Start(choice.App, _state.Profile), _services.Auto.GameOf(choice.App.ProcessIds)));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Outcome = "The recording did not start. " + ex.Message;
            LetGo();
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
        LetGo();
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
        SessionRow[] others = [.. Comparable.Where(r => r.Id != current.Id && r.Session.App == current.Session.App)];
        SessionRow? other = others.Where(r => r.SortedAt < current.SortedAt && r.Name != current.Name).MaxBy(r => r.SortedAt) ?? others.MaxBy(r => r.SortedAt);
        (First, Second) = other is null || other.SortedAt < current.SortedAt ? (other, current) : (current, other);
        Tab = GamingTab.Compare;
    }

    /// <summary>For the page Profiles, which knows what happened between the two.</summary>
    public async Task CompareSessions(long first, long second)
    {
        await LoadAsync(second);
        First = AllRows.FirstOrDefault(r => r.Id == first);
        Second = AllRows.FirstOrDefault(r => r.Id == second);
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
            Outcome = Trend.Erased(id => id == row.Id) ? "The benchmark ended, because this was one of its runs from before the change." : null;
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

    public void SaveNotes()
    {
        var notes = new SessionNotes(NotedResolution.Trim(), NotedSettings.Trim(), NotedText.Trim());
        if (Current is { } row && notes != (row.Session.Notes ?? new SessionNotes()))
        {
            _services.History.SetNotes(row.Id, notes);
            row.Session = row.Session with { Notes = notes.IsEmpty ? null : notes };
            OnPropertyChanged(nameof(NotesSummary));
            Compare();
        }
    }

    /// <summary>Records the next run of a benchmark.</summary>
    [RelayCommand]
    public async Task StartRunAsync()
    {
        ListApps();
        AppChoice? app = Trend.RunApp is { Length: > 0 } wanted ? Apps.FirstOrDefault(a => a.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) : SelectedApp;
        Trend.RunProblem = app is null ? $"{(Trend.RunApp is { Length: > 0 } name ? SessionRow.ShortName(name) : "No app")} is not open. Start the game first and come back here." : null;
        if (app is not null)
        {
            SelectedApp = app;
            await StartAsync();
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
                ShowGroups(Full(row));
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

    /// <summary>Keeps or lets go of the seconds of this session after 30 days.</summary>
    [RelayCommand]
    public void ToggleKeep()
    {
        if (Current is { } row)
        {
            _services.History.KeepSession(row.Id, !row.Session.IsKept);
            row.Session = row.Session with { IsKept = !row.Session.IsKept };
            ShowGroups(Full(row));
        }
    }

    [RelayCommand]
    public void Answer(GameChoice question) => Decide(question, RecordMode.Everything);

    [RelayCommand]
    public void AnswerNo(GameChoice question) => Decide(question, RecordMode.Nothing);

    /// <summary>What to record of the game that is chosen on the Games tab.</summary>
    [RelayCommand]
    public void ChooseMode(RecordMode mode)
    {
        if (CurrentGame is { Place: { } place } game && game.Mode != mode)
        {
            Decide(new GameChoice(place, game.Name, null), mode);
        }
    }

    /// <summary>Goes back to what SystemLens would do by itself. A game that only the user knew leaves the list.</summary>
    [RelayCommand]
    public void ForgetChoice()
    {
        if (CurrentGame is { Place: { } place, IsDecided: true } game)
        {
            _services.History.RemoveGameChoice(place);
            GamesNote = $"SystemLens decides again about {game.Name}." + (game.Sessions.Count > 0 ? " Its sessions stay." : "");
            _ = ListGamesAsync();
        }
    }

    [RelayCommand]
    public void AddGame()
    {
        if (_services.ListPlaces.ChooseProgram() is { } path)
        {
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            Judgement judged = _services.Auto.Judge.Judge(path, [], []);
            _services.History.SetGameChoice(new GameChoice(path, judged.As == JudgedAs.Game ? judged.Name : name, judged.AntiCheat is null ? RecordMode.Everything : RecordMode.PlayTime));
            GamesNote = $"{name} was added.";
            _ = ListGamesAsync();
        }
    }

    [RelayCommand]
    public void ShowSessionsOfGame()
    {
        if (CurrentGame is { } game)
        {
            TimeFilter = AllTime;
            GameFilter = GameFilters.FirstOrDefault(f => f.Game == game.Name) ?? AllGames;
            Tab = GamingTab.Sessions;
        }
    }

    protected override void OnShown()
    {
        FrameAccess access = _services.GameRecorder.CheckAccess();
        AccessProblem = access.IsAllowed ? null : access.Problem;
        AccessCommand = access.IsAllowed ? null : $"Add-LocalGroupMember -SID S-1-5-32-559 -Member \"{(_services.IsDemo ? "Demo" : Environment.UserName)}\"";
        Auto.Refresh();
        Questions = [.. _services.History.GameChoices().Where(c => c.Mode is null)];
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
        GamesNote = null;
    }

    partial void OnGameFilterChanged(SessionFilter value) => Filter();

    partial void OnTimeFilterChanged(SessionFilter value) => Filter();

    partial void OnTabChanged(GamingTab value)
    {
        SaveName();
        if (value == GamingTab.Games)
        {
            _ = ListGamesAsync();
        }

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
        SessionNotes notes = value?.Session.Notes ?? new SessionNotes();
        (NotedResolution, NotedSettings, NotedText) = (notes.Resolution, notes.Settings, notes.Text);
        OnPropertyChanged(nameof(NotesSummary));
        Describe(value);
    }

    /// <summary>Lets the part in the background record again.</summary>
    private void LetGo()
    {
        _holdBack?.Dispose();
        _holdBack = null;
    }

    /// <summary>The part in the background can have saved a session or asked something since.</summary>
    private void Look()
    {
        Auto.Refresh();
        Questions = Questions is var before && _services.History.GameChoices().Where(c => c.Mode is null).ToArray() is var now && now.SequenceEqual(before) ? before : now;
        if (_loaded && !IsRecording && !IsWorking && !IsConfirmingErase && _services.History.NewestSession() is var newest && newest > _newest)
        {
            _newest = newest;
            _ = LoadAsync(null);
        }
    }

    private void Decide(GameChoice about, RecordMode mode)
    {
        _services.History.SetGameChoice(about with { Mode = mode });
        Questions = [.. Questions.Where(q => q.Place != about.Place)];
        GamesNote = null;
        _ = ListGamesAsync();
    }

    private async Task ListGamesAsync()
    {
        string? chosen = CurrentGame?.Name;
        IReadOnlyList<SessionRow> sessions = AllRows;
        IReadOnlyList<GameRow> games = await Task.Run(() => GameRow.Build(sessions, _services.Auto.FindGames(), _services.History.GameChoices(), _services.Auto.Judge));
        Games = games;
        CurrentGame = games.FirstOrDefault(g => g.Name == chosen) ?? (games.Count > 0 ? games[0] : null);
    }

    private void Filter()
    {
        DateTimeOffset since = TimeFilter?.Days is { } days ? DateTimeOffset.Now.AddDays(-days) : DateTimeOffset.MinValue;
        long? chosen = Current?.Id;
        Rows = [.. AllRows.Where(r => r.SortedAt >= since && (GameFilter?.Game is not { } game || game.Equals(r.Game, StringComparison.OrdinalIgnoreCase)))];
        FilterNote = $"{Format.Plural(Rows.Count, "session", "sessions")}, played {GameRow.Hours(Rows.Sum(r => r.LengthValue))}";
        EmptyNote = AllRows.Count == 0 ? "No sessions yet." : Rows.Count == 0 ? "No session fits these filters." : null;
        Current = Rows.FirstOrDefault(r => r.Id == chosen) ?? (Rows.Count > 0 ? Rows[0] : null);
        OnPropertyChanged(nameof(HasSessions));
    }

    public bool HasSessions => AllRows.Count > 0;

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
            LetGo();
        }

        _saving = null;
        if (saved is { } id)
        {
            CountRun(id);
            Tab = Tab == GamingTab.Compare && Trend.IsRunning ? GamingTab.Compare : GamingTab.Sessions;
            await LoadAsync(saved);
        }
    }

    private (long? Id, string? Problem) Save(IRecording recording)
    {
        GameSession session = SessionBuilder.Build(recording.Stop());
        if (_game is { } game)
        {
            session = session with { Game = game.Name, Context = (session.Context ?? new SessionContext()) with { GameBuild = game.Build } };
        }

        return session.CountedSeconds < 1 ? (null, $"Nothing was saved, because {session.App} was not in front long enough. Start the recording, switch to it and stay there.")
            : (_services.History.AddSession(session).Id, null);
    }

    /// <summary>Sessions from before 1.1 know only the program. A later session of the same program gives them its name.</summary>
    internal static IReadOnlyList<GameSession> WithNames(IReadOnlyList<GameSession> sessions)
    {
        Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (GameSession session in sessions.Where(s => s.Game is not null))
        {
            names.TryAdd(session.App, session.Game!);
        }

        return [.. sessions.Select(s => s.Game is null && names.TryGetValue(s.App, out string? game) ? s with { Game = game } : s)];
    }

    /// <summary>Shows one session, for example from search.</summary>
    public async Task OpenSessionAsync(long id)
    {
        await OpenSessionsAsync(id);
        if (Current?.Id != id)
        {
            _shell.Notice = "This session is no longer there.";
        }
    }

    /// <summary>Shows the sessions of one game, for example from search.</summary>
    public async Task OpenGameAsync(string game)
    {
        await OpenSessionsAsync(null);
        TimeFilter = AllTime;
        GameFilter = GameFilters.FirstOrDefault(f => string.Equals(f.Game, game, StringComparison.OrdinalIgnoreCase)) ?? AllGames;
    }

    private async Task OpenSessionsAsync(long? select)
    {
        _loaded = true; // This reads the sessions itself, so the page need not when it is shown.
        _shell.SelectedPage = this;
        Tab = GamingTab.Sessions;
        await LoadAsync(select);
    }

    private async Task LoadAsync(long? select)
    {
        _loaded = true;
        long? wanted = select ?? Current?.Id;
        SessionRow[] rows;
        try
        {
            rows = await Task.Run(() => WithNames(_services.History.Sessions()).Select(s => new SessionRow(s, LimitReport.Of(s))).ToArray());
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            _loaded = false;
            EmptyNote = "The recorded sessions could not be read. " + ex.Message;
            return;
        }

        (long? first, long? second) = (First?.Id, Second?.Id);
        _newest = rows.Length == 0 ? 0 : rows.Max(r => r.Id);
        AllRows = rows;
        IsIntroOpen |= rows.Length == 0;
        SessionFilter[] games = [AllGames, .. rows.Select(r => r.Game).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).Select(g => new SessionFilter(g, g))];
        SessionFilter kept = games.FirstOrDefault(g => g == GameFilter) ?? AllGames;
        GameFilters = games;
        GameFilter = select is not null && rows.FirstOrDefault(r => r.Id == select)?.Game is { } shown && kept.Game is not null && kept.Game != shown ? AllGames : kept;
        TimeFilter = select is null ? TimeFilter : AllTime;
        Filter();
        Current = Rows.FirstOrDefault(r => r.Id == wanted) ?? (Rows.Count > 0 ? Rows[0] : null);
        First = rows.FirstOrDefault(r => r.Id == first);
        Second = rows.FirstOrDefault(r => r.Id == second);
        OnPropertyChanged(nameof(CanCompare));
        Trend.Update(rows);
        if (Tab == GamingTab.Games)
        {
            await ListGamesAsync();
        }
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

        GameSession session = Full(row);
        static SessionReading Reading(string label, string topic, string? value, string unit) => new(label, topic, value ?? "Missing", value is null or "Missing" ? "" : unit);
        static string? Percent(double? value) => value is { } v ? Format.Percent(v) : null;
        Usual(session);
        if (session.IsPlayTimeOnly)
        {
            Readings = [Reading("Played", "auto-recording", GameRow.Hours(session.CountedSeconds), "with the game in front"), Reading("Open", "auto-recording", GameRow.Hours(session.Seconds), "from start to end")];
            FrameTimes = null;
            (LimitDetail, Action) = ([], null);
            Detail = [new DetailPart("Keep in mind", [new DetailItem("Only the play time of this game is recorded. The tab Games says why and lets you change it.")])];
            return;
        }

        Readings =
        [
            Reading("Average", "frame-rate", row.Average, "frames a second"),
            Reading("Slowest 1%", "slowest-frames", row.Slowest, "frames a second"),
            Reading("Stutters", "stutter", row.Stutters, "a minute"),
            Reading("Graphics card", "gpu", Percent(Value(session, "graphics")), "busy"),
            Reading("Busiest thread", "performance-limit", Percent(Value(session, "thread")), "busy"),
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
        notes = row.Session.HasSeconds ? notes : [.. notes, new DetailItem($"This session is older than {Core.History.HistoryStore.SecondsRetention.Days} days, so only its results are kept. The charts and the list of stutters are gone.")];
        Detail = notes.Length > 0 ? [new DetailPart("Keep in mind", notes)] : [];
        Action = row.Limit.Action;
    }

    private void Usual(GameSession session)
    {
        (UsualHeadline, UsualTable, UsualDetail) = (null, null, []);
        if (!RunComparison.IsUsable(session))
        {
            return;
        }

        IReadOnlyList<GameSession> usual = GameHistory.Usual(session, AllRows.Where(r => r.Game.Equals(session.Game ?? SessionRow.ShortName(session.App), StringComparison.OrdinalIgnoreCase)).Select(r => r.Session));
        if (usual.Count < RunComparison.FewestRuns)
        {
            UsualHeadline = $"Not known yet. It takes {RunComparison.FewestRuns} earlier sessions of this game, and there {(usual.Count == 1 ? "is" : "are")} {usual.Count}.";
            return;
        }

        RunComparison result = RunComparison.Of(usual, [session]);
        UsualHeadline = $"This session {result.Result}.";
        UsualTable = MetricTable.Of(result, "Usual", "This session");
        UsualDetail =
        [
            new("Compared with", [new DetailItem($"The {usual.Count} sessions of this game before it.")]),
            new("Set up differently", TrendViewModel.Differences(usual, [session])),
            new("Keep in mind", [.. result.Cautions.Select(c => new DetailItem(c))]),
        ];
    }

    private void ShowGroups(GameSession session)
    {
        foreach ((SessionGroup group, ReportGroup report) in Groups.Zip(SessionReport.Of(session, _target)))
        {
            group.Show(session, report);
        }
    }

    /// <summary>
    /// The list holds only summaries. The seconds are read for the session that is looked at.
    /// Only the list knows the name of the game for a session from before 1.1.
    /// </summary>
    private GameSession Full(SessionRow row) => row.Session.HasSeconds && _services.History.Session(row.Id) is { } whole ? whole with { Game = row.Session.Game } : row.Session;

    private static double? Value(GameSession session, string metric) => SessionMetrics.All.First(m => m.Key == metric).Value(session);

    private static bool IsTarget(int rate) => rate is >= 10 and <= 1000;

    private static FrameChartData? Chart(GameSession session) => session.Frames is not { } frames || session.Timeline.Count == 0 ? null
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
            ComparisonHeadline = Comparable.Count < 2 ? "It takes two sessions. Record one before a change and one after it." : "Choose two sessions.";
            (Measures, Numbers) = ([], []);
            ComparisonDetail = [];
            (FirstFrames, SecondFrames) = (null, null);
            return;
        }

        SessionComparison result = SessionComparison.Of(first.Session, second.Session, [.. AllRows.Select(r => r.Session)]);
        ComparisonHeadline = result.Headline;
        (Measures, Numbers) = (result.Measures, result.Numbers);
        if (result.Refusal is not null)
        {
            ComparisonDetail = [];
            (FirstFrames, SecondFrames) = (null, null);
            return;
        }

        if (result.Measures.Count == 0)
        {
            IsNumbersOpen = true;
            ComparisonDetail = [];
            (FirstFrames, SecondFrames) = (null, null);
            return;
        }

        FrameChartData? a = Chart(Full(first));
        FrameChartData? b = Chart(Full(second));
        double top = Math.Max(a is null ? 0 : FrameChart.Top(a), b is null ? 0 : FrameChart.Top(b));
        (FirstFrames, SecondFrames) = a is null || b is null ? (null, null) : (a with { Top = top }, b with { Top = top });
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
