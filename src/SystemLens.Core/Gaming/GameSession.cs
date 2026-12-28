namespace SystemLens.Core.Gaming;

/// <summary>What the frames of a session show. Pauses are counted but are not part of the other numbers.</summary>
public sealed record FrameSummary
{
    public required int Count { get; init; }
    public required double AverageRate { get; init; }

    /// <summary>The rate at which the slowest 1% of all frames came. Null when there are too few frames for it.</summary>
    public double? SlowestRate { get; init; }
    public required double MedianMilliseconds { get; init; }
    public required double LongestMilliseconds { get; init; }

    /// <summary>Frames that took far longer than those around them.</summary>
    public required int Stutters { get; init; }

    /// <summary>Gaps of a second or longer, such as a loading screen.</summary>
    public required int Pauses { get; init; }
    public double LongestPauseSeconds { get; init; }

    /// <summary>How far the average could move by chance within this one session, as a share of it. Null when it is too short to tell.</summary>
    public double? AverageError { get; init; }
    public double? SlowestError { get; init; }

    public required FrameSource Source { get; init; }

    /// <summary>Share of frames for which the app asked to wait for the screen. Null when that is not reported.</summary>
    public double? SyncedShare { get; init; }

    /// <summary>Short and long gaps took turns, as with frame generation.</summary>
    public bool InPairs { get; init; }

    /// <summary>Other surfaces of the same app that got frames at the same time. They are left out.</summary>
    public int OtherSurfaces { get; init; }
}

/// <summary>One second of a session. Null means that there was no reading.</summary>
/// <param name="Counts">The app was in front for all of it.</param>
/// <param name="Frames">Frames that ended in this second.</param>
public sealed record SessionSecond(int Second, bool Counts, int Frames, double? AverageMilliseconds, double? LongestMilliseconds)
{
    public double? Graphics { get; init; }
    public double? AppGraphics { get; init; }
    public double? Processor { get; init; }
    public double? BusiestThread { get; init; }
    public double? MemoryAvailablePercent { get; init; }
    public double? PagesRead { get; init; }
    public double? VideoMemoryPercent { get; init; }
    public int? RefreshHertz { get; init; }

    public double? Rate => AverageMilliseconds is > 0 and var ms ? 1000 / ms : null;
}

/// <summary>A finished recording, reduced to what is worth keeping. Single frames are not part of it.</summary>
public sealed record GameSession
{
    public long Id { get; init; }
    public required string App { get; init; }

    /// <summary>Given by the user. Runs of the same setup share a name.</summary>
    public string Name { get; init; } = "";
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>From start to stop.</summary>
    public required double Seconds { get; init; }

    /// <summary>The part of it that counts, in which the app was in front.</summary>
    public required double CountedSeconds { get; init; }

    /// <summary>Null when no frame rate can be given. FramesProblem then says why.</summary>
    public FrameSummary? Frames { get; init; }
    public string? FramesProblem { get; init; }
    public long LostRecords { get; init; }
    public required IReadOnlyList<SessionSecond> Timeline { get; init; }

    public double? StuttersPerMinute => Frames is { } frames && CountedSeconds > 0 ? frames.Stutters * 60 / CountedSeconds : null;

    /// <summary>The refresh rate of the display during most of the time that counts.</summary>
    public int? RefreshHertz => Timeline.Where(s => s.Counts && s.RefreshHertz is not null).GroupBy(s => s.RefreshHertz).MaxBy(g => g.Count())?.Key;

    /// <summary>The average of one reading over the time that counts. Null when there was none.</summary>
    public double? Average(Func<SessionSecond, double?> reading) => Timeline.Where(s => s.Counts).Average(reading);

    /// <summary>The share of the time that counts in which a reading met a condition. Null when there was no reading.</summary>
    public double? Share(Func<SessionSecond, double?> reading, Func<double, bool> condition)
    {
        double[] known = [.. Timeline.Where(s => s.Counts).Select(reading).OfType<double>()];
        return known.Length == 0 ? null : known.Count(condition) / (double)known.Length;
    }
}
