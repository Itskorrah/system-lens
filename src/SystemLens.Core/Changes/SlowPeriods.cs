using SystemLens.Core.History;

namespace SystemLens.Core.Changes;

public enum Measure { Processor, Memory, Disk }

/// <param name="Average">Average use in percent during the period.</param>
/// <param name="Usual">The level this PC stayed below for 95% of the recorded time on earlier days.</param>
public sealed record SlowPeriod(Measure Measure, DateTimeOffset From, DateTimeOffset To, double Average, double Usual)
{
    public TimeSpan Length => To - From;
}

/// <param name="JudgedFrom">From here on there was enough to compare with. Null when there is not enough yet.</param>
public sealed record SlowCheck(IReadOnlyList<SlowPeriod> Periods, DateTimeOffset? JudgedFrom, int RecordedMinutes, int RecordedDays);

/// <summary>
/// Finds times when the PC was probably slow. One part was nearly used up for at least ten minutes, and this PC does not
/// usually do that. Usual is measured from earlier days only, so a PC that is busy every day stays quiet, and a new
/// problem shows on its first days. Graphics is not judged, because every game uses all of it.
/// </summary>
public static class SlowPeriods
{
    public const int ShortestMinutes = 10;
    public const int DaysNeeded = 3;
    public const int MinutesNeeded = 300;

    /// <summary>How far above the usual level a period must be, in percentage points.</summary>
    public const double Margin = 10;

    /// <summary>Below these levels there is enough left, however unusual it is.</summary>
    private static readonly (Measure Measure, double Floor, Func<MinuteRecord, double?> Read)[] Measures =
    [
        (Measure.Processor, 85, m => m.CpuPercent),
        (Measure.Memory, 90, m => m.MemoryPercent),
        (Measure.Disk, 90, m => m.DiskActivePercent),
    ];

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    public static SlowCheck Find(IReadOnlyList<MinuteRecord> minutes, TimeZoneInfo zone)
    {
        IGrouping<DateOnly, MinuteRecord>[] days = [.. minutes.OrderBy(m => m.Minute).GroupBy(m => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(m.Minute, zone).DateTime))];
        List<Judged>[] judged = [.. Measures.Select(_ => new List<Judged>())];
        DateTimeOffset? judgedFrom = null;
        var earlier = new List<MinuteRecord>();
        for (int day = 0; day < days.Length; day++)
        {
            if (day >= DaysNeeded && earlier.Count >= MinutesNeeded)
            {
                judgedFrom ??= days[day].First().Minute;
                for (int i = 0; i < Measures.Length; i++)
                {
                    if (Usual(earlier, Measures[i].Read) is { } usual)
                    {
                        double level = Math.Max(Measures[i].Floor, usual + Margin);
                        judged[i].AddRange(days[day].Select(m => new Judged(m.Minute, Measures[i].Read(m), level, usual)));
                    }
                }
            }

            earlier.AddRange(days[day]);
        }

        return new SlowCheck([.. Measures.SelectMany((m, i) => In(judged[i], m.Measure)).OrderBy(p => p.From)], judgedFrom, minutes.Count, days.Length);
    }

    /// <summary>The 95th percentile, or null when Windows did not report this often enough.</summary>
    private static double? Usual(List<MinuteRecord> earlier, Func<MinuteRecord, double?> read)
    {
        double[] values = [.. earlier.Select(read).OfType<double>().Order()];
        return values.Length < MinutesNeeded ? null : values[(int)(values.Length * 0.95)];
    }

    /// <summary>One minute with the limit of its day. A period that passes midnight keeps the limit it began with, or its own minutes would make it look usual.</summary>
    private readonly record struct Judged(DateTimeOffset At, double? Value, double Level, double Usual);

    private static IEnumerable<SlowPeriod> In(IReadOnlyList<Judged> minutes, Measure measure)
    {
        var run = new List<(DateTimeOffset At, double Value)>();
        int below = 0;
        double level = 0, usual = 0;

        SlowPeriod? Finish()
        {
            run.RemoveRange(run.Count - below, below);
            below = 0;
            SlowPeriod? found = run.Count >= ShortestMinutes ? new SlowPeriod(measure, run[0].At, run[^1].At + Minute, run.Average(r => r.Value), usual) : null;
            run.Clear();
            return found is not null && found.Average >= level ? found : null;
        }

        foreach (Judged minute in minutes)
        {
            // A gap means that SystemLens was closed or the PC slept, so nothing is known about it.
            bool continues = minute.Value is not null && (run.Count == 0 || minute.At - run[^1].At <= 2 * Minute);
            if (!continues && Finish() is { } ended)
            {
                yield return ended;
            }

            if (run.Count == 0)
            {
                (level, usual) = (minute.Level, minute.Usual);
            }

            if (minute.Value is not { } v || (run.Count == 0 && v < level))
            {
                continue;
            }

            // Two calmer minutes in a row do not end a period.
            run.Add((minute.At, v));
            below = v < level ? below + 1 : 0;
            if (below > 2 && Finish() is { } calm)
            {
                yield return calm;
            }
        }

        if (Finish() is { } last)
        {
            yield return last;
        }
    }
}
