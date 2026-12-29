using System.Globalization;
using SystemLens.Core.Formatting;

namespace SystemLens.Core.Gaming;

public enum MetricUnit { FramesPerSecond, Milliseconds, Percent, Count, PerMinute, Seconds, Megahertz, Celsius, Rpm, Watts, Megabytes, MegabytesPerSecond, KilobytesPerSecond }

/// <summary>Which direction helps a game. Neither means that more is no better or worse by itself, such as the clock speed.</summary>
public enum Better { Neither, Higher, Lower }

public enum MetricGroup { Frames, Stutters, Screen, Graphics, Processor, Memory, Network, Setup }

/// <summary>One number that a session can give, in words that need no other knowledge.</summary>
/// <param name="Key">Stays the same between versions.</param>
/// <param name="Explanation">What it means, in one or two sentences.</param>
public sealed record Metric(string Key, MetricGroup Group, string Label, MetricUnit Unit, Better Better, Func<GameSession, double?> Read, string Explanation)
{
    /// <summary>A second number beside the first, such as the highest temperature beside the average.</summary>
    public Func<GameSession, double?>? Second { get; init; }

    /// <summary>With {0} for the second number.</summary>
    public string SecondText { get; init; } = "at most {0}";

    /// <summary>The label with what it is about, for places that show numbers of all groups together.</summary>
    public string FullName => Group switch
    {
        MetricGroup.Stutters when Key == "stutterrate" => "Stutters a minute",
        MetricGroup.Screen => InGroup("Screen"),
        MetricGroup.Graphics => InGroup("Graphics card"),
        MetricGroup.Processor => InGroup("Processor"),
        MetricGroup.Network => InGroup("Network"),
        _ => Label,
    };

    private string InGroup(string group) => $"{group}: {char.ToLower(Label[0], CultureInfo.CurrentCulture)}{Label[1..]}";

    /// <summary>Null when the session has no reading for it.</summary>
    public double? Value(GameSession session) => session.Digest is { } digest ? digest.Values.GetValueOrDefault(Key)?[0] : Read(session);

    public double? SecondValue(GameSession session) => session.Digest is { } digest ? digest.Values.GetValueOrDefault(Key) is [_, var second] ? second : null : Second?.Invoke(session);

    public string? Text(GameSession session) => Value(session) is not { } value ? null
        : SecondValue(session) is { } second ? $"{Show(value)}, {string.Format(CultureInfo.CurrentCulture, SecondText, Show(second))}" : Show(value);

    public string Show(double value) => Unit switch
    {
        MetricUnit.FramesPerSecond => $"{value.ToString(value < 100 ? "0.0" : "0", CultureInfo.CurrentCulture)} frames a second",
        MetricUnit.Milliseconds => $"{value.ToString(value < 100 ? "0.0" : "0", CultureInfo.CurrentCulture)} ms",
        MetricUnit.Percent => Format.Percent(value),
        MetricUnit.PerMinute => $"{value.ToString("0.0", CultureInfo.CurrentCulture)} a minute",
        MetricUnit.Seconds => $"{value.ToString("0.0", CultureInfo.CurrentCulture)} seconds",
        MetricUnit.Megahertz => $"{Format.Count((long)Math.Round(value))} MHz",
        MetricUnit.Celsius => $"{value.ToString("0", CultureInfo.CurrentCulture)} °C",
        MetricUnit.Rpm => value < 1 ? "standing still" : $"{Format.Count((long)Math.Round(value))} turns a minute",
        MetricUnit.Watts => $"{value.ToString("0", CultureInfo.CurrentCulture)} W",
        MetricUnit.Megabytes => Format.Bytes((long)(value * 1024 * 1024)),
        MetricUnit.MegabytesPerSecond => Format.Rate(value * 1024 * 1024),
        MetricUnit.KilobytesPerSecond => Format.Rate(value * 1024),
        _ => Format.Count((long)Math.Round(value)),
    };
}

/// <summary>Everything that SystemLens can say about a session in numbers.</summary>
public static class SessionMetrics
{
    /// <summary>A processor thread this busy has no room left.</summary>
    public const double Full = 90;

    public const int UsualTarget = 120;

    public static IReadOnlyList<Metric> All { get; } =
    [
        new("average", MetricGroup.Frames, "Average", MetricUnit.FramesPerSecond, Better.Higher, s => s.Frames?.AverageRate, "All frames divided by the time they took."),
        new("slowest5", MetricGroup.Frames, "Slowest 5%", MetricUnit.FramesPerSecond, Better.Higher, s => s.Frames?.SlowestFiveRate, "The frame rate if you count only the slowest twentieth of all frames."),
        new("slowest1", MetricGroup.Frames, "Slowest 1%", MetricUnit.FramesPerSecond, Better.Higher, s => s.Frames?.SlowestRate, $"The same for the slowest hundredth. It takes {Format.Count(SessionBuilder.FewestForSlowest)} frames."),
        new("slowest01", MetricGroup.Frames, "Slowest 0.1%", MetricUnit.FramesPerSecond, Better.Higher, s => s.Frames?.SlowestTenthRate, $"The same for the slowest thousandth, so only the very worst moments. It takes {Format.Count(SessionBuilder.FewestForTenth)} frames."),
        new("median", MetricGroup.Frames, "Half of the frames", MetricUnit.Milliseconds, Better.Lower, s => s.Frames?.MedianMilliseconds, "Took this long or less. 16.7 ms for each frame make 60 frames a second, 8.3 ms make 120."),
        new("within95", MetricGroup.Frames, "95% of the frames", MetricUnit.Milliseconds, Better.Lower, s => s.Frames?.Within95, "Took this long or less. The closer it is to the line above, the more even the game feels."),
        new("within99", MetricGroup.Frames, "99% of the frames", MetricUnit.Milliseconds, Better.Lower, s => s.Frames?.Within99, "Took this long or less."),
        new("within999", MetricGroup.Frames, "99.9% of the frames", MetricUnit.Milliseconds, Better.Lower, s => s.Frames?.Within999, "Took this long or less. Only one frame in a thousand was slower."),
        new("step", MetricGroup.Frames, "Change from frame to frame", MetricUnit.Milliseconds, Better.Lower, s => s.Frames?.StepMilliseconds, "How much longer or shorter a frame usually took than the one before. Small means even movement."),
        new("under30", MetricGroup.Frames, "Time under 30", MetricUnit.Percent, Better.Lower, s => 100 * s.TimeUnder(30), "Share of the seconds with fewer than 30 frames. Most people see that as jerky."),
        new("under60", MetricGroup.Frames, "Time under 60", MetricUnit.Percent, Better.Lower, s => 100 * s.TimeUnder(60), "Share of the seconds with fewer than 60 frames."),
        new("underdisplay", MetricGroup.Frames, "Time under the display", MetricUnit.Percent, Better.Lower, s => s.RefreshHertz is { } hertz ? 100 * s.TimeUnder(hertz) : null, "Share of the seconds with fewer frames than the display can show. It is no fault if a game does not get there."),
        new("work", MetricGroup.Frames, "Processor time for a frame", MetricUnit.Milliseconds, Better.Lower, s => s.Frames?.WorkMilliseconds, "From one frame to the next, the time in which the game prepared the picture and was not waiting to hand it over."),
        new("wait", MetricGroup.Frames, "Waiting to hand it over", MetricUnit.Milliseconds, Better.Neither, s => s.Frames?.WaitMilliseconds, "The rest. A long wait means that the graphics card, the display or a limit is slower than the processor."),
        new("graphicstime", MetricGroup.Frames, "Graphics card time for a frame", MetricUnit.Milliseconds, Better.Lower, s => s.Frames is { } f && s.Average(x => x.AppGraphics) is > 0 and var used ? used / 100 * 1000 / f.AverageRate : null, "Estimated from how busy the game kept the graphics card. Windows can report it exactly, but that would slow the game down."),

        new("stutters", MetricGroup.Stutters, "Stutters", MetricUnit.Count, Better.Neither, s => s.Frames?.Stutters, "Frames that took far longer than those around them."),
        new("stutterrate", MetricGroup.Stutters, "How often", MetricUnit.PerMinute, Better.Lower, s => s.StuttersPerMinute, "Stutters for each minute that you played."),
        new("longest", MetricGroup.Stutters, "Longest frame", MetricUnit.Milliseconds, Better.Lower, s => s.Frames?.LongestMilliseconds, "The picture stood still for this long at the worst moment, apart from pauses."),
        new("stuttertime", MetricGroup.Stutters, "Time lost to stutters", MetricUnit.Seconds, Better.Lower, s => s.Frames?.StutterSeconds, "All stutters together, beyond what a usual frame takes."),
        new("pauses", MetricGroup.Stutters, "Pauses", MetricUnit.Count, Better.Neither, s => s.Frames?.Pauses, "Times without a new picture for a second or longer. Usually the game was loading."),
        new("pausetime", MetricGroup.Stutters, "Time in pauses", MetricUnit.Seconds, Better.Neither, s => s.Frames?.PauseSeconds, "All pauses together. They do not lower the other numbers.") { Second = s => s.Frames is { Pauses: > 0 } f ? f.LongestPauseSeconds : null, SecondText = "the longest {0}" },

        new("shown", MetricGroup.Screen, "Frames you could see", MetricUnit.FramesPerSecond, Better.Higher, s => s.Frames?.Screen?.ShownRate, "Frames that really reached the screen."),
        new("dropped", MetricGroup.Screen, "Never shown", MetricUnit.Percent, Better.Neither, s => 100 * s.Frames?.Screen?.DroppedShare, "Frames that a newer one replaced before the screen could show them. Normal when the game is faster than the display."),
        new("delay", MetricGroup.Screen, "Delay to the screen", MetricUnit.Milliseconds, Better.Lower, s => s.Frames?.Screen?.DelayMilliseconds, "From the moment the game hands a frame over until the display begins to show it. Your mouse, the game itself and the display add their own delay, which cannot be seen here.") { Second = s => s.Frames?.Screen?.SlowDelayMilliseconds, SecondText = "{0} or less for 95%" },
        new("direct", MetricGroup.Screen, "Straight to the screen", MetricUnit.Percent, Better.Neither, s => 100 * s.Frames?.Screen?.DirectShare, "Frames that Windows did not first put together with other windows. That saves up to one refresh of the display. Full screen helps."),
        new("tearing", MetricGroup.Screen, "Could tear", MetricUnit.Percent, Better.Neither, s => 100 * s.Frames?.Screen?.TearingShare, "Frames that were allowed to replace the picture while it was being drawn. It is the quickest way, but two halves can show. With a variable refresh rate they usually do not."),
        new("synced", MetricGroup.Screen, "Waited for the display", MetricUnit.Percent, Better.Neither, s => 100 * s.Frames?.SyncedShare, "Frames for which the game asked for vertical sync."),

        new("graphics", MetricGroup.Graphics, "How busy", MetricUnit.Percent, Better.Neither, s => s.Average(x => x.Graphics), "The busiest part of the graphics card, whichever app used it."),
        new("appgraphics", MetricGroup.Graphics, "Used by the game", MetricUnit.Percent, Better.Neither, s => s.Average(x => x.AppGraphics), "The game's own part of it."),
        new("graphicsclock", MetricGroup.Graphics, "Speed", MetricUnit.Megahertz, Better.Neither, Of(d => d.GraphicsMegahertz), "The clock speed of the chip. It drops by itself when there is little to do, when it gets hot and when it reaches its power limit.") { Second = Lowest(d => d.GraphicsMegahertz), SecondText = "at least {0}" },
        new("graphicsmemoryclock", MetricGroup.Graphics, "Speed of its memory", MetricUnit.Megahertz, Better.Neither, Of(d => d.GraphicsMemoryMegahertz), "The clock speed of the graphics memory. Makers count it in different ways, so compare it only on one card."),
        new("temperature", MetricGroup.Graphics, "Temperature", MetricUnit.Celsius, Better.Lower, Of(d => d.Temperature), "Up to about 85 °C is common under load.") { Second = Highest(d => d.Temperature) },
        new("hotspot", MetricGroup.Graphics, "Hottest place", MetricUnit.Celsius, Better.Lower, Of(d => d.HotSpot), "The hottest of many sensors on the chip. It is always above the temperature, often by 10 to 20 degrees.") { Second = Highest(d => d.HotSpot) },
        new("memorytemperature", MetricGroup.Graphics, "Temperature of its memory", MetricUnit.Celsius, Better.Lower, Of(d => d.MemoryTemperature), "Graphics memory may get hotter than the chip. Many kinds are built for up to 95 °C or more.") { Second = Highest(d => d.MemoryTemperature) },
        new("fan", MetricGroup.Graphics, "Fan", MetricUnit.Rpm, Better.Neither, Of(d => d.FanRpm), "Many cards stop their fans while they are cool.") { Second = Highest(d => d.FanRpm) },
        new("fanpercent", MetricGroup.Graphics, "Fan, share of its top speed", MetricUnit.Percent, Better.Neither, Of(d => d.FanPercent), "How much of its top speed the fan was told to run at."),
        new("power", MetricGroup.Graphics, "Power", MetricUnit.Watts, Better.Neither, Of(d => d.Watts), "What the card says it uses. Makers measure different parts of the card.") { Second = Highest(d => d.Watts) },
        new("powerlimit", MetricGroup.Graphics, "Share of the power it may use", MetricUnit.Percent, Better.Neither, Of(d => d.PowerPercent), "Close to 100% means that the power limit holds the card back, which is usual under full load."),
        new("slowpower", MetricGroup.Graphics, "Held back by power", MetricUnit.Percent, Better.Neither, Slowed(Slowdown.Power), "Share of the time in which the card could not go faster because it reached the power it may use. Usual under full load."),
        new("slowheat", MetricGroup.Graphics, "Held back by heat", MetricUnit.Percent, Better.Lower, Slowed(Slowdown.Heat), "Share of the time in which the card slowed down because it was too hot. Dust or poor air flow can be the reason."),
        new("slowcurrent", MetricGroup.Graphics, "Held back by current", MetricUnit.Percent, Better.Neither, Slowed(Slowdown.Current), "Share of the time in which its parts could not carry more current."),
        new("slowother", MetricGroup.Graphics, "Held back by something else", MetricUnit.Percent, Better.Neither, Slowed(Slowdown.Other), "Share of the time in which the card named another reason, such as a setting in its own software."),
        new("videomemory", MetricGroup.Graphics, "Its memory in use", MetricUnit.Megabytes, Better.Neither, Of(d => d.VideoMemoryMegabytes), "By all apps together.") { Second = Highest(d => d.VideoMemoryMegabytes) },
        new("videomemoryfull", MetricGroup.Graphics, "How full its memory is", MetricUnit.Percent, Better.Neither, s => s.Average(x => x.VideoMemoryPercent), "When it is full, data moves to the slower main memory, and that can cause stutters.") { Second = s => s.Timeline.Where(x => x.Counts).Max(x => x.VideoMemoryPercent) },
        new("appvideomemory", MetricGroup.Graphics, "Its memory used by the game", MetricUnit.Megabytes, Better.Neither, Of(d => d.AppVideoMemoryMegabytes), "Games often take more than they need, so a high number alone is no problem.") { Second = Highest(d => d.AppVideoMemoryMegabytes) },
        new("appsharedmemory", MetricGroup.Graphics, "Main memory used for graphics", MetricUnit.Megabytes, Better.Neither, Of(d => d.AppSharedMemoryMegabytes), "By the game. A little is normal. Much more than usual can mean that the card's own memory was full.") { Second = Highest(d => d.AppSharedMemoryMegabytes) },

        new("processor", MetricGroup.Processor, "How busy", MetricUnit.Percent, Better.Neither, s => s.Average(x => x.Processor), "The whole processor, all apps together. It can be low although the game is waiting for one busy thread."),
        new("appprocessor", MetricGroup.Processor, "Used by the game", MetricUnit.Percent, Better.Neither, Of(d => d.AppProcessorPercent), "The game's own share of the whole processor."),
        new("thread", MetricGroup.Processor, "Busiest thread of the game", MetricUnit.Percent, Better.Neither, s => s.Average(x => x.BusiestThread), "A thread is one line of work. At 100% it cannot go faster, and it then usually sets the frame rate."),
        new("secondthread", MetricGroup.Processor, "Second busiest thread", MetricUnit.Percent, Better.Neither, Of(d => d.SecondThreadPercent), "Far below the busiest one means that the game does most of its work in one place."),
        new("core", MetricGroup.Processor, "Busiest core", MetricUnit.Percent, Better.Neither, Of(d => d.BusiestCorePercent), "The logical processor with the most to do in each second. Work moves between them, so it need not be the game's thread."),
        new("fullcores", MetricGroup.Processor, "Time with a full core", MetricUnit.Percent, Better.Neither, s => 100 * s.Share(x => x.Detail?.BusyCores, c => c > 0), $"Share of the seconds in which at least one logical processor was {Full:0}% busy or more."),
        new("processorclock", MetricGroup.Processor, "Speed", MetricUnit.Megahertz, Better.Neither, Of(d => d.ProcessorMegahertz), "The average clock speed of all cores. It falls when the processor gets hot or runs on battery.") { Second = Lowest(d => d.ProcessorMegahertz), SecondText = "at least {0}" },

        new("appmemory", MetricGroup.Memory, "Memory used by the game", MetricUnit.Megabytes, Better.Neither, Of(d => d.AppMemoryMegabytes), "Main memory that it holds.") { Second = Highest(d => d.AppMemoryMegabytes) },
        new("available", MetricGroup.Memory, "Memory left", MetricUnit.Megabytes, Better.Neither, Of(d => d.AvailableMegabytes), "What apps could still get at once.") { Second = Lowest(d => d.AvailableMegabytes), SecondText = "at least {0}" },
        new("commit", MetricGroup.Memory, "Promised memory", MetricUnit.Percent, Better.Neither, Of(d => d.CommitPercent), "Memory promised to apps, as a share of the main memory and the page file together. At 100% apps fail.") { Second = Highest(d => d.CommitPercent) },
        new("paging", MetricGroup.Memory, "Fetched back from the drive", MetricUnit.MegabytesPerSecond, Better.Lower, s => s.Average(x => x.PagesRead) * 4096 / 1024 / 1024, "Memory pages that had to be read from a drive. Much of it while little memory is left slows a game down."),
        new("disk", MetricGroup.Memory, "Drives busy", MetricUnit.Percent, Better.Neither, Of(d => d.DiskActivePercent), "Share of the time in which the drives had something to do.") { Second = Highest(d => d.DiskActivePercent) },
        new("diskread", MetricGroup.Memory, "Read from drives", MetricUnit.MegabytesPerSecond, Better.Neither, Of(d => d.DiskReadMegabytes), "By all apps together.") { Second = Highest(d => d.DiskReadMegabytes) },
        new("diskwrite", MetricGroup.Memory, "Written to drives", MetricUnit.MegabytesPerSecond, Better.Neither, Of(d => d.DiskWriteMegabytes), "By all apps together.") { Second = Highest(d => d.DiskWriteMegabytes) },
        new("diskresponse", MetricGroup.Memory, "Answer time of the drives", MetricUnit.Milliseconds, Better.Lower, Of(d => d.DiskReadMilliseconds), "How long one read took, in the seconds in which something was read. Below 1 ms is usual for an SSD, 5 to 20 ms for a hard disk.") { Second = Highest(d => d.DiskReadMilliseconds) },
        new("appdisk", MetricGroup.Memory, "Read and written by the game", MetricUnit.MegabytesPerSecond, Better.Neither, Of(d => d.AppDiskMegabytes), "Everything that the game itself moved, which can include its network traffic.") { Second = Highest(d => d.AppDiskMegabytes) },

        new("received", MetricGroup.Network, "Received", MetricUnit.KilobytesPerSecond, Better.Neither, Of(d => d.ReceivedKilobytes), "By the whole PC. Windows gives the traffic of a single app only to administrators.") { Second = Highest(d => d.ReceivedKilobytes) },
        new("sent", MetricGroup.Network, "Sent", MetricUnit.KilobytesPerSecond, Better.Neither, Of(d => d.SentKilobytes), "By the whole PC.") { Second = Highest(d => d.SentKilobytes) },
    ];

    public static Metric Get(string key) => All.Single(m => m.Key == key);

    private static Func<GameSession, double?> Of(Func<LoadDetail, double?> value) => s => s.Average(x => x.Detail is { } d ? value(d) : null);

    private static Func<GameSession, double?> Highest(Func<LoadDetail, double?> value) => s => s.Timeline.Where(x => x.Counts).Max(x => x.Detail is { } d ? value(d) : null);

    private static Func<GameSession, double?> Lowest(Func<LoadDetail, double?> value) => s => s.Timeline.Where(x => x.Counts).Min(x => x.Detail is { } d ? value(d) : null);

    private static Func<GameSession, double?> Slowed(Slowdown reason) => s => 100 * s.Share(x => (int?)x.Detail?.Slowdown, flags => ((Slowdown)(int)flags).HasFlag(reason));
}
