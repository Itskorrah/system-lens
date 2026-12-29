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

    /// <summary>The same for the slowest 5% and 0.1%. The smaller the share, the more frames it takes.</summary>
    public double? SlowestFiveRate { get; init; }
    public double? SlowestTenthRate { get; init; }

    /// <summary>Nine of ten frames took this long or less, and so on.</summary>
    public double? Within90 { get; init; }
    public double? Within95 { get; init; }
    public double? Within99 { get; init; }
    public double? Within999 { get; init; }

    /// <summary>How much longer or shorter a frame usually took than the one before it.</summary>
    public double? StepMilliseconds { get; init; }

    /// <summary>All the time that stutters took beyond a usual frame.</summary>
    public double? StutterSeconds { get; init; }
    public double? PauseSeconds { get; init; }

    /// <summary>From one frame to the next, the time the game worked and the time it waited inside Windows to hand the frame over.</summary>
    public double? WorkMilliseconds { get; init; }
    public double? WaitMilliseconds { get; init; }

    /// <summary>What became of the frames after that. Null when Windows did not report it.</summary>
    public ScreenSummary? Screen { get; init; }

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

/// <summary>What reached the screen, from the frames whose way there was reported.</summary>
public sealed record ScreenSummary
{
    /// <summary>Frames that a newer one replaced before the screen could show them, as a share.</summary>
    public required double DroppedShare { get; init; }

    /// <summary>Frames that the screen really showed, for each second.</summary>
    public required double ShownRate { get; init; }

    /// <summary>From handing a frame over until the screen began to show it.</summary>
    public double? DelayMilliseconds { get; init; }
    public double? SlowDelayMilliseconds { get; init; }

    /// <summary>Frames that went to the screen without Windows putting them together with other windows first.</summary>
    public required double DirectShare { get; init; }

    /// <summary>Frames that could replace the picture while it was being drawn, which can show as a tear.</summary>
    public required double TearingShare { get; init; }
}

/// <summary>One frame that took far longer than those around it.</summary>
/// <param name="At">Seconds since the recording began.</param>
/// <param name="Usual">What the slower frames around it took.</param>
public sealed record Stutter(double At, double Milliseconds, double Usual)
{
    /// <summary>The seconds of the session that it touches, mostly one.</summary>
    internal IEnumerable<int> Seconds() => Enumerable.Range((int)At, (int)(At + (Milliseconds / 1000)) - (int)At + 1);
}

/// <summary>A gap of a second or longer, such as loading.</summary>
public sealed record Pause(double At, double Seconds);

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

    /// <summary>Frames of this second that never reached the screen. Null when that was not reported.</summary>
    public int? Dropped { get; init; }
    public double? ScreenDelay { get; init; }
    public LoadDetail? Detail { get; init; }

    public double? Rate => AverageMilliseconds is > 0 and var ms ? 1000 / ms : null;
}

/// <summary>A finished recording, reduced to what is worth keeping. Single frames are not part of it.</summary>
public sealed record GameSession
{
    public long Id { get; init; }
    public required string App { get; init; }

    /// <summary>What the game calls itself. Null when only its program is known.</summary>
    public string? Game { get; init; }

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

    /// <summary>In order. Only the longest are kept when there are very many. Null in sessions from before version 1.1.</summary>
    public IReadOnlyList<Stutter>? Stutters { get; init; }
    public IReadOnlyList<Pause>? Pauses { get; init; }

    /// <summary>Apps that were busy during a stutter. Null when that was not read, as in sessions from before version 1.1.0-alpha.4.</summary>
    public IReadOnlyList<OtherApp>? Others { get; init; }

    /// <summary>How many frames took how long. See FrameSpread.</summary>
    public IReadOnlyList<int>? Spread { get; init; }
    public SessionContext? Context { get; init; }

    /// <summary>Only when it ran and for how long, because the user or the anti-cheat of the game asks for no more.</summary>
    public bool IsPlayTimeOnly { get; init; }

    /// <summary>Set when the seconds are not here: in lists, and for sessions of which only the summary was kept.</summary>
    public SessionDigest? Digest { get; init; }

    /// <summary>What the user wrote down about it. Stored beside the session, like its name.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public SessionNotes? Notes { get; init; }

    /// <summary>The user wants to keep every second of it. This is stored beside the session, not in it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsKept { get; init; }

    /// <summary>The seconds are still in the history file. Also known when they were not read.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasSeconds { get; init; }

    public double? StuttersPerMinute => Frames is { } frames && CountedSeconds > 0 ? frames.Stutters * 60 / CountedSeconds : null;

    /// <summary>The refresh rate of the display during most of the time that counts.</summary>
    public int? RefreshHertz => Digest is { } digest ? digest.RefreshHertz : Timeline.Where(s => s.Counts && s.RefreshHertz is not null).GroupBy(s => s.RefreshHertz).MaxBy(g => g.Count())?.Key;

    /// <summary>
    /// The share of the time in which the frame rate was below a number, second by second, as a frame rate counter shows it.
    /// A rate that is held at the number moves a little around it, so just below does not count.
    /// </summary>
    public double? TimeUnder(double rate) => Digest is { } digest ? digest.Rates?.Count(r => r < rate * 0.985) / 101.0 : Share(s => s.Rate, r => r < rate * 0.985);

    /// <summary>The session without its seconds and without the names of other apps. Every number that came from them is worked out first.</summary>
    public GameSession Reduced() => this with { Digest = Digest ?? SessionDigest.Of(this), Timeline = [], Stutters = null, Pauses = null, Others = null };

    /// <summary>The average of one reading over the time that counts. Null when there was none.</summary>
    public double? Average(Func<SessionSecond, double?> reading) => Timeline.Where(s => s.Counts).Average(reading);

    /// <summary>The share of the time that counts in which a reading met a condition. Null when there was no reading.</summary>
    public double? Share(Func<SessionSecond, double?> reading, Func<double, bool> condition)
    {
        double[] known = [.. Timeline.Where(s => s.Counts).Select(reading).OfType<double>()];
        return known.Length == 0 ? null : known.Count(condition) / (double)known.Length;
    }
}

/// <summary>What SystemLens cannot see and the user can write down.</summary>
/// <param name="Resolution">Inside the game, which can differ from the window.</param>
/// <param name="Settings">Such as "high, ray tracing off".</param>
public sealed record SessionNotes(string Resolution = "", string Settings = "", string Text = "")
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => (Resolution + Settings + Text).Length == 0;
}
