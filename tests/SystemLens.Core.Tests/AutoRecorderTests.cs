using SystemLens.Core.Gaming;
using SystemLens.Core.Gaming.Automatic;
using SystemLens.Core.History;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Tests;

public sealed class AutoRecorderTests : IDisposable
{
    private const string Library = @"D:\SteamLibrary\steamapps\common\Star Courier\";
    private const string Courier = Library + @"bin\StarCourier.exe";
    private const string League = @"C:\Riot Games\League of Legends\Game\League of Legends.exe";
    private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
    private readonly HistoryStore _history;
    private readonly Pc _pc = new();
    private readonly AutoRecorder _recorder;

    public AutoRecorderTests()
    {
        _history = new HistoryStore(Path.Combine(_folder, "h.db"));
        _recorder = new AutoRecorder(_pc, _pc, _history, _pc);
    }

    public void Dispose()
    {
        _recorder.Dispose();
        _history.Dispose();
        Directory.Delete(_folder, true);
    }

    [Fact]
    public void A_game_is_recorded_from_start_to_end()
    {
        Look(null);
        Assert.Equal(AutoState.Waiting, _recorder.Status.State);
        DateTimeOffset start = _pc.Now;
        Look(Courier);
        Assert.Equal(new AutoStatus(AutoState.Recording, "Star Courier", RecordMode.Everything, start), _recorder.Status);
        Look(null); // Another window is in front, and the game still runs.
        Assert.Equal(AutoState.Recording, _recorder.Status.State);
        _pc.Seconds = 600;
        _pc.Running = null;
        Look(null);
        Assert.Equal(AutoState.Waiting, _recorder.Status.State);
        GameSession session = Assert.Single(_history.Sessions());
        Assert.Equal(("Star Courier", "StarCourier.exe", "77", 600), (session.Game, session.App, session.Context!.GameBuild, session.Seconds));
        Assert.False(session.IsPlayTimeOnly);
    }

    [Fact]
    public void Strict_anti_cheat_means_play_time_until_the_user_decides()
    {
        LookFor(TimeSpan.FromMinutes(3), League);
        Assert.Equal((RecordMode.PlayTime, 0), (_recorder.Status.Mode, _pc.Started)); // Event tracing never began.
        _pc.Now += TimeSpan.FromHours(8); // The PC slept.
        LookFor(TimeSpan.FromMinutes(2), League);
        _pc.Running = null;
        Look(null);
        Assert.Equal([115.0, 175.0], _history.Sessions().Select(s => s.Seconds)); // From the first look to the last, without the night.
        GameSession session = _history.Sessions()[0];
        Assert.True(session.IsPlayTimeOnly);
        Assert.Equal(115, session.CountedSeconds);
        Assert.Null(session.Frames);
        Assert.StartsWith("Not recorded", SessionReport.Of(session, 120)[0].Unknown);

        _history.SetGameChoice(new GameChoice(League, "League of Legends", RecordMode.Everything));
        Look(League);
        Assert.Equal((RecordMode.Everything, 1), (_recorder.Status.Mode, _pc.Started));

        // An anti-cheat that lies in the folder of an unknown game counts as well.
        _pc.AntiCheat = "Example Anti-Cheat";
        Assert.Equal((RecordMode.PlayTime, "Example Anti-Cheat"), Judge(Library + "Other.exe") is var other ? (other.Mode, other.AntiCheat) : default);
    }

    [Fact]
    public void It_stays_out_when_told_to()
    {
        AutoRecorder.SetPaused(_history, true);
        Look(Courier);
        Assert.Equal((AutoState.Paused, 0), (_recorder.Status.State, _pc.Started));
        AutoRecorder.SetPaused(_history, false);
        Look(Courier);
        _pc.Seconds = 90;
        _pc.ByHand = true;
        Look(Courier);
        Assert.Equal(AutoState.Waiting, _recorder.Status.State);
        Assert.Single(_history.Sessions()); // What it had is not lost.
        _pc.ByHand = false;
        Look(Courier);
        _history.SetGameChoice(new GameChoice(Library, "Star Courier", RecordMode.Nothing));
        Look(null); // The choice is made in SystemLens, so the game is not in front.
        Assert.Equal((AutoState.Waiting, 2), (_recorder.Status.State, _pc.Started));
        Look(Courier);
        Assert.Equal((AutoState.Waiting, 2), (_recorder.Status.State, _pc.Started));
    }

    [Fact]
    public void Long_games_come_in_parts_and_short_ones_are_dropped()
    {
        Look(Courier);
        _pc.Seconds = 20;
        _pc.Running = null;
        Look(null);
        Assert.Empty(_history.Sessions());

        Look(Courier);
        _pc.Seconds = AutoRecorder.LongestPart.TotalSeconds;
        Look(Courier);
        Assert.Single(_history.Sessions());
        Assert.Equal((AutoState.Recording, 3), (_recorder.Status.State, _pc.Started));
    }

    [Fact]
    public void An_unknown_program_that_fills_the_screen_is_asked_about_once()
    {
        const string unknown = @"C:\Games\TinyRacer\TinyRacer.exe";
        var asked = new List<GameChoice>();
        _recorder.Asked += asked.Add;
        _pc.FillsScreen = false;
        LookFor(TimeSpan.FromMinutes(2), unknown);
        _pc.FillsScreen = true;
        LookFor(TimeSpan.FromMinutes(2), @"C:\Program Files\Browser\chrome.exe");
        _pc.Graphics = 2;
        LookFor(TimeSpan.FromMinutes(3), unknown);
        Assert.Empty(asked);
        Assert.InRange(_pc.GraphicsQuestions, 1, 4); // Not at every look.
        _pc.Graphics = 60;
        LookFor(TimeSpan.FromMinutes(10), unknown);
        Assert.Equal(new GameChoice(unknown, "TinyRacer", null), Assert.Single(asked));
        Assert.Equal(0, _pc.Started);

        _history.SetGameChoice(asked[0] with { Mode = RecordMode.Everything });
        Look(unknown);
        Assert.Equal("TinyRacer", _recorder.Status.Game);
    }

    [Theory]
    [InlineData(Library + "StarCourierLauncher.exe", JudgedAs.NoGame)]
    [InlineData(Library + "UnityCrashHandler64.exe", JudgedAs.NoGame)]
    [InlineData(Library + "chrome.exe", JudgedAs.NoGame)]
    [InlineData(@"C:\Users\a\AppData\Local\AnthropicClaude\claude.exe", JudgedAs.NoGame)]
    [InlineData(@"C:\Riot Games\League of Legends\LeagueClientUx.exe", JudgedAs.NoGame)]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Star Courier 2\Other.exe", JudgedAs.Unknown)]
    [InlineData(Courier, JudgedAs.Game)]
    [InlineData(League, JudgedAs.Game)]
    public void Programs_are_told_apart_by_where_they_are(string path, JudgedAs expected) => Assert.Equal(expected, Judge(path).As);

    [Fact]
    public void A_choice_for_one_program_beats_everything_that_is_known()
    {
        GameChoice[] choices = [new(Library, "Star Courier", RecordMode.Nothing), new(Library + "Launcher.exe", "Odd", RecordMode.PlayTime)];
        Assert.Equal(RecordMode.PlayTime, Judge(Library + "Launcher.exe", choices).Mode);
        Assert.Equal(JudgedAs.NoGame, Judge(Courier, choices).As);
    }

    [Fact]
    public void Files_of_launchers_are_read_and_nonsense_is_left_out()
    {
        var catalog = GameCatalog.Load();
        Assert.Equal([@"C:\Program Files (x86)\Steam", @"D:\SteamLibrary"], GameLibrary.SteamFolders("""
            "libraryfolders"
            {
            	"0"
            	{
            		"path"		"C:\\Program Files (x86)\\Steam"
            		"apps" { "228980" "1" }
            	}
            	"1"
            	{
            		"path"		"D:\\SteamLibrary"
            	}
            }
            """));
        const string manifest = "\"AppState\"\n{\n\t\"appid\"\t\t\"10\"\n\t\"name\"\t\t\"Star \\\"Courier\\\"\"\n\t\"installdir\"\t\t\"Star Courier\"\n\t\"buildid\"\t\t\"77\"\n\t\"UserConfig\"\n\t{\n\t\t\"name\"\t\t\"other\"\n\t}\n}";
        Assert.Equal(new FoundGame("Star \"Courier\"", Library, "Steam") { Build = "77" }, GameLibrary.SteamGame(manifest, @"D:\SteamLibrary", catalog));
        Assert.Null(GameLibrary.SteamGame(manifest.Replace("\"Star Courier\"", "\"..\"", StringComparison.Ordinal), @"D:\SteamLibrary", catalog));
        Assert.Null(GameLibrary.SteamGame(manifest.Replace("\"Star Courier\"", "\"Steamworks Shared\"", StringComparison.Ordinal), @"D:\SteamLibrary", catalog));
        Assert.Null(GameLibrary.SteamGame("nonsense", @"D:\SteamLibrary", catalog));

        const string epic = """{ "DisplayName": "Arena", "InstallLocation": "E:/Epic/Arena", "AppVersionString": "1.2-live", "AppCategories": ["public", "games"] }""";
        Assert.Equal(new FoundGame("Arena", @"E:\Epic\Arena\", "Epic Games") { Build = "1.2-live" }, GameLibrary.EpicGame(epic));
        Assert.Null(GameLibrary.EpicGame(epic.Replace("games", "engines", StringComparison.Ordinal)));
        Assert.Null(GameLibrary.EpicGame(epic.Replace("E:/Epic/Arena", "E:/", StringComparison.Ordinal))); // A whole drive is no game.
        Assert.Null(GameLibrary.EpicGame("["));

        Assert.Equal([League, @"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe"],
            GameLibrary.RiotGames("""{ "associated_client": { "C:/Riot Games/League of Legends/": "x", "C:/Riot Games/VALORANT/live/": "x", "C:/": "x" }, "rc_default": "x" }""").Select(g => g.Place));
        Assert.Empty(GameLibrary.RiotGames("""{ "associated_client": 3 }"""));
    }

    [Fact]
    public void Old_sessions_keep_their_numbers_but_not_their_seconds()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        GameSession Of(int days) => GamingTests.Example() with { StartedAt = now.AddDays(-days) };
        GameSession old = _history.AddSession(Of(40));
        GameSession kept = _history.AddSession(Of(41));
        GameSession young = _history.AddSession(Of(3));
        _history.KeepSession(kept.Id, true);
        long before = _history.SessionBytes();
        _history.ReduceSessions(now);
        Assert.InRange(_history.SessionBytes(), 1, before - 1);
        Assert.InRange(SessionData.Write(_history.Session(old.Id)!).Length, 1, 3000);

        GameSession reduced = _history.Session(old.Id)!;
        Assert.False(reduced.HasSeconds);
        Assert.Empty(reduced.Timeline);
        Assert.True(_history.Session(kept.Id) is { HasSeconds: true, IsKept: true, Timeline.Count: > 0 });
        Assert.True(_history.Session(young.Id)!.HasSeconds);

        foreach (Metric metric in SessionMetrics.All)
        {
            double? was = metric.Value(old);
            Assert.True(was is null ? metric.Value(reduced) is null : Math.Abs(metric.Value(reduced)!.Value - was.Value) <= Math.Abs(was.Value) / 1000, metric.Key);
        }

        Assert.Equal(LimitReport.Of(old).Title, LimitReport.Of(reduced).Title);
        Assert.Equal(old.RefreshHertz, reduced.RefreshHertz);
        Assert.Equal(old.TimeUnder(97)!.Value, reduced.TimeUnder(97)!.Value, 0.02);
        _history.ReduceSessions(now); // A second time changes nothing.
        Assert.Equal(old.Frames, _history.Session(old.Id)!.Frames);
        Assert.Equal(3, _history.Sessions().Count);
    }

    private Judgement Judge(string path, IReadOnlyList<GameChoice>? choices = null) => new GameJudge(GameCatalog.Load(), _pc.AntiCheatIn).Judge(path, _pc.Games(), choices ?? []);

    private void Look(string? inFront)
    {
        _pc.Front = inFront;
        _pc.Running = inFront ?? _pc.Running;
        _recorder.Look();
        _pc.Now += AutoRecorder.LookEvery;
    }

    private void LookFor(TimeSpan time, string inFront)
    {
        for (TimeSpan passed = default; passed < time; passed += AutoRecorder.LookEvery)
        {
            Look(inFront);
        }
    }

    /// <summary>A PC whose clock, windows and games the test decides.</summary>
    private sealed class Pc : TimeProvider, IGameWatch, IGameRecorder
    {
        public DateTimeOffset Now { get; set; } = new(2026, 5, 1, 20, 0, 0, TimeSpan.Zero);
        public string? Front { get; set; }
        public string? Running { get; set; }
        public bool FillsScreen { get; set; } = true;
        public double Graphics { get; set; } = 60;
        public int GraphicsQuestions { get; private set; }
        public string? AntiCheat { get; set; }
        public bool ByHand { get; set; }
        public int Started { get; private set; }

        /// <summary>How long the recording has run.</summary>
        public double Seconds { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
        public ProgramInFront? InFront() => Front is null ? null : new ProgramInFront(7, Front, FillsScreen);
        public bool IsRunning(ProgramInFront program) => Running == program.Path;
        public IReadOnlyList<int> ProcessesOf(string program) => [7];

        public double GraphicsUse(int process)
        {
            GraphicsQuestions++;
            return Graphics;
        }

        public IReadOnlyList<FoundGame> Games() => [new("Star Courier", Library, "Steam") { Build = "77" }];
        public string? AntiCheatIn(string folder) => AntiCheat;
        public MachineProfile? ReadMachine() => null;
        public bool IsRecordingByHand() => ByHand;
        public FrameAccess CheckAccess() => new(true);
        public IReadOnlySet<int> ProcessesWithWindow() => new HashSet<int>();

        public IRecording Start(RunningApp app, MachineProfile? machine)
        {
            Started++;
            Seconds = 0;
            return new Recording(this, app.Name);
        }

        private sealed class Recording(Pc pc, string app) : IRecording
        {
            private readonly string? _path = pc.Front;

            public RecordingProgress Progress => new(pc.Seconds, pc.Seconds, null, pc.Running != _path, null);

            public RawSession Stop() => new() { App = app, StartedAt = pc.Now, Seconds = pc.Seconds, InFront = [new Stretch(0, pc.Seconds)] };

            public void Dispose()
            {
            }
        }
    }
}
