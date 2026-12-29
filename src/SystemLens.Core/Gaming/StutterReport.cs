using System.Globalization;
using SystemLens.Core.Formatting;

namespace SystemLens.Core.Gaming;

/// <summary>Something that went on during stutters, set against the rest of the session.</summary>
/// <param name="At">The number of stutters at which it was seen.</param>
/// <param name="Known">The number of stutters for which it could be read.</param>
/// <param name="Rest">The share of the seconds without a stutter in which it was seen. Null when that is not known.</param>
/// <param name="StandsOut">It was seen at stutters more often than chance explains. That is still no proof.</param>
public sealed record Meanwhile(string Name, int At, int Known, double? Rest, bool StandsOut)
{
    /// <summary>What goes on most of the time anyway says nothing about a single stutter.</summary>
    public bool IsUsual => Rest >= 0.5;

    public string AtText => Known == 0 ? "unknown" : $"{Format.Count(At)} of {Format.Count(Known)}";
    public string RestText => Rest is { } rest ? rest is > 0 and < 0.01 ? "under 1% of the time" : $"{Format.Percent(rest * 100)} of the time" : Known > 0 && At == 0 ? "" : "unknown";
}

/// <summary>What was going on when frames took far longer than usual. All of it is "at the same time" and never "because of".</summary>
/// <param name="Rows">Everything that was looked at, what stands out first.</param>
/// <param name="Notes">For each stutter of the session, in the same order.</param>
/// <param name="Names">The apps whose names are kept with this session.</param>
public sealed record StutterReport(string Headline, IReadOnlyList<Meanwhile> Rows, IReadOnlyList<string> Notes, IReadOnlyList<string> Names)
{
    /// <summary>Below this share of its usual speed in the session, a processor or graphics card counts as slower.</summary>
    public const double Slower = 0.85;
    public const double MuchReadMegabytes = 30;
    public const double LittleMemoryPercent = 5;
    public const double FullGraphicsMemoryPercent = 97;

    /// <summary>With fewer stutters everything could be chance.</summary>
    public const int FewestStutters = 5;
    private const int FewestSeconds = 20;
    private const double Chance = 0.01;

    /// <summary>Stutters often come in bursts. Within this many seconds they count once when chance is judged.</summary>
    private const double Burst = 5;
    private const int MostInNote = 4;

    /// <param name="Seen">Null means that there was no reading in that second.</param>
    /// <param name="Text">How it looked in a second in which it was seen.</param>
    /// <param name="RestSeconds">How often it was seen without a stutter, where only the count is kept.</param>
    private sealed record Look(string Name, Func<SessionSecond, bool?> Seen, Func<SessionSecond, string> Text, int? RestSeconds = null, bool KnowsRest = true);

    /// <summary>Null when the session has no list of stutters or none in it.</summary>
    public static StutterReport? Of(GameSession session)
    {
        if (session.Stutters is not { Count: > 0 } stutters || session.Timeline.Count == 0)
        {
            return null;
        }

        HashSet<int> during = [.. stutters.SelectMany(s => s.Seconds())];
        // Of very many stutters only the longest are kept. The seconds of the others must not pass for quiet ones.
        bool isCut = session.Frames is { } frames && frames.Stutters > stutters.Count;
        SessionSecond[] rest = isCut ? [] : [.. session.Timeline.Where(s => s.Counts && !during.Contains(s.Second))];
        SessionSecond[][] at = [.. stutters.Select(s => s.Seconds().Where(i => i < session.Timeline.Count).Select(i => session.Timeline[i]).ToArray())];
        double length = at.Average(s => s.Length);
        (Look Look, Meanwhile Row)[] looks = [.. Looks(session).Select(look =>
        {
            bool?[] seen = [.. at.Select(seconds => Seen(look, seconds))];
            bool[] known = look.KnowsRest ? [.. rest.Select(look.Seen).OfType<bool>()] : [];
            double? share = known.Length < FewestSeconds ? null : Math.Min(1, (look.RestSeconds ?? known.Count(k => k)) / (double)known.Length);
            bool standsOut = share is { } usual && IsBeyondChance(stutters, seen, Math.Max(usual, 1.0 / known.Length) * length);
            return (look, new Meanwhile(look.Name, seen.Count(s => s == true), seen.Count(s => s is not null), share, standsOut));
        })];
        Meanwhile[] rows = [.. looks.Select(l => l.Row).OrderByDescending(r => r.StandsOut).ThenByDescending(r => r.Known > 0 ? r.At / (double)r.Known : -1)];
        return new StutterReport(isCut ? $"This session had {Format.Count(session.Frames!.Stutters)} stutters, and only the {Format.Count(stutters.Count)} longest are kept. So there is nothing to set them against." : Head(stutters.Count, rows), rows, [.. at.Select(seconds => Note(looks, seconds))], [.. session.Others?.Select(o => o.Name) ?? []]);
    }

    private static IEnumerable<Look> Looks(GameSession session)
    {
        static string Number(double? value) => (value ?? 0).ToString("N0", CultureInfo.CurrentCulture);
        if (session.Others is not { Count: > 0 } others)
        {
            yield return new Look("Another app was busy", s => session.Others is null || s.Processor is null ? null : false, _ => "", KnowsRest: false);
        }
        else
        {
            HashSet<int> counted = [.. session.Timeline.Where(s => s.Counts).Select(s => s.Second)];
            foreach (OtherApp app in others)
            {
                string name = app.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app.Name[..^4] : app.Name;
                Dictionary<int, OtherMoment> moments = app.Moments.ToDictionary(m => m.Second);
                yield return new Look($"{name} was busy", s => moments.ContainsKey(s.Second) ? true : s.Processor is null ? null : false, s => $"{name} was busy ({Use(moments[s.Second])})",
                    Math.Max(0, app.BusySeconds - moments.Keys.Count(counted.Contains)));
            }
        }

        double? processor = Median(session, s => s.Detail?.ProcessorMegahertz);
        double? graphics = Median(session, s => s.Detail?.GraphicsMegahertz);
        yield return new Look("Much was read from a drive", s => s.Detail?.DiskReadMegabytes is { } read ? read >= MuchReadMegabytes : null, s => $"{Number(s.Detail!.DiskReadMegabytes)} MB a second were read from a drive");
        yield return new Look("Memory was nearly full", s => s.MemoryAvailablePercent is { } free ? free < LittleMemoryPercent : null, s => $"only {Format.Percent(s.MemoryAvailablePercent!.Value)} of memory was free");
        yield return new Look("The memory of the graphics card was full", s => s.VideoMemoryPercent is { } used ? used >= FullGraphicsMemoryPercent : null, _ => "the memory of the graphics card was full");
        yield return new Look("The processor ran slower", s => s.Detail?.ProcessorMegahertz is { } pace && processor is { } usual ? pace < usual * Slower : null,
            s => $"the processor ran at {Number(s.Detail!.ProcessorMegahertz)} MHz instead of about {Number(processor)}");
        yield return new Look("The graphics card ran slower", s => s.Detail?.GraphicsMegahertz is { } pace && graphics is { } usual ? pace < usual * Slower : null,
            s => $"the graphics card ran at {Number(s.Detail!.GraphicsMegahertz)} MHz instead of about {Number(graphics)}");
        yield return new Look("Heat held the graphics card back", s => s.Detail?.Slowdown is { } slowdown ? slowdown.HasFlag(Slowdown.Heat) : null, _ => "heat held the graphics card back");
    }

    private static string Use(OtherMoment moment) => string.Join(", ", new[]
    {
        moment.Processor >= OtherUse.BusyProcessor ? $"{Format.Percent(moment.Processor)} of the processor" : null,
        moment.Graphics >= OtherUse.BusyGraphics ? $"{Format.Percent(moment.Graphics)} of the graphics card" : null,
        moment.Megabytes >= OtherUse.BusyMegabytes ? $"{moment.Megabytes.ToString("N0", CultureInfo.CurrentCulture)} MB a second read or written" : null,
    }.OfType<string>());

    /// <summary>One second with it is enough. Without one, a second that could not be read leaves it open.</summary>
    private static bool? Seen(Look look, SessionSecond[] seconds)
    {
        bool?[] seen = [.. seconds.Select(look.Seen)];
        return seen.Contains(true) ? true : seen.Length == 0 || seen.Contains(null) ? null : false;
    }

    private static double? Median(GameSession session, Func<SessionSecond, double?> reading)
    {
        double[] known = [.. session.Timeline.Where(s => s.Counts).Select(reading).OfType<double>().Order()];
        return known.Length < FewestSeconds ? null : known[known.Length / 2];
    }

    /// <summary>How likely at least as many hits are when each stutter only had the chance of any other moment.</summary>
    private static bool IsBeyondChance(IReadOnlyList<Stutter> stutters, bool?[] seen, double chance)
    {
        int tries = 0;
        int hits = 0;
        double last = double.NegativeInfinity;
        for (int i = 0; i < stutters.Count; i++)
        {
            if (seen[i] is { } hit && stutters[i].At >= last + Burst)
            {
                last = stutters[i].At;
                tries++;
                hits += hit ? 1 : 0;
            }
        }

        if (tries < FewestStutters || chance >= 1 || hits < 2 * chance * tries)
        {
            return false;
        }

        double exactly = Math.Pow(1 - chance, tries);
        double fewer = 0;
        for (int k = 0; k < hits; k++)
        {
            fewer += exactly;
            exactly *= (tries - k) / (k + 1.0) * chance / (1 - chance);
        }

        return 1 - fewer < Chance;
    }

    private static string Head(int stutters, Meanwhile[] rows)
    {
        string[] standOut = [.. rows.Where(r => r.StandsOut).Select(r => r.Name)];
        return rows.All(r => r.Known == 0) ? "What else happened is unknown for this session."
            : standOut.Length > 0 ? $"Seen more often with a stutter than chance explains: {string.Join(", ", standOut)}. It happened at the same time, which does not make it the reason."
            : stutters < FewestStutters ? "Too few stutters to see a pattern. The list says what else happened at each one."
            : "Nothing that could be read clearly went along with the stutters.";
    }

    private static string Note((Look Look, Meanwhile Row)[] looks, SessionSecond[] seconds)
    {
        string[] seen = [.. looks.Where(l => !l.Row.IsUsual && Seen(l.Look, seconds) == true).Select(l => l.Look.Text(seconds.First(s => l.Look.Seen(s) == true)))];
        int unknown = looks.Count(l => Seen(l.Look, seconds) is null);
        return seen.Length > 0 ? $"At the same time {string.Join(", ", seen.Take(MostInNote))}{(seen.Length > MostInNote ? $" and {seen.Length - MostInNote} more" : "")}."
            : unknown == looks.Length ? "What else happened is unknown."
            : unknown > 0 ? "Nothing else stood out in what could be read."
            : "Nothing else stood out.";
    }
}
