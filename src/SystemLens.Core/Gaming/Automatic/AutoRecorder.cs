using SystemLens.Core.History;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Gaming.Automatic;

/// <summary>The program whose window is in front.</summary>
/// <param name="FillsScreen">Its window covers the whole display.</param>
public sealed record ProgramInFront(int Id, string Path, bool FillsScreen);

/// <summary>What the automatic recorder sees of the PC. Everything here only reads.</summary>
public interface IGameWatch
{
    /// <summary>Null when nothing is in front or Windows does not say what it is.</summary>
    ProgramInFront? InFront();

    bool IsRunning(ProgramInFront program);

    /// <summary>Every process that runs the program with this file name.</summary>
    IReadOnlyList<int> ProcessesOf(string program);

    /// <summary>How busy a process keeps the graphics card, in percent. Slower than the other questions.</summary>
    double GraphicsUse(int process);
    IReadOnlyList<FoundGame> Games();
    string? AntiCheatIn(string folder);
    MachineProfile? ReadMachine();

    /// <summary>The window of SystemLens records something itself.</summary>
    bool IsRecordingByHand();
}

public enum AutoState { Waiting, Recording, Paused }

/// <summary>What the automatic recorder is doing, for the icon and the Gaming page.</summary>
/// <param name="Problem">What went wrong the last time, or null.</param>
public sealed record AutoStatus(AutoState State, string? Game = null, RecordMode Mode = RecordMode.Nothing, DateTimeOffset? Since = null, string? Problem = null);

/// <summary>
/// Waits for a game, records it and saves the session when it ends. It looks every few seconds and only at the window in
/// front, because that is enough to notice a game and costs almost nothing.
/// </summary>
public sealed class AutoRecorder(IGameWatch watch, IGameRecorder recorder, HistoryStore history, TimeProvider? time = null) : IDisposable
{
    public const string PausedSetting = "gaming.auto.paused";
    public static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(5);

    /// <summary>A longer game is saved in parts. That keeps memory small, and a power cut loses no more than this.</summary>
    public static readonly TimeSpan LongestPart = TimeSpan.FromHours(2);

    /// <summary>Less than this in front is not worth a session.</summary>
    public static readonly TimeSpan ShortestInFront = TimeSpan.FromMinutes(1);
    public const double UsesGraphics = 15;
    private const int LooksBeforeAsking = 3;
    private static readonly TimeSpan AsleepAfter = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LibraryIsFresh = TimeSpan.FromMinutes(10);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly GameJudge _judge = new(GameCatalog.Load(), watch.AntiCheatIn);
    private IReadOnlyList<FoundGame> _games = [];
    private DateTimeOffset _gamesRead = DateTimeOffset.MinValue;
    private Playing? _playing;
    private string? _problem;
    private (string Path, int Looks) _unknown = ("", 0);
    private (string Path, DateTimeOffset Until) _quiet = ("", DateTimeOffset.MinValue);

    public AutoStatus Status { get; private set; } = new(AutoState.Waiting);

    /// <summary>A program that might be a game was seen for the first time. The question is already stored.</summary>
    public event Action<GameChoice>? Asked;

    public static bool IsPaused(HistoryStore history) => history.GetSetting(PausedSetting) == "on";

    public static void SetPaused(HistoryStore history, bool paused) => history.SetSetting(PausedSetting, paused ? "on" : "off");

    /// <summary>Looks once. Returns true when the status changed.</summary>
    public bool Look()
    {
        AutoStatus before = Status;
        if (IsPaused(history) || watch.IsRecordingByHand())
        {
            Finish();
            _unknown = ("", 0);
            Status = new AutoStatus(IsPaused(history) ? AutoState.Paused : AutoState.Waiting, Problem: _problem);
            return Status != before;
        }

        ProgramInFront? front = watch.InFront();
        Judgement? judged = front is null ? null : Judge(front.Path);
        if (_playing is { } playing)
        {
            playing.Look(front, _time.GetUtcNow());
            bool isInFront = front?.Path.Equals(playing.Path, StringComparison.OrdinalIgnoreCase) == true;
            bool isOther = judged is { As: JudgedAs.Game, Mode: not RecordMode.Nothing } && !isInFront;

            // The choice for a game is made in SystemLens, so the game is usually not in front when it changes.
            bool isChanged = (isInFront ? judged! : Judge(playing.Path)).Mode != playing.Judged.Mode;
            if (playing.HasEnded || isOther || isChanged || playing.Seconds >= LongestPart.TotalSeconds)
            {
                Finish();
            }
        }

        if (_playing is null && front is not null)
        {
            if (judged is { As: JudgedAs.Game, Mode: not RecordMode.Nothing })
            {
                Begin(front, judged);
            }
            else if (judged is { As: JudgedAs.Unknown })
            {
                AskAbout(front);
            }
        }

        Status = _playing is { } now ? new AutoStatus(AutoState.Recording, now.Judged.Name, now.Judged.Mode, now.StartedAt, _problem) : new AutoStatus(AutoState.Waiting, Problem: _problem);
        return Status != before;
    }

    /// <summary>Saves what was recorded so far.</summary>
    public void Finish()
    {
        if (_playing is not { } playing)
        {
            return;
        }

        _playing = null;
        try
        {
            if (playing.Stop() is { } session && session.CountedSeconds >= ShortestInFront.TotalSeconds)
            {
                history.AddSession(session);
            }

            _problem = null;
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or IOException)
        {
            _problem = "The last session could not be saved. " + ex.Message;
        }
        finally
        {
            playing.Dispose();
        }
    }

    public void Dispose() => Finish();

    private Judgement Judge(string path)
    {
        if (_time.GetUtcNow() - _gamesRead > LibraryIsFresh)
        {
            ReadGames();
        }

        return _judge.Judge(path, _games, history.GameChoices());
    }

    private void ReadGames()
    {
        _games = watch.Games();
        _gamesRead = _time.GetUtcNow();
    }

    private void Begin(ProgramInFront front, Judgement judged)
    {
        ReadGames(); // The game may have been updated since the last look, and its build number belongs to the session.
        judged = _judge.Judge(front.Path, _games, history.GameChoices());
        string program = Path.GetFileName(front.Path);
        IReadOnlyList<int> processes = watch.ProcessesOf(program);
        try
        {
            IRecording? recording = judged.Mode == RecordMode.Everything ? recorder.Start(new RunningApp(program, processes.Count > 0 ? processes : [front.Id], 0), watch.ReadMachine()) : null;
            _playing = new Playing(front, judged, recording, watch, _time.GetUtcNow());
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _problem = $"{judged.Name} could not be recorded. {ex.Message}";
            _playing = new Playing(front, judged, null, watch, _time.GetUtcNow());
        }
    }

    private void AskAbout(ProgramInFront front)
    {
        // A place that was asked about before is judged as unknown too, but its question is already stored.
        if (!front.FillsScreen || front.Path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase)
            || history.GameChoices().Any(c => c.Place.Equals(front.Path, StringComparison.OrdinalIgnoreCase)))
        {
            _unknown = ("", 0);
            return;
        }

        if (_quiet.Path == front.Path && _time.GetUtcNow() < _quiet.Until)
        {
            return;
        }

        if (watch.GraphicsUse(front.Id) < UsesGraphics)
        {
            _quiet = (front.Path, _time.GetUtcNow().AddMinutes(1)); // Asking Windows costs more than looking, so not every time.
            return;
        }

        _unknown = _unknown.Path == front.Path ? (front.Path, _unknown.Looks + 1) : (front.Path, 1);
        if (_unknown.Looks >= LooksBeforeAsking)
        {
            var question = new GameChoice(front.Path, Path.GetFileNameWithoutExtension(front.Path), null);
            history.SetGameChoice(question);
            _unknown = ("", 0);
            Asked?.Invoke(question);
        }
    }

    /// <summary>A game that runs now. Without a recording, only the time is counted.</summary>
    private sealed class Playing(ProgramInFront front, Judgement judged, IRecording? recording, IGameWatch watch, DateTimeOffset now) : IDisposable
    {
        private DateTimeOffset _last = now;
        private double _inFront;
        private bool _wasInFront = true;

        public string Path => front.Path;
        public Judgement Judged => judged;
        public DateTimeOffset StartedAt { get; } = now;
        public bool HasEnded { get; private set; }
        public double Seconds => recording?.Progress.Seconds ?? (_last - StartedAt).TotalSeconds;

        public void Look(ProgramInFront? inFront, DateTimeOffset at)
        {
            if (recording is not null)
            {
                HasEnded = recording.Progress.AppHasEnded;
                return;
            }

            if (!watch.IsRunning(front))
            {
                HasEnded = true;
                return;
            }

            double passed = (at - _last).TotalSeconds;
            if (passed > AsleepAfter.TotalSeconds)
            {
                HasEnded = true; // The PC slept. That time was not played, so what follows is a session of its own.
                return;
            }

            bool isInFront = inFront?.Path.Equals(front.Path, StringComparison.OrdinalIgnoreCase) == true;
            _inFront += isInFront && _wasInFront ? passed : 0;
            _wasInFront = isInFront;
            _last = at;
        }

        public GameSession? Stop()
        {
            if (recording is null)
            {
                return new GameSession
                {
                    App = System.IO.Path.GetFileName(front.Path),
                    Game = judged.Name,
                    StartedAt = StartedAt,
                    Seconds = (_last - StartedAt).TotalSeconds,
                    CountedSeconds = _inFront,
                    FramesProblem = "Only the play time of this game is recorded.",
                    Timeline = [],
                    IsPlayTimeOnly = true,
                    Context = judged.Build is null ? null : new SessionContext { GameBuild = judged.Build },
                };
            }

            GameSession session = SessionBuilder.Build(recording.Stop());
            return session with { Game = judged.Name, Context = (session.Context ?? new SessionContext()) with { GameBuild = judged.Build } };
        }

        public void Dispose() => recording?.Dispose();
    }
}
