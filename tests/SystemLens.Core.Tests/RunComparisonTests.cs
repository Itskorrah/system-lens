using SystemLens.Core.Changes;
using SystemLens.Core.Gaming;

namespace SystemLens.Core.Tests;

public class RunComparisonTests
{
    private static readonly DateTimeOffset Start = new(2026, 5, 1, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_session_is_judged_only_beyond_what_is_normal_for_the_game()
    {
        GameSession[] steady = [Run(1, 99), Run(2, 100), Run(3, 101), Run(4, 100)];
        GameSession[] uneven = [Run(1, 80), Run(2, 100), Run(3, 120), Run(4, 100)];
        Assert.Equal(Verdict.Better, Average(steady, Run(9, 110)).Verdict);
        Assert.Equal(Verdict.Worse, Average(steady, Run(9, 90)).Verdict);
        Assert.Equal(Verdict.NoRealDifference, Average(uneven, Run(9, 110)).Verdict);
        Assert.Equal(Verdict.NoRealDifference, Average([Run(1, 100), Run(2, 100), Run(3, 100)], Run(9, 102.5)).Verdict); // Alike by luck, but 3% is never much.
        Assert.Null(RunComparison.Compare(Get("average"), [Run(1, 100), Run(2, 100)], [Run(9, 200)]));
        Assert.StartsWith("ran better: the average was", RunComparison.Of(steady, [Run(9, 110)]).Result, StringComparison.Ordinal);
        Assert.StartsWith("ran as usual", RunComparison.Of(steady, [Run(9, 100.5)]).Result, StringComparison.Ordinal);
    }

    [Fact]
    public void Chance_alone_rarely_makes_a_verdict()
    {
        var random = new Random(5);
        double Any() => 100 + (4 * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble()));
        int wrong = 0;
        for (int i = 0; i < 400; i++)
        {
            GameSession[] before = [Run(1, Any()), Run(2, Any()), Run(3, Any())];
            GameSession[] after = [Run(4, Any()), Run(5, Any()), Run(6, Any())];
            wrong += RunComparison.Compare(Get("average"), before, after)!.Verdict == Verdict.NoRealDifference ? 0 : 1;
        }

        Assert.InRange(wrong, 4, 36); // Once in twenty times, so about 20 of 400.
    }

    [Fact]
    public void Numbers_that_are_neither_good_nor_bad_are_only_called_unusual()
    {
        GameSession[] usual = [Run(1, 100, 60), Run(2, 100, 61), Run(3, 100, 60)];
        ComparedMetric graphics = RunComparison.Compare(Get("graphics"), usual, [Run(9, 100, 98)])!;
        Assert.Equal((Verdict.Unknown, true, "Higher than normal"), (graphics.Verdict, graphics.IsUnusual, graphics.VerdictText));
        Assert.DoesNotContain(RunComparison.Comparable, m => m.Key is "stutters" or "longest" or "pauses"); // A longer session has more of them.
    }

    [Fact]
    public void Sessions_that_a_limit_held_back_do_not_stand_beside_free_ones()
    {
        GameSession[] free = [Run(1, 100), Run(2, 101), Run(3, 99)];
        GameSession held = Run(4, 60) with { Digest = Run(4, 60).Digest! with { Limit = LimitReport.Of(free[0]) with { HeldAt = 60 } } };
        RunComparison one = RunComparison.Of(free, [held]);
        Assert.Equal(Verdict.Unknown, one.Verdict);
        Assert.Contains("held by the display", one.Result, StringComparison.Ordinal);
        Assert.DoesNotContain(one.Deciding, d => d.Verdict is Verdict.Better or Verdict.Worse);
        RunComparison group = RunComparison.Of([.. free, held], [Run(5, 100), Run(6, 101)]);
        Assert.Equal((Verdict.NoRealDifference, 3), (group.Verdict, group.Deciding[0].BeforeCount));
        Assert.Contains(group.Cautions, c => c.StartsWith("1 session is left out", StringComparison.Ordinal));
        Assert.Contains("All sessions were held", RunComparison.Of([held, held, held], [held]).Cautions[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Changes_come_from_the_sessions_and_from_the_timeline()
    {
        GameSession[] sessions =
        [
            Run(1, 100, driver: "1.0", windows: "26100.1"), Run(2, 100, driver: "1.0", windows: "26100.1"), Run(3, 100, driver: null, windows: null),
            Run(4, 110, driver: "2.0", windows: "26100.1"), Run(5, 110, driver: "2.0", windows: "26100.9"), Run(6, 110, driver: "2.0", windows: "26100.9"),
        ];
        var timeline = new Timeline
        {
            From = Start,
            Now = Start.AddDays(30),
            Changes =
            [
                Changed(ChangeKind.Setting, "Game Mode changed", 3.5), Changed(ChangeKind.App, "Star Courier was updated", 4.5), Changed(ChangeKind.App, "Notes was updated", 4.6),
                Changed(ChangeKind.Driver, "After the last session", 20), Changed(ChangeKind.WindowsUpdate, "Virus definitions", 4.7) with { IsRoutine = true },
            ],
            Problems = [],
            Sources = [],
        };
        IReadOnlyList<GameChange> changes = GameHistory.Changes(sessions, timeline);
        Assert.Equal([GameChangeKind.Windows, GameChangeKind.Game, GameChangeKind.Driver, GameChangeKind.Setting], changes.Select(c => c.Kind));
        GameChange driver = changes.Single(c => c.Kind == GameChangeKind.Driver);
        Assert.Equal("Graphics driver 1.0 became 2.0", driver.Title);
        (IReadOnlyList<GameSession> before, IReadOnlyList<GameSession> after) = GameHistory.Around(driver, sessions);
        Assert.Equal([1, 2], before.Select(s => s.Id));
        Assert.Equal([4, 5, 6], after.Select(s => s.Id));
        Assert.Equal(3, GameHistory.SameTime(driver, changes, before, after).Count);
        Assert.Contains(GameHistory.Differences(before, after), d => d == new SetupDifference("Graphics driver", "2.0", "1.0"));
        Assert.Empty(GameHistory.Changes(sessions[..1], timeline));
        Assert.Equal([5, 4, 3, 2, 1], GameHistory.Usual(sessions[5], sessions).Select(s => s.Id));
    }

    [Fact]
    public void A_benchmark_takes_three_good_runs_on_each_side_and_survives_a_restart()
    {
        GameSession[] runs = [.. Enumerable.Range(1, 7).Select(i => Run(i, 100))];
        Benchmark now = Benchmark.Start("Courier.exe", "Star Courier", "new driver");
        Assert.Contains("runs are of", now.Refuse(runs[0] with { App = "Other.exe" }, []), StringComparison.Ordinal);
        Assert.Contains("no frame rate", now.Refuse(runs[0] with { Frames = null }, []), StringComparison.Ordinal);
        Assert.Contains("shorter than 30", now.Refuse(runs[0] with { CountedSeconds = 20 }, []), StringComparison.Ordinal);
        Assert.Contains("much longer", now.Refuse(runs[1] with { CountedSeconds = 300 }, [runs[0]]), StringComparison.Ordinal);
        Assert.Null(now.Refuse(runs[1], [runs[0]]));
        now = Benchmark.Read(now.Add(1).Add(2).Add(3).Write())!;
        Assert.Equal((BenchmarkStep.Change, 3), (now.Step, now.Before.Count));
        Assert.Equal(3, now.Add(4).Before.Count); // First the change.
        now = now with { IsChanged = true };
        Assert.Equal((BenchmarkStep.After, 1), (now.Step, now.Next));
        now = now.Add(4).Add(5);
        Assert.Equal([4L], now.WithoutLast().After);
        Assert.Equal(BenchmarkStep.Done, now.Add(6).Step);
        Assert.Null(Benchmark.Read("{}"));
        Assert.Null(Benchmark.Read("nonsense"));
    }

    [Fact]
    public void Different_games_stand_side_by_side_without_a_verdict()
    {
        SessionComparison both = SessionComparison.Of(Run(1, 100), Run(2, 200) with { App = "Other.exe", Game = "Other" }, []);
        Assert.Null(both.Refusal);
        Assert.Equal(Verdict.Unknown, both.Verdict);
        Assert.Empty(both.Measures);
        Assert.Contains(both.Numbers, n => n.Label == "Average");
        Assert.True(SessionComparison.IsSameGame(Run(1, 1), Run(2, 1) with { App = "Courier-DX11.exe" }));
    }

    private static ComparedMetric Average(IReadOnlyList<GameSession> usual, GameSession now) => RunComparison.Compare(Get("average"), usual, [now])!;

    private static Metric Get(string key) => SessionMetrics.Get(key);

    private static Change Changed(ChangeKind kind, string title, double day) => new() { Kind = kind, Title = title, When = ChangeTime.At(Start.AddDays(day)), Sources = [] };

    private static GameSession Run(int day, double rate, double graphics = 97, string? driver = "1.0", string? windows = "26100.1")
    {
        GameSession example = GamingTests.Example();
        GameSession session = example with
        {
            Id = day,
            App = "Courier.exe",
            Game = "Star Courier",
            StartedAt = Start.AddDays(day),
            Frames = example.Frames! with { AverageRate = rate, SlowestRate = rate * 0.7 },
            Timeline = [.. example.Timeline.Select(s => s with { Graphics = graphics })],
            Context = new SessionContext { DriverVersion = driver, Windows = windows },
        };
        return session.Reduced() with { StartedAt = session.StartedAt };
    }
}
