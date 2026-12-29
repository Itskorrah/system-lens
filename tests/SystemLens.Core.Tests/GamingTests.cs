using SystemLens.Core.Changes;
using SystemLens.Core.Gaming;
using SystemLens.Core.History;

namespace SystemLens.Core.Tests;

/// <summary>Made-up series with a known answer. Each one is a way in which games really behave.</summary>
public class GamingTests
{
    private const double Warmup = 1; // The first second after an app comes to the front does not count.

    private static LoadReading Load(double at, double graphics = 60, double thread = 55, int hertz = 144) => new()
    {
        At = at,
        GraphicsPercent = graphics,
        AppGraphicsPercent = graphics,
        ProcessorPercent = 25,
        BusiestThreadPercent = thread,
        MemoryAvailableBytes = 16L << 30,
        MemoryTotalBytes = 32L << 30,
        PagesReadPerSecond = 0,
        VideoMemoryUsedBytes = 6L << 30,
        RefreshHertz = hertz,
    };

    /// <summary>Frames one after another, with the time each one takes in milliseconds.</summary>
    private static List<Frame> Frames(double seconds, Func<int, double, double> milliseconds, ulong surface = 1, byte sync = 0, double from = 0, FrameSource source = FrameSource.Dxgi, int process = 7)
    {
        var frames = new List<Frame>();
        double at = from;
        for (int i = 0; at < from + seconds; i++)
        {
            frames.Add(new Frame(at, process, surface, source, source == FrameSource.Dxgi ? sync : null));
            at += milliseconds(i, at) / 1000;
        }

        return frames;
    }

    private static GameSession Session(IEnumerable<Frame> frames, double seconds, Func<double, LoadReading>? load = null, Stretch[]? inFront = null, string name = "", DateTimeOffset? at = null, long id = 0) =>
        SessionBuilder.Build(new RawSession
        {
            App = "Game.exe",
            StartedAt = at ?? DateTimeOffset.UnixEpoch,
            Seconds = seconds,
            Frames = [.. frames.OrderBy(f => f.At)],
            InFront = inFront ?? [new Stretch(0, seconds)],
            Load = [.. Enumerable.Range(0, (int)seconds + 1).Select(s => (load ?? (t => Load(t)))(s))],
            VideoMemoryTotalBytes = 12L << 30,
        }) with
        { Name = name, Id = id };

    /// <summary>A minute with every reading, for other tests.</summary>
    internal static GameSession Example() => Session(Frames(60, Uneven(8, 16)), 60, t => Load(t, graphics: 98, thread: 40 + (t / 3)));

    private static Func<int, double, double> Uneven(double low, double high, int seed = 1)
    {
        var random = new Random(seed);
        return (_, _) => low + (random.NextDouble() * (high - low));
    }

    [Fact]
    public void A_steady_rate_is_counted_exactly()
    {
        GameSession session = Session(Frames(61.25, (_, _) => 10), 61.25);
        Assert.Equal(100, session.Frames!.AverageRate, 0.01);
        Assert.Equal(100, session.Frames.SlowestRate!.Value, 0.01);
        Assert.Equal(60, session.CountedSeconds, 0.01);
        Assert.InRange(session.Frames.Count, 5998, 6001);
        Assert.Equal((0, 0, false), (session.Frames.Stutters, session.Frames.Pauses, session.Frames.InPairs));
        Assert.Equal(0, session.Frames.AverageError!.Value, 1e-6);
        Assert.All(session.Timeline.Where(s => s.Counts), s => Assert.Equal(100, s.Rate!.Value, 0.01));
    }

    [Fact]
    public void The_average_is_frames_by_time_and_not_the_average_of_rates()
    {
        // Half of the time at 200, half at 50. The average of the rates of single frames would say 170.
        GameSession session = Session(Frames(41.25, (_, at) => at < 21 ? 5 : 20), 41.25);
        Assert.Equal(125, session.Frames!.AverageRate, 1);
        Assert.Equal(50, session.Frames.SlowestRate!.Value, 0.5);
    }

    [Fact]
    public void An_uneven_rate_is_not_stutter()
    {
        GameSession session = Session(Frames(60, Uneven(8, 16)), 60);
        Assert.InRange(session.Frames!.AverageRate, 83, 84);
        Assert.InRange(session.Frames.SlowestRate!.Value, 62, 63.5);
        Assert.Equal((0, false), (session.Frames.Stutters, session.Frames.InPairs));
        Assert.InRange(session.Frames.AverageError!.Value, 0.0001, 0.01);
    }

    [Fact]
    public void Frames_that_stick_out_are_stutter_at_any_rate()
    {
        // At 60, a frame that misses one screen refresh already shows.
        Assert.Equal(5, Session(Frames(60, (i, _) => i % 600 == 599 ? 33.3 : 16.67), 60).Frames!.Stutters);
        GameSession fast = Session(Frames(60, (i, _) => i % 2000 == 1999 ? 25 : 4), 60);
        Assert.Equal(7, fast.Frames!.Stutters);
        Assert.Equal(25, fast.Frames.LongestMilliseconds, 0.01);
        Assert.Equal(7 * 60 / fast.CountedSeconds, fast.StuttersPerMinute!.Value, 0.001);

        // At 240, one frame of 8 milliseconds is not something to see.
        Assert.Equal(0, Session(Frames(60, (i, _) => i % 2000 == 1999 ? 8 : 4), 60).Frames!.Stutters);
    }

    [Fact]
    public void A_slower_scene_is_not_stutter()
    {
        GameSession session = Session(Frames(60, (_, at) => at < 30 ? 7 : 20), 60);
        Assert.InRange(session.Frames!.Stutters, 0, 4); // Only the change itself may show.
    }

    [Fact]
    public void A_pause_is_counted_apart_and_does_not_lower_the_rate()
    {
        GameSession session = Session(Frames(60, (i, _) => i == 2000 ? 3500 : 10), 60);
        Assert.Equal(100, session.Frames!.AverageRate, 0.01);
        Assert.Equal((1, 0), (session.Frames.Pauses, session.Frames.Stutters));
        Assert.Equal(3.5, session.Frames.LongestPauseSeconds, 0.001);
        Assert.Contains(session.Timeline, s => s.Counts && s.Frames == 0 && s.Rate is null);
    }

    [Fact]
    public void Time_in_which_another_app_is_in_front_does_not_count()
    {
        // Many games drop to a few frames when they lose the focus, and need a moment when they get it back.
        GameSession session = Session(Frames(90, (_, at) => at is > 30 and < 50.5 ? 100 : 10), 90, inFront: [new Stretch(0, 30), new Stretch(50, 90)]);
        Assert.Equal(100, session.Frames!.AverageRate, 0.01);
        Assert.Equal((30 - Warmup - 0.25) + (40 - Warmup - 0.25), session.CountedSeconds, 0.001);
        Assert.Equal((0, 0), (session.Frames.Pauses, session.Frames.Stutters));
        Assert.DoesNotContain(session.Timeline, s => s.Counts && s.Second is >= 30 and < 51);
    }

    [Fact]
    public void An_app_that_was_never_in_front_or_drew_nothing_has_no_rate_and_says_why()
    {
        GameSession behind = Session(Frames(60, (_, _) => 10), 60, inFront: []);
        Assert.Null(behind.Frames);
        Assert.Contains("not in front", behind.FramesProblem);
        GameSession silent = Session([], 60);
        Assert.Null(silent.Frames);
        Assert.Contains("saw no frames", silent.FramesProblem);
        Assert.Null(silent.StuttersPerMinute);
        Assert.All(silent.Timeline, s => Assert.Null(s.Rate));
    }

    [Fact]
    public void Several_windows_at_once_are_never_mixed()
    {
        List<Frame> game = Frames(60, (_, _) => 10);
        GameSession session = Session([.. game, .. Frames(60, (_, _) => 16.7, surface: 2), .. Frames(60, (_, _) => 500, surface: 3)], 60);
        Assert.Equal(100, session.Frames!.AverageRate, 0.01);
        Assert.Equal(1, session.Frames.OtherSurfaces); // The one with a frame every half second is too small to mention.
    }

    [Fact]
    public void A_new_surface_after_a_change_of_resolution_continues_the_session()
    {
        GameSession session = Session([.. Frames(30, (_, _) => 10), .. Frames(30, (_, _) => 20, surface: 2, from: 30.4)], 61);
        Assert.InRange(session.Frames!.AverageRate, 74, 75); // 2,900 frames in 29 seconds, then 1,500 in 30.
        Assert.Equal((0, 0), (session.Frames.OtherSurfaces, session.Frames.Stutters));
    }

    [Fact]
    public void The_graphics_kernel_counts_only_for_apps_that_do_not_use_DirectX()
    {
        List<Frame> kernel = Frames(60, (_, _) => 5, surface: 99, source: FrameSource.GraphicsKernel);
        Assert.Equal((200, FrameSource.GraphicsKernel), Rate(Session(kernel, 60)));
        Assert.Equal((100, FrameSource.Dxgi), Rate(Session([.. Frames(60, (_, _) => 10), .. kernel], 60)));

        // A small DirectX window of a game that draws with something else.
        Assert.Equal((200, FrameSource.GraphicsKernel), Rate(Session([.. Frames(60, (_, _) => 100), .. kernel], 60)));
        static (int, FrameSource) Rate(GameSession s) => ((int)Math.Round(s.Frames!.AverageRate), s.Frames.Source);
    }

    [Fact]
    public void Frame_generation_is_recognised_when_frames_come_in_pairs_and_is_not_stutter()
    {
        GameSession session = Session(Frames(60, (i, _) => i % 2 == 0 ? 3 : 14), 60);
        Assert.True(session.Frames!.InPairs);
        Assert.Equal(0, session.Frames.Stutters);
        Assert.False(Session(Frames(60, Uneven(3, 14)), 60).Frames!.InPairs);
    }

    [Fact]
    public void Too_few_frames_give_no_slowest_one_percent()
    {
        GameSession session = Session(Frames(12, (_, _) => 20), 12);
        Assert.Null(session.Frames!.SlowestRate);
        Assert.Null(session.Frames.SlowestError);
        Assert.Equal(50, session.Frames.AverageRate, 0.01);
    }

    [Fact]
    public void A_full_graphics_card_is_the_limit_also_when_the_rate_is_steady()
    {
        LimitReport report = LimitReport.Of(Session(Frames(60, Uneven(8, 16)), 60, t => Load(t, graphics: 98)));
        Assert.Equal((Limit.Graphics, Sureness.Likely), (report.Limit, report.Sureness));
        Assert.Equal(Limit.Graphics, LimitReport.Of(Session(Frames(60, (_, _) => 16.67), 60, t => Load(t, graphics: 98))).Limit);
    }

    [Fact]
    public void A_full_thread_points_to_the_processor()
    {
        LimitReport report = LimitReport.Of(Session(Frames(60, Changing(9, 14)), 60, t => Load(t, graphics: 55, thread: 98)));
        Assert.Equal((Limit.Processor, Sureness.Likely), (report.Limit, report.Sureness));
        Assert.Null(report.HeldAt);
    }

    [Fact]
    public void A_frame_rate_limit_shows_as_a_rate_that_is_never_passed()
    {
        // The limiter keeps a thread busy while it waits, as many do. A few heavy scenes fall below the limit.
        LimitReport report = LimitReport.Of(Session(Frames(60, (_, at) => at % 20 < 3 ? 14 : 11.11), 60, t => Load(t, thread: 97)));
        Assert.Equal((Limit.FrameRateLimit, Sureness.Likely), (report.Limit, report.Sureness));
        Assert.Equal(90, report.HeldAt!.Value, 0.5);
        Assert.Contains("90", report.Title);
    }

    [Fact]
    public void A_steady_rate_that_is_no_usual_limit_is_not_called_one_when_a_thread_is_full()
    {
        // Standing still in a game that the processor limits looks just as steady.
        Assert.Equal(Limit.Processor, LimitReport.Of(Session(Frames(60, (_, _) => 1000 / 107.0), 60, t => Load(t, thread: 98))).Limit);
        LimitReport unusual = LimitReport.Of(Session(Frames(60, (_, _) => 1000 / 107.0), 60));
        Assert.Equal((Limit.FrameRateLimit, Sureness.Possible), (unusual.Limit, unusual.Sureness));
    }

    [Theory]
    [InlineData(60, 60, 1)]
    [InlineData(60, 60, 0)]
    [InlineData(30, 60, 1)]
    [InlineData(72, 144, 1)]
    public void The_display_is_the_limit_when_the_rate_follows_it(double rate, int hertz, byte sync)
    {
        LimitReport report = LimitReport.Of(Session(Frames(60, (_, _) => 1000 / rate, sync: sync), 60, t => Load(t, hertz: hertz)));
        Assert.Equal((Limit.Display, "ms-settings:display-advanced"), (report.Limit, report.Action?.Destination));
        Assert.Equal(sync == 1, report.Evidence[0].Contains("vertical sync"));
    }

    [Fact]
    public void With_a_variable_refresh_rate_a_limit_just_below_the_display_is_a_limit_and_a_moving_rate_is_none()
    {
        LimitReport held = LimitReport.Of(Session(Frames(60, (_, _) => 1000 / 138.0), 60));
        Assert.Equal((Limit.FrameRateLimit, Sureness.Likely), (held.Limit, held.Sureness));
        Assert.Contains("variable refresh rate", held.Evidence[0]);
        LimitReport free = LimitReport.Of(Session(Frames(60, Changing(8, 14)), 60));
        Assert.Equal((Limit.Unknown, Sureness.NotClear), (free.Limit, free.Sureness));
        Assert.Contains("does not show", free.Title);
    }

    [Fact]
    public void Memory_is_named_only_when_windows_fetches_data_again()
    {
        LoadReading Tight(double at, double pages) => Load(at) with { MemoryAvailableBytes = 1L << 30, PagesReadPerSecond = pages };
        Assert.Equal((Limit.Memory, Sureness.Possible), (LimitReport.Of(Session(Frames(60, Changing(9, 14)), 60, t => Tight(t, 900))) is var r ? r.Limit : default, r.Sureness));
        Assert.Equal(Limit.Unknown, LimitReport.Of(Session(Frames(60, Changing(9, 14)), 60, t => Tight(t, 0))).Limit);
    }

    [Fact]
    public void A_session_that_changes_its_limit_says_so()
    {
        LimitReport report = LimitReport.Of(Session(Frames(80, Changing(9, 14)), 80, t => t < 50 ? Load(t, graphics: 99) : Load(t, thread: 99)));
        Assert.Equal((Limit.Graphics, Sureness.Possible), (report.Limit, report.Sureness));
        Assert.Contains(report.Evidence, e => e.Contains("rather the processor"));
    }

    [Fact]
    public void Without_frames_or_readings_nothing_is_made_up()
    {
        var raw = new RawSession { App = "Game.exe", StartedAt = DateTimeOffset.UnixEpoch, Seconds = 60, FramesProblem = "No right.", InFront = [new Stretch(0, 60)], Load = [.. Enumerable.Range(0, 60).Select(t => Load(t, graphics: 99))] };
        GameSession session = SessionBuilder.Build(raw);
        Assert.Equal((null, "No right."), (session.Frames, session.FramesProblem));
        LimitReport report = LimitReport.Of(session);
        Assert.Equal((Limit.Graphics, Sureness.Possible), (report.Limit, report.Sureness));
        Assert.Contains(report.Evidence, e => e.StartsWith("Without frame rates", StringComparison.Ordinal));
        GameSession blind = SessionBuilder.Build(raw with { Load = [] });
        Assert.Equal(Limit.Unknown, LimitReport.Of(blind).Limit);
        Assert.Null(blind.Average(s => s.Graphics));
        Assert.Null(blind.RefreshHertz);
    }

    [Fact]
    public void A_difference_within_the_normal_variation_is_never_called_better()
    {
        GameSession before = Session(Frames(60, Uneven(8, 16, 1)), 60, id: 1);
        GameSession after = Session(Frames(60, Uneven(7.8, 15.7, 2)), 60, id: 2);
        SessionComparison result = SessionComparison.Of(before, after, [before, after]);
        Assert.Equal(Verdict.NoRealDifference, result.Verdict);
        Assert.StartsWith("No real difference", result.Headline);
        Assert.All(result.Measures, m => Assert.Equal(Verdict.NoRealDifference, m.Verdict));
    }

    [Fact]
    public void A_clear_difference_counts_in_both_directions()
    {
        GameSession slow = Session(Frames(60, Uneven(8, 16, 1)), 60, id: 1);
        GameSession fast = Session(Frames(60, Uneven(6, 12, 2)), 60, id: 2);
        SessionComparison better = SessionComparison.Of(slow, fast, []);
        Assert.Equal(Verdict.Better, better.Verdict);
        Assert.Equal("+33%", better.Measures[0].Difference);
        Assert.Equal(Verdict.Worse, SessionComparison.Of(fast, slow, []).Verdict);
        Assert.Contains(better.Cautions, c => c.Contains("cannot see which scene"));
    }

    [Fact]
    public void Repeated_runs_that_differ_a_lot_raise_what_counts_as_normal()
    {
        GameSession Run(double ms, string name, long id) => Session(Frames(60, (_, _) => ms), 60, name: name, id: id);
        GameSession before = Run(10, "Old driver", 1);
        GameSession after = Run(9.2, "New driver", 2);
        Assert.Equal(Verdict.Better, SessionComparison.Of(before, after, [before, after]).Verdict);
        SessionComparison known = SessionComparison.Of(before, after, [before, after, Run(9.4, "old driver", 3)]);
        Assert.Equal(Verdict.NoRealDifference, known.Verdict);
        Assert.Contains("your runs with the same name", known.Basis);
    }

    [Fact]
    public void A_session_that_wanders_by_itself_raises_what_counts_as_normal()
    {
        // Long slow and fast parts. Where such a recording starts and ends decides its average.
        GameSession Wandering(double shift, long id) => Session(Frames(60, (_, at) => (at + shift) % 30 < 15 ? 8 : 16), 60, id: id);
        SessionComparison result = SessionComparison.Of(Wandering(0, 1), Wandering(4, 2), []);
        Assert.NotEqual("± 3%", result.Measures[0].Normal);
        Assert.Equal(Verdict.NoRealDifference, result.Measures[0].Verdict);
    }

    [Fact]
    public void Without_frames_the_check_points_to_the_counter_of_the_game()
    {
        GameSession seen = Session(Frames(60, Changing(9, 14)), 60, t => Load(t, graphics: 98));
        LimitReport unseen = LimitReport.Of(seen with { Frames = null });

        Assert.Equal((Limit.Graphics, Sureness.Possible), (unseen.Limit, unseen.Sureness));
        Assert.StartsWith("Use the frame rate counter of the game itself", unseen.HowToCheck);
        Assert.DoesNotContain("counter", LimitReport.Of(seen).HowToCheck);
    }

    [Fact]
    public void Sessions_that_cannot_be_compared_are_refused_with_the_reason()
    {
        GameSession good = Session(Frames(60, (_, _) => 10), 60, id: 1);
        void Refused(GameSession other, string reason)
        {
            SessionComparison result = SessionComparison.Of(good, other, []);
            Assert.Equal(Verdict.Unknown, result.Verdict);
            Assert.Contains(reason, result.Refusal);
            Assert.Empty(result.Measures);
        }

        Refused(good, "two different");
        Refused(good with { Id = 2, Frames = null }, "no frame rate");
        Refused(good with { Id = 2, LostRecords = 3 }, "went missing");
        Refused(Session(Frames(20, (_, _) => 10), 20, id: 2), "too short");
    }

    [Fact]
    public void Frame_generation_in_only_one_session_is_not_an_improvement()
    {
        SessionComparison result = SessionComparison.Of(Session(Frames(60, (_, _) => 17), 60, id: 1), Session(Frames(60, (i, _) => i % 2 == 0 ? 3 : 14), 60, id: 2), []);
        Assert.Equal(Verdict.Unknown, result.Verdict);
        Assert.Contains("cannot be compared fairly", result.Headline);
        Assert.Contains(result.Cautions, c => c.Contains("frame generation"));
    }

    [Fact]
    public void A_limit_in_both_sessions_is_pointed_out()
    {
        GameSession Held(long id) => Session(Frames(60, (_, _) => 1000 / 60.0), 60, id: id);
        SessionComparison result = SessionComparison.Of(Held(1), Held(2), []);
        Assert.Equal(Verdict.NoRealDifference, result.Verdict);
        Assert.Contains(result.Cautions, c => c.Contains("could not show"));
    }

    [Fact]
    public void Only_changes_between_the_sessions_that_can_matter_are_shown()
    {
        DateTimeOffset now = DateTimeOffset.UnixEpoch.AddDays(100);
        Change Change(ChangeKind kind, string title, int day, bool routine = false) => new() { Kind = kind, Title = title, When = ChangeTime.At(now.AddDays(day)), Sources = [], IsRoutine = routine };
        var timeline = new Timeline
        {
            From = now.AddDays(-30),
            Now = now,
            Problems = [],
            Sources = [],
            Changes =
            [
                Change(ChangeKind.Driver, "Graphics driver", -3), Change(ChangeKind.App, "Star Courier updated", -4), Change(ChangeKind.App, "Mail updated", -4),
                Change(ChangeKind.WindowsUpdate, "Definitions", -4, routine: true), Change(ChangeKind.Driver, "Older driver", -9), Change(ChangeKind.Driver, "Newer driver", -1),
            ],
        };
        GameSession At(int day) => Session([], 5, at: now.AddDays(day)) with { App = "StarCourier.exe" };
        (IReadOnlyList<Change> shown, int others) = SessionComparison.Between(At(-6), At(-2), timeline);
        Assert.Equal(["Graphics driver", "Star Courier updated"], shown.Select(c => c.Title));
        Assert.Equal(1, others);
        Assert.Equal(shown, SessionComparison.Between(At(-2), At(-6), timeline).Shown);
    }

    [Fact]
    public void Sessions_are_kept_small_and_come_back_as_they_were()
    {
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        try
        {
            using var store = new HistoryStore(Path.Combine(folder, "h.db"));
            var random = new Random(3);
            GameSession hour = Session(Frames(1800, Uneven(5, 9)), 1800, t => Load(t, 90 + (random.NextDouble() * 10), 60 + (random.NextDouble() * 20)));
            Assert.True(SessionData.Write(hour).Length < 60_000, "30 minutes take " + SessionData.Write(hour).Length);
            GameSession saved = store.AddSession(hour with { Name = "First" });
            Assert.Empty(Assert.Single(store.Sessions()).Timeline); // Lists do without the seconds.
            GameSession read = store.Session(saved.Id)!;
            Assert.Equal((saved.Id, "First", hour.Frames), (read.Id, read.Name, read.Frames));
            Assert.Equal(hour.Timeline.Count, read.Timeline.Count);
            Assert.Equal(LimitReport.Of(hour).Title, LimitReport.Of(read).Title);
            store.RenameSession(read.Id, "Second");
            Assert.Equal("Second", store.Sessions()[0].Name);

            GameSession small = Session(Frames(10, (_, _) => 10), 10);
            for (int i = 1; i <= 150; i++)
            {
                store.AddSession(small with { StartedAt = DateTimeOffset.UnixEpoch.AddDays(i) });
            }

            Assert.Equal(151, store.Sessions().Count); // None makes room for another.
            store.RemoveSession(saved.Id);
            Assert.Equal(150, store.Sessions().Count);
            store.ClearSessions();
            Assert.Empty(store.Sessions());
            Assert.Equal(saved.Id + 151, store.AddSession(small).Id); // The number of an erased session never means another one.
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>A rate that wanders from second to second, so that no steady limit shows.</summary>
    private static Func<int, double, double> Changing(double low, double high) => (_, at) => low + ((high - low) * (0.5 + (0.5 * Math.Sin(at * 0.9))));
}
