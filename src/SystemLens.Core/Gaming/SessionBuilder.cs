namespace SystemLens.Core.Gaming;

/// <summary>
/// Turns the raw frames and readings of a recording into a session. Only time with the app in front counts, because
/// games draw slowly or not at all in the background, and switching back takes a moment.
/// </summary>
public static class SessionBuilder
{
    /// <summary>A gap this long is a pause, such as loading, and not a slow frame.</summary>
    public const double PauseSeconds = 1;

    /// <summary>A stutter takes at least this many times as long as the slower frames around it, and this many milliseconds more.</summary>
    public const double StutterFactor = 1.75;
    public const double StutterMilliseconds = 6;

    /// <summary>With fewer frames, the slowest 1% would be a handful of them.</summary>
    public const int FewestForSlowest = 1000;
    private const double AfterReturn = 1;
    private const double BeforeLeaving = 0.25;
    private const int Neighbours = 15;
    private const int FewestBlocks = 10;
    private const int MostBlocks = 30;

    private readonly record struct Gap(double EndsAt, double Milliseconds);

    public static GameSession Build(RawSession raw)
    {
        Stretch[] counted = [.. raw.InFront.Select(s => new Stretch(s.From + AfterReturn, Math.Min(s.To, raw.Seconds) - BeforeLeaving)).Where(s => s.To - s.From >= 1)];
        double seconds = counted.Sum(s => s.To - s.From);
        List<Gap> gaps = [];
        FrameSummary? summary = null;
        string? problem = raw.FramesProblem;
        if (raw.Frames is { } frames)
        {
            Frame[] inFront = [.. frames.Where(f => counted.Any(s => f.At >= s.From && f.At <= s.To))];
            (Frame[][] surfaces, int others) = MainSurfaces(inFront);
            gaps = [.. surfaces.SelectMany(s => Gaps(s, counted)).OrderBy(g => g.EndsAt)];
            summary = Summarise(gaps, surfaces, others);
            problem = summary is not null ? null
                : counted.Length == 0 ? $"{raw.App} was not in front long enough. Only the time in which it is the active window counts."
                : $"{raw.App} was in front, but SystemLens saw no frames from it. Some apps draw in a way that Windows does not report here.";
        }

        return new GameSession
        {
            App = raw.App,
            StartedAt = raw.StartedAt,
            Seconds = raw.Seconds,
            CountedSeconds = seconds,
            Frames = summary,
            FramesProblem = problem ?? (summary is null ? "Frames were not recorded." : null),
            LostRecords = raw.LostRecords,
            Timeline = Seconds(raw, counted, gaps),
        };
    }

    /// <summary>
    /// The surface that got the most frames. Another one joins it only if it was used at another time, because games
    /// make a new surface when their window or resolution changes. Surfaces used at the same time are never mixed.
    /// </summary>
    private static (Frame[][] Surfaces, int Others) MainSurfaces(Frame[] frames)
    {
        Frame[][] all = [.. frames.GroupBy(f => (f.ProcessId, f.Source, f.Surface)).Select(g => g.ToArray()).Where(g => g.Length > 1).OrderByDescending(g => g.Length).ThenBy(g => g[0].Source)];
        Frame[][] fromApps = [.. all.Where(s => s[0].Source != FrameSource.GraphicsKernel)];
        Frame[][] fromKernel = [.. all.Where(s => s[0].Source == FrameSource.GraphicsKernel)];

        // The graphics kernel sees the frames of DirectX again. It counts only for apps that draw in another way, such as with Vulkan or OpenGL.
        Frame[][] candidates = fromApps.Length == 0 || (fromKernel.Length > 0 && fromKernel[0].Length > 3 * fromApps[0].Length) ? fromKernel : fromApps;
        var chosen = new List<Frame[]>();
        int others = 0;
        foreach (Frame[] surface in candidates)
        {
            if (chosen.Count == 0 || (surface[0].Source == chosen[0][0].Source && chosen.All(c => surface[0].At > c[^1].At || surface[^1].At < c[0].At)))
            {
                chosen.Add(surface);
            }
            else if (surface.Length * 10 >= chosen[0].Length)
            {
                others++;
            }
        }

        return ([.. chosen], others);
    }

    private static IEnumerable<Gap> Gaps(Frame[] surface, Stretch[] counted)
    {
        int stretch = 0;
        for (int i = 1; i < surface.Length; i++)
        {
            while (stretch < counted.Length && surface[i].At > counted[stretch].To)
            {
                stretch++;
            }

            if (stretch < counted.Length && surface[i - 1].At >= counted[stretch].From)
            {
                yield return new Gap(surface[i].At, (surface[i].At - surface[i - 1].At) * 1000);
            }
        }
    }

    private static FrameSummary? Summarise(List<Gap> gaps, Frame[][] surfaces, int others)
    {
        double[] times = [.. gaps.Where(g => g.Milliseconds < PauseSeconds * 1000).Select(g => g.Milliseconds)];
        if (times.Length < 2 || times.Sum() <= 0)
        {
            return null;
        }

        double[] pauses = [.. gaps.Where(g => g.Milliseconds >= PauseSeconds * 1000).Select(g => g.Milliseconds / 1000)];
        double[] sorted = [.. times.Order()];
        (double? averageError, double? slowestError) = Errors(times);
        double[] sync = [.. surfaces.SelectMany(s => s).Select(f => f.SyncInterval).OfType<byte>().Select(s => s > 0 ? 1d : 0)];
        return new FrameSummary
        {
            Count = times.Length,
            AverageRate = 1000 / times.Average(),
            SlowestRate = times.Length >= FewestForSlowest ? 1000 / sorted[^SlowestCount(times.Length)..].Average() : null,
            MedianMilliseconds = sorted[sorted.Length / 2],
            LongestMilliseconds = sorted[^1],
            Stutters = CountStutters(times),
            Pauses = pauses.Length,
            LongestPauseSeconds = pauses.DefaultIfEmpty().Max(),
            AverageError = averageError,
            SlowestError = slowestError,
            Source = surfaces[0][0].Source,
            SyncedShare = sync.Length > 0 ? sync.Average() : null,
            InPairs = ComeInPairs(times, sorted[sorted.Length / 2]),
            OtherSurfaces = others,
        };
    }

    private static int SlowestCount(int frames) => (int)Math.Ceiling(frames / 100.0);

    /// <summary>
    /// Compares each frame with the slower ones among its neighbours. So neither an uneven rate nor frames that come in
    /// pairs count as stutter, but one frame that sticks out does.
    /// </summary>
    private static int CountStutters(double[] times)
    {
        int stutters = 0;
        double[] around = new double[(2 * Neighbours) + 1];
        double typical = times.Average();
        for (int i = 0; i < times.Length; i++)
        {
            if (times[i] < StutterMilliseconds || times[i] < typical / 4)
            {
                continue; // Too short to be one, which saves most of the work at high rates.
            }

            int from = Math.Max(0, i - Neighbours);
            int length = Math.Min(times.Length, i + Neighbours + 1) - from;
            Array.Copy(times, from, around, 0, length);
            Array.Sort(around, 0, length);
            double slower = around[(int)((length - 1) * 0.8)];
            if (times[i] >= slower * StutterFactor && times[i] >= slower + StutterMilliseconds)
            {
                stutters++;
            }
        }

        return stutters;
    }

    /// <summary>True when nearly every gap is followed by one of the other kind, and the two kinds clearly differ.</summary>
    private static bool ComeInPairs(double[] times, double median)
    {
        if (times.Length < 100)
        {
            return false;
        }

        int turns = 0;
        double[] steps = new double[times.Length - 1];
        for (int i = 1; i < times.Length; i++)
        {
            steps[i - 1] = Math.Abs(times[i] - times[i - 1]);
            if (i > 1 && (times[i] - times[i - 1]) * (times[i - 1] - times[i - 2]) < 0)
            {
                turns++;
            }
        }

        Array.Sort(steps);
        return turns >= 0.9 * (times.Length - 2) && steps[steps.Length / 2] > 0.3 * median;
    }

    /// <summary>
    /// Leaves out one part of the session after another and looks how much the results move (the "jackknife"). Neighbouring
    /// frames resemble each other, so whole parts are left out and not single frames.
    /// </summary>
    private static (double? Average, double? Slowest) Errors(double[] times)
    {
        int blocks = Math.Min(MostBlocks, times.Length / 100);
        if (blocks < FewestBlocks)
        {
            return (null, null);
        }

        int size = times.Length / blocks;
        int Block(int index) => Math.Min(index / size, blocks - 1);
        double[] sums = new double[blocks];
        int[] counts = new int[blocks];
        for (int i = 0; i < times.Length; i++)
        {
            sums[Block(i)] += times[i];
            counts[Block(i)]++;
        }

        double total = sums.Sum();
        int[] slowestFirst = [.. Enumerable.Range(0, times.Length)];
        Array.Sort([.. times.Select(t => -t)], slowestFirst);
        double[] averages = new double[blocks];
        double[] slowest = new double[blocks];
        for (int block = 0; block < blocks; block++)
        {
            int left = times.Length - counts[block];
            averages[block] = 1000 * left / (total - sums[block]);
            int wanted = SlowestCount(left);
            double sum = 0;
            for (int i = 0, taken = 0; taken < wanted; i++)
            {
                if (Block(slowestFirst[i]) != block)
                {
                    sum += times[slowestFirst[i]];
                    taken++;
                }
            }

            slowest[block] = 1000 * wanted / sum;
        }

        return (Spread(averages), times.Length >= FewestForSlowest ? Spread(slowest) : null);

        static double Spread(double[] values)
        {
            double mean = values.Average();
            return Math.Sqrt((values.Length - 1.0) / values.Length * values.Sum(v => (v - mean) * (v - mean))) / mean;
        }
    }

    private static SessionSecond[] Seconds(RawSession raw, Stretch[] counted, List<Gap> gaps)
    {
        ILookup<int, double> bySecond = gaps.Where(g => g.Milliseconds < PauseSeconds * 1000).ToLookup(g => (int)g.EndsAt, g => g.Milliseconds);

        // A reading covers the time since the one before, so it belongs to the second in the middle.
        var load = raw.Load.GroupBy(l => (int)Math.Max(0, l.At - 0.5)).ToDictionary(g => g.Key, g => g.Last());
        return [.. Enumerable.Range(0, (int)Math.Ceiling(raw.Seconds)).Select(second =>
        {
            double[] times = [.. bySecond[second]];
            LoadReading? reading = load.GetValueOrDefault(second);
            return new SessionSecond(second, counted.Any(s => second >= s.From && second + 1 <= s.To), times.Length, times.Length > 0 ? times.Average() : null, times.Length > 0 ? times.Max() : null)
            {
                Graphics = reading?.GraphicsPercent,
                AppGraphics = reading?.AppGraphicsPercent,
                Processor = reading?.ProcessorPercent,
                BusiestThread = reading?.BusiestThreadPercent,
                MemoryAvailablePercent = reading is { MemoryAvailableBytes: { } available, MemoryTotalBytes: > 0 and var total } ? 100.0 * available / total : null,
                PagesRead = reading?.PagesReadPerSecond,
                VideoMemoryPercent = reading?.VideoMemoryUsedBytes is { } used && raw.VideoMemoryTotalBytes is > 0 and var own && used <= own * 1.05 ? Math.Min(100, 100.0 * used / own) : null,
                RefreshHertz = reading?.RefreshHertz,
            };
        })];
    }
}
