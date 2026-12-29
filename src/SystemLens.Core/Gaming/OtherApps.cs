using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Gaming;

/// <summary>What one app beside the game used in one second.</summary>
/// <param name="Processor">Percent of the whole processor.</param>
/// <param name="Graphics">Percent of the graphics card.</param>
/// <param name="Megabytes">What it read and wrote. Windows counts more than files here, such as data for other programs.</param>
public sealed record OtherUse(string App, double Processor, double Graphics, double Megabytes)
{
    /// <summary>From here on an app counts as busy. Less than this is what a PC does all the time.</summary>
    public const double BusyProcessor = 5;
    public const double BusyGraphics = 10;
    public const double BusyMegabytes = 30;

    /// <summary>The apps that were busy, without the game. Processes with the same name count as one app.</summary>
    public static IReadOnlyList<OtherUse> Busy(IEnumerable<ProcessReading> processes, string game)
    {
        var all = new Dictionary<string, OtherUse>(StringComparer.OrdinalIgnoreCase);
        foreach (ProcessReading p in processes)
        {
            if (p.Id != 0 && (p.CpuPercent > 0 || p.GpuPercent > 0 || p.IoBytesPerSecond > 0) && !p.Name.Equals(game, StringComparison.OrdinalIgnoreCase))
            {
                OtherUse before = all.GetValueOrDefault(p.Name) ?? new OtherUse(p.Name, 0, 0, 0);
                all[p.Name] = before with { Processor = before.Processor + p.CpuPercent, Graphics = Math.Min(100, before.Graphics + p.GpuPercent), Megabytes = before.Megabytes + (p.IoBytesPerSecond / (1 << 20)) };
            }
        }

        return [.. all.Values.Where(a => a.Processor >= BusyProcessor || a.Graphics >= BusyGraphics || a.Megabytes >= BusyMegabytes).OrderByDescending(a => a.Processor)];
    }
}

/// <summary>One second with a stutter in which another app was busy.</summary>
public sealed record OtherMoment(int Second, double Processor, double Graphics, double Megabytes);

/// <summary>An app that was busy during a stutter. The names of all others are not kept.</summary>
/// <param name="BusySeconds">In how many of the seconds that count it was busy, with and without a stutter.</param>
public sealed record OtherApp(string Name, int BusySeconds, IReadOnlyList<OtherMoment> Moments)
{
    /// <summary>More of them would be a list of everything that runs, and not an answer.</summary>
    public const int Most = 12;

    /// <summary>Keeps what the stutters need and nothing else. Null when no other app could be read.</summary>
    internal static IReadOnlyList<OtherApp>? Of(IReadOnlyDictionary<int, LoadReading> load, IReadOnlyList<SessionSecond> timeline, IReadOnlyList<Stutter>? stutters)
    {
        if (stutters is null || load.Values.All(l => l.Others is null))
        {
            return null;
        }

        HashSet<int> during = [.. stutters.SelectMany(s => s.Seconds())];
        HashSet<int> counted = [.. timeline.Where(s => s.Counts).Select(s => s.Second)];
        return [.. load
            .SelectMany(l => (l.Value.Others ?? []).Select(o => (Second: l.Key, Use: o)))
            .GroupBy(o => o.Use.App, StringComparer.OrdinalIgnoreCase)
            .Select(g => new OtherApp(g.Key, g.Count(o => counted.Contains(o.Second)), [.. g.Where(o => during.Contains(o.Second)).OrderBy(o => o.Second)
                .Select(o => new OtherMoment(o.Second, Math.Round(o.Use.Processor, 1), Math.Round(o.Use.Graphics), Math.Round(o.Use.Megabytes)))]))
            .Where(a => a.Moments.Count > 0)
            .OrderByDescending(a => a.Moments.Count)
            .Take(Most)];
    }
}
