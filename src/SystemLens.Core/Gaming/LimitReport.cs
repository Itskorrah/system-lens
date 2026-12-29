using System.Globalization;
using SystemLens.Core.Diagnostics;
using SystemLens.Core.Formatting;

namespace SystemLens.Core.Gaming;

/// <summary>What kept an app from handing over more frames.</summary>
public enum Limit { Unknown, Graphics, Processor, Memory, FrameRateLimit, Display }

public enum Sureness { NotClear, Possible, Likely }

/// <summary>
/// What probably limited a session, with the evidence. It is worked out again each time from the readings that were kept.
/// Measuring from outside shows what was busy, which is a strong hint but no proof, so nothing here is called certain.
/// </summary>
public sealed record LimitReport
{
    public const double BusyGraphics = 95;
    public const double BusyThread = 92;
    public const double BusyProcessor = 95;
    private const int FewestSeconds = 15;
    private const double Steady = 0.015;
    private static readonly double[] UsualLimits = [24, 30, 40, 45, 48, 50, 60, 72, 75, 80, 90, 100, 120, 144, 160, 165, 170, 180, 200, 240, 250, 300, 360];

    public required Limit Limit { get; init; }
    public required Sureness Sureness { get; init; }

    /// <summary>A short answer, such as "Probably the graphics card".</summary>
    public required string Title { get; init; }
    public required IReadOnlyList<string> Evidence { get; init; }

    /// <summary>What the answer does not prove.</summary>
    public required string Limits { get; init; }
    public required string HowToCheck { get; init; }
    public FindingAction? Action { get; init; }

    /// <summary>The steady rate it was held at. Null unless a limit or the display held it.</summary>
    public double? HeldAt { get; init; }

    public static LimitReport Of(GameSession session)
    {
        if (session.Digest is { } digest)
        {
            return digest.Limit;
        }

        SessionSecond[] seconds = [.. session.Timeline.Where(s => s.Counts && (s.Graphics ?? s.BusiestThread ?? s.Processor) is not null && (session.Frames is null || s.Frames > 0))];
        if (seconds.Length < FewestSeconds)
        {
            return new LimitReport
            {
                Limit = Limit.Unknown,
                Sureness = Sureness.NotClear,
                Title = "Too short to tell",
                Evidence = [$"Only {Format.Plural(seconds.Length, "second", "seconds")} could be judged. It takes at least {FewestSeconds}."],
                Limits = "A short recording can catch a moment that is not typical.",
                HowToCheck = "Record at least a minute with the game in front.",
            };
        }

        double? ceiling = Ceiling(seconds);
        int? refresh = session.RefreshHertz;
        double synced = session.Frames?.SyncedShare ?? 0;
        bool isDisplay = ceiling is { } c && refresh is { } hertz && IsDisplay(c, hertz, synced);
        bool isUsual = isDisplay || (ceiling is { } held && (UsualLimits.Any(u => Near(held, u)) || (refresh is { } best && held < best && held > best * 0.92)));

        Limit Judge(SessionSecond s)
        {
            bool atCeiling = ceiling is { } top && s.Rate is { } rate && Near(rate, top);
            bool threadBusy = s.BusiestThread >= BusyThread || s.Processor >= BusyProcessor;

            // A full graphics card explains a steady rate too, so it comes first. A busy thread does not, if the rate is a
            // usual limit, because many games keep a thread busy while they wait.
            return s.Graphics >= BusyGraphics ? Limit.Graphics
                : atCeiling && (isUsual || !threadBusy) ? isDisplay ? Limit.Display : Limit.FrameRateLimit
                : s is { MemoryAvailablePercent: < 5, PagesRead: > 200 } ? Limit.Memory
                : threadBusy ? Limit.Processor
                : Limit.Unknown;
        }

        (Limit Limit, double Share)[] shares = [.. seconds.CountBy(Judge).Select(j => (j.Key, j.Value / (double)seconds.Length)).OrderByDescending(j => j.Item2)];
        (Limit main, double share) = shares[0];
        (Limit Limit, double Share) second = shares.FirstOrDefault(s => s.Limit != main && s.Limit != Limit.Unknown);
        bool noFrames = session.Frames is null;
        Sureness sureness = main == Limit.Unknown || share < 0.4 ? Sureness.NotClear
            : share >= 0.7 && !noFrames && main is not Limit.Memory && (main != Limit.FrameRateLimit || isUsual) ? Sureness.Likely
            : Sureness.Possible;
        if (sureness == Sureness.NotClear)
        {
            main = Limit.Unknown;
        }

        var evidence = new List<string>();
        if (main != Limit.Unknown)
        {
            evidence.Add(Reason(main, share, ceiling, refresh, synced));
        }
        else if (second.Share > 0.15)
        {
            evidence.Add($"It changed during the session. The longest stretch with one clear reason was {Name(second.Limit)}, {Percent(second.Share)} of the time.");
        }

        evidence.Add(Use(session));
        if (main != Limit.Unknown && second.Share >= 0.15)
        {
            evidence.Add($"For {Percent(second.Share)} of the time it was rather {Name(second.Limit)}.");
        }

        if (session.Share(s => s.VideoMemoryPercent, v => v >= 97) is >= 0.3 and var full)
        {
            evidence.Add($"The memory of the graphics card was full for {Percent(full)} of the time. That can cause stutter, also when the average rate is good.");
        }

        if (noFrames)
        {
            evidence.Add("Without frame rates SystemLens cannot see whether a frame rate limit or the display held the game back.");
        }

        return new LimitReport
        {
            Limit = main,
            Sureness = sureness,
            Title = (main, sureness) switch
            {
                (Limit.Unknown, _) => "The data does not show what limited it",
                (Limit.FrameRateLimit, _) => $"{Start(sureness)} a frame rate limit at about {Rate(ceiling)}",
                (Limit.Display, _) => $"{Start(sureness)} the display, which draws {refresh} pictures a second",
                _ => $"{Start(sureness)} {Name(main)}",
            },
            Evidence = evidence,
            Limits = main switch
            {
                Limit.Graphics => "Windows reports how busy the graphics card was, not how fast it ran. A card that slows down to stay cool or save power looks just as busy.",
                Limit.Processor => "Some games keep a thread busy while they wait, which looks the same from outside.",
                Limit.Memory => "Little free memory does not always slow a game. It matters when Windows has to fetch parts of the game from the drive again.",
                Limit.FrameRateLimit => "The limit shows only as a rate that hardly changes. SystemLens cannot see who set it: the game, a launcher or the graphics driver.",
                Limit.Display => "A frame rate limit set to the same number looks the same.",
                _ => "The graphics card and each single thread had time left. The game may spread its work over several threads, wait for the drive or the network, or have a limit of its own that changes.",
            },
            HowToCheck = (noFrames && main != Limit.Memory ? "Use the frame rate counter of the game itself, because SystemLens has none here. " : "") + main switch
            {
                Limit.Graphics => "Lower the resolution in the game and record the same scene again. If the frame rate rises clearly, the graphics card was the limit.",
                Limit.Processor => "Lower the resolution in the game and record the same scene again. If the frame rate stays the same, the processor was the limit.",
                Limit.Memory => "Close other apps, record the same scene again and compare.",
                Limit.FrameRateLimit => "Look for a frame rate limit in the game, its launcher and the app of your graphics driver. Turn it off and record the same scene again.",
                Limit.Display => "Turn off vertical sync in the game and record the same scene again. If the frame rate rises, the display was the limit.",
                _ => "Lower the resolution in the game and record the same scene again. If the frame rate rises, the graphics card was the limit. If not, it was something else.",
            },
            Action = main switch
            {
                Limit.Display => new FindingAction("Open advanced display settings", "ms-settings:display-advanced"),
                Limit.Memory => new FindingAction("See what uses memory", "activity"),
                _ => null,
            },
            HeldAt = main is Limit.FrameRateLimit or Limit.Display ? ceiling : null,
        };
    }

    /// <summary>In a sentence, such as "it was rather the graphics card".</summary>
    internal static string Name(Limit limit) => limit switch
    {
        Limit.Graphics => "the graphics card",
        Limit.Processor => "the processor",
        Limit.Memory => "too little memory",
        Limit.FrameRateLimit => "a frame rate limit",
        Limit.Display => "the display",
        _ => "not clear",
    };

    /// <summary>The rate that the session often reached and hardly ever passed. Null when there is none.</summary>
    private static double? Ceiling(SessionSecond[] seconds)
    {
        double[] rates = [.. seconds.Select(s => s.Rate).OfType<double>().Order()];
        if (rates.Length < FewestSeconds)
        {
            return null;
        }

        // The narrow band that holds the most seconds.
        int best = 0;
        double at = 0;
        for (int from = 0, to = 0; from < rates.Length; from++)
        {
            while (to < rates.Length && rates[to] <= rates[from] * (1 + (2 * Steady)))
            {
                to++;
            }

            if (to - from > best)
            {
                best = to - from;
                at = rates[from + ((to - from) / 2)];
            }
        }

        return best >= 0.4 * rates.Length && rates.Count(r => r > at * 1.03) <= 0.05 * rates.Length ? at : null;
    }

    private static bool Near(double rate, double wanted) => Math.Abs(rate - wanted) <= Math.Max(0.75, wanted * Steady);

    /// <summary>With vertical sync, a game that misses a refresh waits for the next, so it can also run at a half or a third of the rate.</summary>
    private static bool IsDisplay(double rate, int hertz, double synced) =>
        Near(rate, hertz) || (synced >= 0.5 && (Near(rate, hertz / 2.0) || Near(rate, hertz / 3.0)));

    private static string Reason(Limit limit, double share, double? ceiling, int? refresh, double synced) => limit switch
    {
        Limit.Graphics => $"The graphics card was at least {BusyGraphics:0}% busy for {Percent(share)} of the time.",
        Limit.Processor => $"One thread of the game was busy without a break for {Percent(share)} of the time, while the graphics card had time left. More processor cores do not help a thread that is full.",
        Limit.Memory => $"For {Percent(share)} of the time, less than 5% of memory was free and Windows kept fetching data from the drive.",
        Limit.Display => $"The game stayed at about {Rate(ceiling)} for {Percent(share)} of the time, and the display runs at {refresh} Hz."
            + (synced >= 0.5 ? " The game asked Windows to wait for the display, which is called vertical sync." : ""),
        _ => $"The game stayed at about {Rate(ceiling)} for {Percent(share)} of the time and hardly ever went above it, while the graphics card had time left."
            + (refresh is { } hertz && ceiling < hertz && ceiling > hertz * 0.92 ? $" That is just below the {hertz} Hz of the display, as usual with a variable refresh rate." : ""),
    };

    private static string Use(GameSession session)
    {
        string graphics = session.Average(s => s.Graphics) is { } g ? $"the graphics card was {Format.Percent(g)} busy" : "the use of the graphics card could not be read";
        string thread = session.Average(s => s.BusiestThread) is { } t ? $"the game's busiest thread {Format.Percent(t)}" : "the game's threads could not be read";
        string processor = session.Average(s => s.Processor) is { } p ? $" and the whole processor {Format.Percent(p)}" : "";
        return $"On average, {graphics}, {thread}{processor}.";
    }

    private static string Start(Sureness sureness) => sureness == Sureness.Likely ? "Probably" : "Possibly";

    private static string Percent(double share) => Format.Percent(share * 100);

    private static string Rate(double? rate) => (rate ?? 0).ToString("0", CultureInfo.CurrentCulture) + " frames a second";
}
