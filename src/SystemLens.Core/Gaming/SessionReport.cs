using System.Globalization;
using SystemLens.Core.Formatting;

namespace SystemLens.Core.Gaming;

/// <param name="Explanation">What it means, in plain words.</param>
public sealed record ReportLine(string Label, string Value, string Explanation);

/// <summary>Numbers that belong together.</summary>
/// <param name="Summary">The one or two that matter most, so that the group need not be opened to see them.</param>
/// <param name="Unknown">What this session has no reading for, or null.</param>
public sealed record ReportGroup(MetricGroup Kind, string Title, string Summary, IReadOnlyList<ReportLine> Lines, string? Unknown);

/// <summary>All that a session says, sorted into groups.</summary>
public static class SessionReport
{
    /// <summary>For what is there but was never read, so that nobody takes it for a zero.</summary>
    public const string OldSession = "Not part of this session. SystemLens records it since version 1.1.";

    /// <param name="target">A frame rate that the person chose.</param>
    public static IReadOnlyList<ReportGroup> Of(GameSession session, int target)
    {
        bool old = session.Context is null && !session.IsPlayTimeOnly && (session.Digest is { } digest ? !digest.Values.ContainsKey("available") : session.Timeline.All(s => s.Detail is null));
        var groups = new List<ReportGroup>();
        foreach ((MetricGroup kind, string title, string[] first) in new (MetricGroup, string, string[])[]
        {
            (MetricGroup.Frames, "Frames", ["slowest5", "within99"]),
            (MetricGroup.Stutters, "Stutters and pauses", ["stutters", "longest"]),
            (MetricGroup.Screen, "What reached the screen", ["shown", "delay"]),
            (MetricGroup.Graphics, "Graphics card", ["graphics", "temperature", "graphicsclock"]),
            (MetricGroup.Processor, "Processor", ["processor", "thread"]),
            (MetricGroup.Memory, "Memory and drives", ["appmemory", "available"]),
            (MetricGroup.Network, "Network", ["received", "sent"]),
        })
        {
            var lines = new List<ReportLine>();
            var unknown = new List<string>();
            foreach (Metric metric in SessionMetrics.All.Where(m => m.Group == kind))
            {
                if (metric.Text(session) is { } text)
                {
                    lines.Add(new ReportLine(metric.Label, text, metric.Explanation));
                }
                else
                {
                    unknown.Add(metric.Label);
                }

                if (metric.Key == "underdisplay" && session.TimeUnder(target) is { } share)
                {
                    lines.Add(new ReportLine($"Time under {target}", Format.Percent(100 * share), "Share of the seconds with fewer frames than the number you chose below."));
                }
            }

            string summary = string.Join(", ", first.Select(SessionMetrics.Get).Select(m => (m.Label, Value: m.Value(session) is { } v ? m.Show(v) : null)).Where(m => m.Value is not null).Select(m => $"{m.Label.ToLower(CultureInfo.CurrentCulture)} {m.Value}"));
            groups.Add(new ReportGroup(kind, title, lines.Count == 0 ? "unknown" : summary, lines,
                unknown.Count == 0 ? null
                : session.IsPlayTimeOnly ? "Not recorded, because only the play time of this game is."
                : lines.Count == 0 && session.Frames is null && kind is MetricGroup.Frames or MetricGroup.Stutters or MetricGroup.Screen ? "Unknown. " + (session.FramesProblem ?? OldSession)
                : lines.Count == 0 ? "Unknown. " + (old ? OldSession : Reason(kind))
                : $"Unknown: {string.Join(", ", unknown.Select(u => u.ToLower(CultureInfo.CurrentCulture)))}. {(old ? OldSession : Reason(kind))}"));
        }

        groups.Add(Setup(session));
        return groups;
    }

    private static string Reason(MetricGroup kind) => kind switch
    {
        MetricGroup.Frames => "There were too few frames for it, or Windows did not report it.",
        MetricGroup.Screen => "Windows did not report for most frames what became of them. That happens with some games and displays.",
        MetricGroup.Graphics => "Neither Windows nor the graphics driver of this PC reported it.",
        _ => "Windows did not report it.",
    };

    internal static ReportGroup Setup(GameSession session)
    {
        SessionContext context = session.Context ?? new SessionContext();
        var lines = new List<ReportLine>();
        var unknown = new List<string>();
        void Add(string label, string? value, string explanation)
        {
            if (value is null)
            {
                unknown.Add(label.ToLower(CultureInfo.CurrentCulture));
            }
            else
            {
                lines.Add(new ReportLine(label, value, explanation));
            }
        }

        static string? OnOff(bool? value) => value is { } v ? v ? "on" : "off" : null;
        string? resolution = context is { WindowWidth: { } width, WindowHeight: { } height } ? $"{width} × {height}" : null;
        Add("Play time", $"{Clock(session.CountedSeconds)} of {Clock(session.Seconds)} minutes", "Only the time with the game in front counts.");
        Add("Window", resolution is null ? null : resolution + (context.FillsScreen is { } fills ? fills ? ", fills the display" : ", does not fill the display" : ""), "The size at which the game shows its picture. Inside, it may draw a smaller one and enlarge it. SystemLens cannot see that.");
        Add("Display", session.RefreshHertz is { } hertz ? (context is { DisplayWidth: { } w, DisplayHeight: { } h } ? $"{w} × {h} at " : "") + $"{hertz} Hz" : null, "Resolution and refresh rate of the display the game was on.");
        Add("HDR", OnOff(context.Hdr), "Whether Windows ran that display with high dynamic range.");
        Add("Graphics interface", session.Frames?.Source switch { FrameSource.Dxgi => "DirectX 10, 11 or 12", FrameSource.Direct3D9 => "DirectX 9", FrameSource.GraphicsKernel => "another one, such as Vulkan or OpenGL", _ => null }, "How the game talks to the graphics card. SystemLens would have to look inside the game to tell the versions apart, and it does not do that.");
        Add("Graphics card", context.GraphicsCard, "The card that did the work for the game.");
        Add("Graphics driver", context.DriverVersion, "A new driver can change how a game runs.");
        Add("Game version", context.GameVersion, "From the program file of the game. Some games never change it.");
        Add("Game build", context.GameBuild, "The number that the launcher of the game gives to this state of it. It changes with every update.");
        Add("Windows", context.Windows, "Version and build.");
        Add("Power mode", context.PowerMode is { } mode ? Name(mode) : null, "What Windows gave its power to while you played.");
        Add("Power supply", context.OnMains is { } mains ? (mains ? "plugged in" : "on battery") + (context is { BatteryAtStart: { } from, BatteryAtEnd: { } to } ? $", battery from {from}% to {to}%" : "") : null, "On battery, most laptops slow the graphics card down.");
        Add("Game Mode", OnOff(context.GameMode), "The switch in Windows Settings. When it is on, Windows holds back updates and background work while a game runs.");
        return new ReportGroup(MetricGroup.Setup, "Setup", string.Join(", ", new[] { resolution, session.RefreshHertz is { } hz ? $"{hz} Hz" : null, context.DriverVersion is { } driver ? "driver " + driver : null }.OfType<string>()) is { Length: > 0 } summary ? summary : "unknown", lines,
            unknown.Count == 0 ? null : $"Unknown: {string.Join(", ", unknown)}. {(session.Context is null ? OldSession : "Windows did not report it.")}");
    }

    public static string Name(PowerMode mode) => mode switch
    {
        PowerMode.BatterySaver => "battery saver",
        PowerMode.BetterBattery => "best power efficiency",
        PowerMode.Balanced => "balanced",
        PowerMode.HighPerformance => "high performance",
        PowerMode.BestPerformance => "best performance",
        PowerMode.GameMode => "Game Mode was at work",
        _ => "mixed reality",
    };

    private static string Clock(double seconds) => $"{(int)seconds / 60}:{(int)seconds % 60:00}";
}
