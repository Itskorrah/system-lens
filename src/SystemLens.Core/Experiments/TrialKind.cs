using System.Globalization;
using SystemLens.Core.Formatting;
using SystemLens.Core.Gaming;

namespace SystemLens.Core.Experiments;

public enum TrialKind { Quiet, AppStart, Processor, Drive, Connection, Battery, Stopwatch }

public enum TrialUnit { Percent, Milliseconds, Seconds, Bytes, BytesPerSecond, Watts }

/// <summary>One number that a trial gives.</summary>
/// <param name="Key">Stays the same between versions.</param>
/// <param name="Decides">The result of an experiment rests on these. The others are shown beside them and judged more strictly.</param>
/// <param name="LeastShare">A change below this share of the usual value is too small to matter, however alike the runs were.</param>
/// <param name="Least">The same as a fixed amount. The larger of both counts.</param>
public sealed record Measure(string Key, string Name, TrialUnit Unit, Better Better, bool Decides, double LeastShare, double Least, string Explanation)
{
    public double Floor(double usual) => Math.Max(Least, LeastShare * Math.Abs(usual));

    public string Show(double value) => Unit switch
    {
        TrialUnit.Percent => value.ToString(Math.Abs(value) < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + "%",
        TrialUnit.Milliseconds => value.ToString(Math.Abs(value) < 1 ? "0.00" : Math.Abs(value) < 100 ? "0.0" : "0", CultureInfo.CurrentCulture) + " ms",
        TrialUnit.Seconds => value.ToString(Math.Abs(value) < 100 ? "0.0" : "0", CultureInfo.CurrentCulture) + " s",
        TrialUnit.Bytes => Format.Bytes((long)value),
        TrialUnit.BytesPerSecond => Format.Rate(value),
        _ => value.ToString("0.0", CultureInfo.CurrentCulture) + " W",
    };
}

/// <summary>Something an experiment can measure, and how to measure it fairly.</summary>
/// <param name="Question">What somebody wants to know when they pick it.</param>
/// <param name="How">What happens during one run.</param>
/// <param name="Cost">What it uses or sends, when that is worth knowing first.</param>
/// <param name="Keep">What has to be the same in every run.</param>
/// <param name="Settings">Settings of Windows that could make a difference here, most likely first.</param>
public sealed record TrialPlan(TrialKind Kind, string Name, string Question, string How, string? Cost, IReadOnlyList<string> Keep, IReadOnlyList<Measure> Measures, IReadOnlyList<string> Settings)
{
    public static IReadOnlyList<TrialPlan> All { get; } =
    [
        new(TrialKind.Quiet, "Quiet PC", "Does the PC do less when nobody uses it?",
            "SystemLens reads the load once a second for 90 seconds. Leave the mouse and the keyboard alone until it is done.", null,
            ["Open the same programs each time.", "Wait ten minutes after Windows starts."],
            [
                new("cpu", "Processor use", TrialUnit.Percent, Better.Lower, true, 0.1, 0.5, "The average share of the whole processor that was busy."),
                new("memory", "Memory in use", TrialUnit.Bytes, Better.Lower, true, 0.03, 200L << 20, "What programs and Windows kept in memory. Windows fills free memory on purpose, so less is not always better."),
                new("disk", "Drive activity", TrialUnit.BytesPerSecond, Better.Lower, false, 0.25, 200 << 10, "What was read and written each second, over all drives."),
                new("network", "Network activity", TrialUnit.BytesPerSecond, Better.Lower, false, 0.25, 20 << 10, "What was received and sent each second."),
            ],
            ["tweak-edge-background", "tweak-background-apps", "tweak-edge-boost", "tweak-service-search", "tweak-diagnostics", "tweak-device-apps"]),
        new(TrialKind.AppStart, "Start of an app", "Does an app open faster?",
            "You start the app the way you always do. SystemLens only watches, from the moment its program appears until its first window answers.", null,
            ["Close the app completely before each run.", "Start it once before the first run. The first start after Windows starts is always slower.", "Open the same file or none."],
            [new("start", "Time until the window answers", TrialUnit.Seconds, Better.Lower, true, 0.07, 0.15, "From the start of the program to its first window that reacts. An app can go on loading after that.")],
            ["tweak-edge-boost", "tweak-folder-types", "tweak-animations"]),
        new(TrialKind.Processor, "Processor speed", "Does the processor get more done?",
            "The processor repeats one fixed calculation, first on one thread and then on all of them. It takes 10 seconds and uses it fully.", null,
            ["Close programs that are busy.", "Wait a minute between two runs, so that the PC can cool down."],
            [
                new("one", "One thread", TrialUnit.BytesPerSecond, Better.Higher, true, 0.03, 0, "How much data one thread works through in a second. Many programs wait for a single thread."),
                new("all", "All threads", TrialUnit.BytesPerSecond, Better.Higher, true, 0.03, 0, "The same with every thread busy. Heat and power limits show here first."),
            ],
            ["power-mode"]),
        new(TrialKind.Drive, "Drive speed", "Does a drive read, write or answer faster?",
            "SystemLens writes a file of 512 MB, reads it back past the memory of Windows, and then asks for small pieces of it at random places. It deletes the file afterwards.",
            "Each run writes 512 MB. That is little, but flash drives wear with every write, so do not repeat it without need.",
            ["Wait until nothing else copies or installs."],
            [
                new("random", "Time to answer", TrialUnit.Milliseconds, Better.Lower, true, 0.1, 0.02, "How long the drive takes for one small piece at a random place. Starting programs depends on this most."),
                new("read", "Reading in one go", TrialUnit.BytesPerSecond, Better.Higher, true, 0.08, 0, "How fast one large file is read."),
                new("write", "Writing in one go", TrialUnit.BytesPerSecond, Better.Higher, false, 0.12, 0, "How fast one large file is written. Many drives slow down once a fast part of them is full."),
            ],
            []),
        new(TrialKind.Connection, "Response time", "Does the connection answer faster or more evenly?",
            "SystemLens connects 30 times to Microsoft’s test page and times each answer.",
            "It contacts www.msftconnecttest.com, which Windows itself uses to see whether it is online. Nothing about you or this PC is sent.",
            ["Use the same network, and stay in the same place with Wi-Fi.", "Pause downloads and video."],
            [
                new("latency", "Response time", TrialUnit.Milliseconds, Better.Lower, true, 0.1, 2, "The answer in the middle when all are sorted by time. Single slow ones do not change it."),
                new("jitter", "Unevenness", TrialUnit.Milliseconds, Better.Lower, true, 0.2, 2, "How much one answer differs from the next. Calls and games suffer from this more than from a steady delay."),
                new("lost", "Without an answer", TrialUnit.Percent, Better.Lower, false, 0, 3, "Attempts that got no answer in time."),
            ],
            ["tweak-sharing-updates", "tweak-ip-version"]),
        new(TrialKind.Battery, "Battery use", "Does the battery last longer?",
            "SystemLens asks the battery every five seconds for five minutes how much power leaves it. The PC has to run on battery.", null,
            ["Use the same brightness.", "Do the same thing each time, or nothing at all.", "Start each run at a similar charge, above 30%."],
            [new("power", "Power from the battery", TrialUnit.Watts, Better.Lower, true, 0.07, 0.3, "What the whole PC takes from the battery, as the battery reports it.")],
            ["power-mode", "tweak-background-apps", "tweak-sleep-network"]),
        new(TrialKind.Stopwatch, "Something you time", "Does a task of yours take less time?",
            "Start the clock when your task begins, and say when it is done. For example a build, an export or loading a large file.", null,
            ["Do exactly the same each time.", "Undo what the last run left behind, such as finished build files, or keep it every time."],
            [new("time", "Time", TrialUnit.Seconds, Better.Lower, true, 0.05, 0.5, "From start to end. Your own reaction adds a few tenths of a second.")],
            ["power-mode", "tweak-service-search"]),
    ];

    public static TrialPlan Of(TrialKind kind) => All.First(p => p.Kind == kind);

    /// <summary>An experiment about an app needs its name, and one about a drive needs its letter.</summary>
    public bool NeedsTarget => Kind is TrialKind.AppStart or TrialKind.Drive or TrialKind.Stopwatch;

    public override string ToString() => $"{Name}. {Question}";
}
