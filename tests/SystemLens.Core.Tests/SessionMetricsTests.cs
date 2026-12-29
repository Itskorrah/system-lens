using System.Text;
using SystemLens.Core.Gaming;

namespace SystemLens.Core.Tests;

/// <summary>Figures that came with version 1.1, each from a made-up series with a known answer.</summary>
public class SessionMetricsTests
{
    private static GameSession Session(double seconds, Func<int, double, Frame> frame, Func<int, double> milliseconds, Func<int, LoadDetail?>? detail = null, SessionContext? context = null)
    {
        var frames = new List<Frame>();
        double at = 0;
        for (int i = 0; at < seconds; i++)
        {
            frames.Add(frame(i, at));
            at += milliseconds(i) / 1000;
        }

        return SessionBuilder.Build(new RawSession
        {
            App = "Game.exe",
            StartedAt = DateTimeOffset.UnixEpoch,
            Seconds = seconds,
            Frames = frames,
            InFront = [new Stretch(0, seconds)],
            Load = [.. Enumerable.Range(0, (int)seconds + 1).Select(s => new LoadReading { At = s, RefreshHertz = 100, AppGraphicsPercent = 50, Detail = detail?.Invoke(s) })],
            Context = context,
        });
    }

    private static Frame Plain(int index, double at) => new(at, 7, 1, FrameSource.Dxgi, 0);

    [Fact]
    public void Shares_of_the_slowest_frames_and_percentiles_are_exact()
    {
        // Of a thousand frames, one takes 40 ms, nine 30, forty 25 and the rest 10. Mixed so that no part of the session is special.
        static double Milliseconds(int i) => (i * 7 % 1000) switch { 0 => 40, < 10 => 30, < 50 => 25, _ => 10 };
        FrameSummary frames = Session(400, Plain, Milliseconds).Frames!;
        Assert.InRange(frames.Count, 30_000, 40_000);
        Assert.Equal(1000 / ((40 + (9 * 30) + (40 * 25)) / 50.0), frames.SlowestFiveRate!.Value, 0.2);
        Assert.Equal(1000 / 31.0, frames.SlowestRate!.Value, 0.2);
        Assert.Equal(1000 / 40.0, frames.SlowestTenthRate!.Value, 0.2);
        Assert.Equal((10, 10, 25, 30), (Math.Round(frames.Within90!.Value, 3), Math.Round(frames.MedianMilliseconds, 3), Math.Round(frames.Within99!.Value, 3), Math.Round(frames.Within999!.Value, 3)));
    }

    [Fact]
    public void The_smallest_shares_need_enough_frames()
    {
        FrameSummary frames = Session(60, Plain, _ => 10).Frames!;
        Assert.NotNull(frames.SlowestRate);
        Assert.Null(frames.SlowestTenthRate);
        Assert.Null(Session(3, Plain, _ => 20).Frames!.SlowestFiveRate);
    }

    [Fact]
    public void Time_under_a_rate_is_counted_in_seconds_and_a_held_rate_is_not_under_itself()
    {
        GameSession halves = Session(101.25, Plain, i => i < 5100 ? 10 : 20); // 51 seconds at 100, then 50.
        Assert.Equal(0.5, halves.TimeUnder(60)!.Value, 0.02);
        Assert.Equal(0, halves.TimeUnder(50));
        Assert.Equal(0, halves.TimeUnder(30));
        Assert.Equal(0.5, halves.TimeUnder(100)!.Value, 0.02);
        Assert.Equal(1, halves.TimeUnder(120));
    }

    [Fact]
    public void Each_stutter_and_pause_is_listed_with_its_time_length_and_what_it_cost()
    {
        GameSession session = Session(60, Plain, i => i switch { 1000 => 60, 3000 => 110, 4000 => 2500, _ => 10 });
        Assert.Equal([(10.0, 60.0, 10.0), (30.05, 110, 10)], session.Stutters!.Select(s => (s.At, s.Milliseconds, s.Usual)));
        Assert.Equal([(40.15, 2.5)], session.Pauses!.Select(p => (p.At, p.Seconds)));
        Assert.Equal(0.15, session.Frames!.StutterSeconds!.Value, 0.001);
        Assert.Equal(2.5, session.Frames.PauseSeconds!.Value, 0.001);
        Assert.Equal(110, session.Frames.LongestMilliseconds, 0.001);
    }

    [Fact]
    public void The_spread_holds_every_frame_in_its_class_and_no_pause()
    {
        GameSession session = Session(60, Plain, i => i == 2000 ? 3000 : i % 4 == 0 ? 16 : 8);
        Assert.Equal(session.Frames!.Count, session.Spread!.Sum());
        Assert.Equal(2, session.Spread!.Count(c => c > 0));
        Assert.InRange(session.Spread![FrameSpread.Class(16)] / (double)session.Frames.Count, 0.249, 0.251);
        Assert.All(new[] { 0.1, 0.5, 1, 8.3, 16.67, 999, 5000 }, ms => Assert.InRange(FrameSpread.Class(ms), 0, FrameSpread.Classes - 1));
        int at = FrameSpread.Class(16.67);
        Assert.True(FrameSpread.From(at) <= 16.67 && FrameSpread.From(at + 1) > 16.67);
    }

    [Fact]
    public void Steps_waiting_and_working_are_told_apart()
    {
        FrameSummary frames = Session(60, (_, at) => Plain(0, at) with { CallMilliseconds = 4 }, i => i % 2 == 0 ? 9 : 11).Frames!;
        Assert.Equal(2, frames.StepMilliseconds!.Value, 0.001);
        Assert.Equal((4, 6), (Math.Round(frames.WaitMilliseconds!.Value, 2), Math.Round(frames.WorkMilliseconds!.Value, 2)));
        Assert.Null(Session(60, Plain, _ => 10).Frames!.WaitMilliseconds);
    }

    [Fact]
    public void What_reached_the_screen_is_counted_only_when_it_is_known_for_nearly_all_frames()
    {
        // Twice as fast as the display: every second frame is replaced before it was seen.
        Frame Way(int i, double at) => Plain(i, at) with { Fate = i % 2 == 0 ? FrameFate.Shown : FrameFate.Dropped, Path = i % 4 == 0 ? ScreenPath.Direct : i % 2 == 0 ? ScreenPath.Composed : ScreenPath.Unknown, MayTear = true, DelayMilliseconds = i % 2 == 0 ? 12 : null };
        GameSession session = Session(60, Way, _ => 5);
        ScreenSummary screen = session.Frames!.Screen!;
        Assert.Equal((0.5, 100, 12, 0.5, 0.5), (Math.Round(screen.DroppedShare, 2), Math.Round(screen.ShownRate), Math.Round(screen.DelayMilliseconds!.Value, 3), Math.Round(screen.DirectShare, 2), Math.Round(screen.TearingShare, 2)));
        Assert.InRange(session.Timeline[30].Dropped!.Value, 99, 101);
        Assert.Equal(12, session.Timeline[30].ScreenDelay!.Value, 0.001);

        Assert.Null(Session(60, (i, at) => i % 5 == 0 ? Plain(i, at) : Way(i, at), _ => 5).Frames!.Screen);
        Assert.Null(Session(60, Plain, _ => 5).Timeline[30].Dropped);
    }

    [Fact]
    public void Every_metric_is_unknown_without_a_reading_and_never_zero()
    {
        GameSession empty = SessionBuilder.Build(new RawSession { App = "Game.exe", StartedAt = DateTimeOffset.UnixEpoch, Seconds = 60, FramesProblem = "No right.", InFront = [new Stretch(0, 60)], Load = [.. Enumerable.Range(0, 60).Select(s => new LoadReading { At = s, Detail = new LoadDetail() })] });
        Assert.All(SessionMetrics.All, m => Assert.True(m.Value(empty) is null, m.Key));
        Assert.All(SessionReport.Of(empty, 120).Where(g => g.Kind != MetricGroup.Setup), g => Assert.Equal((0, "unknown", true), (g.Lines.Count, g.Summary, g.Unknown!.StartsWith("Unknown.", StringComparison.Ordinal))));
        Assert.Equal(SessionMetrics.All.Count, SessionMetrics.All.Select(m => m.Key).Distinct().Count());
        Assert.Equal(Enum.GetValues<MetricGroup>(), SessionReport.Of(empty, 120).Select(g => g.Kind));
    }

    [Fact]
    public void Readings_become_averages_extremes_and_shares_of_time()
    {
        GameSession session = Session(61, Plain, _ => 10, s => new LoadDetail { Temperature = s < 30 ? 60 : 70, GraphicsMegahertz = s < 30 ? 2500 : 2000, Slowdown = s < 45 ? Slowdown.Power : Slowdown.Power | Slowdown.Heat, FanRpm = 0, BusyCores = s % 2 });
        string Text(string key) => SessionMetrics.Get(key).Text(session)!;
        Assert.Matches("^65 °C, at most 70 °C$", Text("temperature"));
        Assert.Matches("at least 2.000 MHz$", Text("graphicsclock")); // The sign between the thousands depends on the language.
        Assert.Equal("100%", Text("slowpower"));
        Assert.InRange(SessionMetrics.Get("slowheat").Value(session)!.Value, 24, 28);
        Assert.Equal("0%", Text("slowother")); // It was read, and there was nothing.
        Assert.StartsWith("standing still", Text("fan"));
        Assert.InRange(SessionMetrics.Get("fullcores").Value(session)!.Value, 48, 52);
        Assert.Equal(5, SessionMetrics.Get("graphicstime").Value(session)!.Value, 0.01);
        ReportGroup graphics = SessionReport.Of(session, 120).Single(g => g.Kind == MetricGroup.Graphics);
        Assert.Contains("hottest place", graphics.Unknown);
        Assert.DoesNotContain(graphics.Lines, l => l.Label == "Power");
    }

    [Fact]
    public void All_of_it_is_kept_in_the_history_file()
    {
        var context = new SessionContext { WindowWidth = 1920, WindowHeight = 1080, Hdr = false, PowerMode = PowerMode.BestPerformance, OnMains = true, Cores = [12, 30], Threads = [80.4] };
        GameSession session = Session(60, (i, at) => Plain(i, at) with { Fate = FrameFate.Shown, Path = ScreenPath.Direct, DelayMilliseconds = 8.04 }, i => i == 900 ? 80 : 10, _ => new LoadDetail { Temperature = 61.4, DiskReadMegabytes = 1.26, Slowdown = Slowdown.None }, context);
        GameSession back = SessionData.Read(SessionData.Write(session))!;
        Assert.Equal(session.Frames, back.Frames);
        Assert.Equal(session.Stutters!, back.Stutters!);
        Assert.Equal(session.Spread!, back.Spread!);
        Assert.Empty(back.Pauses!);
        Assert.Equal(new LoadDetail { Temperature = 61, DiskReadMegabytes = 1.3, Slowdown = Slowdown.None }, back.Timeline[20].Detail);
        Assert.Equal((0, 8), (back.Timeline[20].Dropped, back.Timeline[20].ScreenDelay));
        Assert.Equal((1920, false, PowerMode.BestPerformance, true, 2), (back.Context!.WindowWidth, back.Context.Hdr, back.Context.PowerMode, back.Context.OnMains, back.Context.Cores!.Count));
        Assert.Null(back.Context.GameMode);
    }

    [Fact]
    public void A_session_from_version_1_0_still_opens_and_what_it_lacks_is_unknown()
    {
        // The way version 1.0 wrote it, with a made-up app.
        const string old = """{"Id":0,"App":"Game.exe","Name":"Before","StartedAt":"2026-12-01T20:00:00+00:00","Seconds":4,"CountedSeconds":2.75,"Frames":{"Count":275,"AverageRate":100,"MedianMilliseconds":10,"LongestMilliseconds":40,"Stutters":1,"Pauses":0,"LongestPauseSeconds":0,"Source":0,"SyncedShare":0,"InPairs":false,"OtherSurfaces":0},"LostRecords":0,"Timeline":[{"Second":0,"Counts":false,"Frames":0},{"Second":1,"Counts":true,"Frames":100,"AverageMilliseconds":10,"LongestMilliseconds":12,"Graphics":97,"RefreshHertz":144},{"Second":2,"Counts":true,"Frames":100,"AverageMilliseconds":10,"LongestMilliseconds":40,"Graphics":98,"RefreshHertz":144},{"Second":3,"Counts":false,"Frames":75}]}""";
        using var bytes = new MemoryStream();
        using (var brotli = new System.IO.Compression.BrotliStream(bytes, System.IO.Compression.CompressionLevel.Fastest))
        {
            brotli.Write(Encoding.UTF8.GetBytes(old));
        }

        GameSession session = SessionData.Read(bytes.ToArray())!;
        Assert.Equal((100, 1), (session.Frames!.AverageRate, session.Frames.Stutters));
        Assert.Null(session.Stutters);
        Assert.Null(session.Context);
        Assert.Equal(1, session.TimeUnder(144));
        IReadOnlyList<ReportGroup> groups = SessionReport.Of(session, 120);
        Assert.Contains(groups.Single(g => g.Kind == MetricGroup.Frames).Lines, l => l.Label == "Time under 60" && l.Value == "0%");
        Assert.Contains(SessionReport.OldSession, groups.Single(g => g.Kind == MetricGroup.Screen).Unknown);
        Assert.Contains(SessionReport.OldSession, groups.Single(g => g.Kind == MetricGroup.Graphics).Unknown);
        Assert.Contains(SessionReport.OldSession, groups.Single(g => g.Kind == MetricGroup.Setup).Unknown);
    }
}
