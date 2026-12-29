using SystemLens.Core.Gaming;
using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Tests;

/// <summary>What else happened at a stutter, from series in which that is known.</summary>
public class StutterReportTests
{
    private const int Length = 300;

    /// <summary>A hundred frames a second with a stutter of 80 ms in the middle of each given second.</summary>
    private static GameSession Session(int[] stutters, Func<int, LoadReading> load)
    {
        var frames = new List<Frame>();
        for (double at = 0; at < Length;)
        {
            frames.Add(new Frame(at, 7, 1, FrameSource.Dxgi, 0));
            at += stutters.Contains((int)at) && at % 1 is >= 0.5 and < 0.51 ? 0.08 : 0.01;
        }

        // A reading at the end of a second describes that second.
        return SessionBuilder.Build(new RawSession { App = "Game.exe", StartedAt = DateTimeOffset.UnixEpoch, Seconds = Length, Frames = frames, InFront = [new Stretch(0, Length)], Load = [.. Enumerable.Range(0, Length).Select(s => load(s) with { At = s + 1 })], VideoMemoryTotalBytes = 100 });
    }

    private static LoadReading Reading(OtherUse[]? others = null, double read = 1, double memory = 40, long video = 50, double processor = 4000, double graphics = 2000, Slowdown slowdown = Slowdown.None) => new()
    {
        At = 0,
        ProcessorPercent = 20,
        MemoryAvailableBytes = (long)memory,
        MemoryTotalBytes = 100,
        VideoMemoryUsedBytes = video,
        Others = others ?? [],
        Detail = new LoadDetail { DiskReadMegabytes = read, ProcessorMegahertz = processor, GraphicsMegahertz = graphics, Slowdown = slowdown },
    };

    private static readonly int[] Ten = [.. Enumerable.Range(1, 10).Select(i => i * 25)];

    private static Meanwhile Row(StutterReport report, string start) => report.Rows.Single(r => r.Name.StartsWith(start, StringComparison.Ordinal));

    [Fact]
    public void What_goes_along_with_stutters_stands_out_and_is_no_reason()
    {
        GameSession session = Session(Ten, s => Ten.Contains(s) ? Reading([new("Backup.exe", 22, 0, 180)], read: 150) : Reading(read: s % 50 == 3 ? 90 : 1));
        Assert.Equal(10, session.Stutters!.Count);
        StutterReport report = StutterReport.Of(session)!;
        Assert.Equal((10, 10, 0, true), (Row(report, "Backup was busy").At, Row(report, "Backup was busy").Known, Row(report, "Backup was busy").Rest, report.Rows[0].StandsOut));
        Assert.Equal((10, true), (Row(report, "Much was read").At, Row(report, "Much was read").StandsOut));
        Assert.InRange(Row(report, "Much was read").Rest!.Value, 0.015, 0.025);
        Assert.Equal((0, 10, 0, false), (Row(report, "The processor ran").At, Row(report, "The processor ran").Known, Row(report, "The processor ran").Rest, Row(report, "The processor ran").StandsOut));
        Assert.Contains("does not make it the reason", report.Headline, StringComparison.Ordinal);
        Assert.All(report.Notes, n => Assert.Equal("At the same time Backup was busy (22% of the processor, 180 MB a second read or written), 150 MB a second were read from a drive.", n));
        Assert.DoesNotContain(report.Notes.Append(report.Headline), t => t.Contains("because", StringComparison.OrdinalIgnoreCase) || t.Contains("caused", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Stutters_that_were_not_kept_do_not_pass_for_quiet_seconds()
    {
        GameSession session = Session(Ten, s => Ten.Contains(s) ? Reading(read: 150) : Reading());
        StutterReport report = StutterReport.Of(session with { Stutters = [.. session.Stutters!.Take(6)] })!;
        Assert.Equal((6, 6, null, false), (Row(report, "Much was read").At, Row(report, "Much was read").Known, Row(report, "Much was read").Rest, Row(report, "Much was read").StandsOut));
        Assert.StartsWith("This session had 10 stutters, and only the 6 longest are kept.", report.Headline, StringComparison.Ordinal);
        Assert.All(report.Notes, n => Assert.Contains("read from a drive", n)); // Each one still says what went on.
    }

    [Fact]
    public void Each_sign_is_seen_in_its_second_only()
    {
        GameSession session = Session(Ten, s => s switch
        {
            25 => Reading(memory: 3),
            50 => Reading(video: 99),
            75 => Reading(processor: 2500),
            100 => Reading(graphics: 900),
            125 => Reading(slowdown: Slowdown.Heat | Slowdown.Power),
            26 or 51 => Reading([new("Next.exe", 50, 0, 0)]),
            _ => Reading(slowdown: Slowdown.Power),
        });
        StutterReport report = StutterReport.Of(session)!;
        string[] expected = ["only 3% of memory was free", "the memory of the graphics card was full", "the processor ran at 2.500 MHz instead of about 4.000", "the graphics card ran at 900 MHz instead of about 2.000", "heat held the graphics card back"];
        Assert.Equal(expected.Select(e => $"At the same time {e}."), report.Notes.Take(5).Select(n => System.Text.RegularExpressions.Regex.Replace(n, @"(\d)[^\d\s](\d{3})", "$1.$2")));
        Assert.All(report.Notes.Skip(5), n => Assert.Equal("Nothing else stood out.", n));
        Assert.DoesNotContain(report.Rows, r => r.StandsOut); // Once in ten is no pattern.
        Assert.Empty(report.Names); // Busy a second later, so its name is not kept.
    }

    [Fact]
    public void What_goes_on_all_the_time_or_as_often_as_by_chance_does_not_stand_out()
    {
        GameSession session = Session(Ten, s => Reading(s % 3 == 0 ? [new("Chat.exe", 6, 0, 0), new("Video.exe", 12, 20, 0)] : [new("Video.exe", 12, 20, 0)]));
        StutterReport report = StutterReport.Of(session)!;
        Assert.Equal((10, 1, false), (Row(report, "Video").At, Row(report, "Video").Rest, Row(report, "Video").StandsOut));
        Assert.False(Row(report, "Chat").StandsOut);
        Assert.DoesNotContain(report.Notes, n => n.Contains("Video", StringComparison.Ordinal));
        Assert.StartsWith("Nothing that could be read", report.Headline, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_reading_is_unknown_and_never_nothing()
    {
        // Every second reading is missing at stutters, and the drives were never read.
        GameSession session = Session(Ten, s => Ten.Contains(s) && s % 50 == 0 ? new LoadReading { At = 0 } : Reading() with { Detail = new LoadDetail { ProcessorMegahertz = 4000 } });
        StutterReport report = StutterReport.Of(session)!;
        Assert.Equal((0, 0, null, "unknown", "unknown"), (Row(report, "Much").At, Row(report, "Much").Known, Row(report, "Much").Rest, Row(report, "Much").AtText, Row(report, "Much").RestText));
        Assert.Equal((5, "0 of 5"), (Row(report, "Memory").Known, Row(report, "Memory").AtText));
        Assert.Equal((5, "0 of 5", ""), (Row(report, "Another app").Known, Row(report, "Another app").AtText, Row(report, "Another app").RestText));
        Assert.Equal(["What else happened is unknown.", "Nothing else stood out in what could be read."], report.Notes.Distinct().Order(StringComparer.Ordinal).Reverse());

        StutterReport nothing = StutterReport.Of(Session(Ten, _ => new LoadReading { At = 0 }))!;
        Assert.All(nothing.Rows, r => Assert.Equal((0, "unknown", "unknown"), (r.Known, r.AtText, r.RestText)));
        Assert.StartsWith("What else happened is unknown", nothing.Headline, StringComparison.Ordinal);
        Assert.Null(StutterReport.Of(Session([], _ => Reading())));
    }

    [Fact]
    public void Chance_alone_hardly_ever_stands_out()
    {
        int wrong = 0;
        int looked = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            var random = new Random(seed);
            int[] stutters = [.. Enumerable.Range(1, Length - 2).Where(_ => random.NextDouble() < 0.08)];
            StutterReport report = StutterReport.Of(Session(stutters, _ => Reading(random.NextDouble() < 0.2 ? [new("Some.exe", 10, 0, 0)] : [], read: random.NextDouble() < 0.05 ? 100 : 0, graphics: random.NextDouble() < 0.02 ? 900 : 2000)))!;
            wrong += report.Rows.Count(r => r.StandsOut);
            looked += 3;
        }

        Assert.InRange(wrong / (double)looked, 0, 0.03);
    }

    [Fact]
    public void Only_names_of_apps_that_were_busy_at_a_stutter_are_kept_and_only_with_the_details()
    {
        GameSession session = Session(Ten, s => Reading(Ten.Contains(s) ? [new("Backup.exe", 22, 0, 0)] : [new("Private.exe", 30, 0, 0), new("Backup.exe", 22, 0, 0)]));
        OtherApp kept = Assert.Single(session.Others!);
        Assert.Equal(("Backup.exe", 10), (kept.Name, kept.Moments.Count));
        GameSession read = SessionData.Read(SessionData.Write(session))!;
        Assert.Equal(StutterReport.Of(session)!.Notes, StutterReport.Of(read)!.Notes);
        Assert.Null(read.Reduced().Others);
        Assert.Null(StutterReport.Of(read.Reduced()));

        // A session from before this was noted.
        StutterReport old = StutterReport.Of(session with { Others = null })!;
        Assert.Equal(("unknown", "unknown"), (Row(old, "Another app").AtText, Row(old, "Another app").RestText));
        Assert.Equal("0 of 10", Row(old, "Much").AtText);
        Assert.Contains("in what could be read", old.Notes[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Processes_of_one_app_count_together_and_the_game_does_not_count()
    {
        static ProcessReading Process(int id, string name, double processor, double io = 0, double graphics = 0) => new(id, 0, name, null, processor, 0, 0, io, graphics, 1, 1);
        IReadOnlyList<OtherUse> busy = OtherUse.Busy([Process(0, "Idle", 70), Process(1, "game.exe", 20), Process(2, "Web.exe", 3, graphics: 70), Process(3, "web.exe", 3, graphics: 60), Process(4, "Small.exe", 4.9), Process(5, "Copy.exe", 0.1, 40 << 20)], "Game.exe");
        Assert.Equal([new OtherUse("Web.exe", 6, 100, 0), new OtherUse("Copy.exe", 0.1, 0, 40)], busy);
    }
}
