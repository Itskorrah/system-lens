using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SystemLens.App.Controls;
using SystemLens.Core.Formatting;
using SystemLens.Core.Gaming;

namespace SystemLens.App.ViewModels;

public sealed record NamedChart(string Label, ChartData Data);

/// <param name="Meanwhile">What else happened then. Null for pauses.</param>
public sealed record StutterRow(string At, string Length, string Note, string? Meanwhile = null);

/// <summary>A group of numbers that can be opened. It stays open while another session is chosen.</summary>
public sealed partial class SessionGroup(MetricGroup kind) : ObservableObject
{
    /// <summary>More of them are shown on request.</summary>
    public const int FirstStutters = 8;
    private IReadOnlyList<StutterRow> _allStutters = [];

    public MetricGroup Kind { get; } = kind;
    public bool HasTarget => Kind == MetricGroup.Frames;

    /// <summary>The explanation that says more.</summary>
    public string Topic { get; } = kind switch
    {
        MetricGroup.Frames => "frame-pacing",
        MetricGroup.Stutters => "stutter",
        MetricGroup.Screen => "on-screen",
        MetricGroup.Graphics => "graphics-slowdown",
        MetricGroup.Processor => "performance-limit",
        MetricGroup.Memory => "memory-pressure",
        MetricGroup.Network => "network-activity",
        _ => "refresh-rate",
    };

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ReportLine> Lines { get; private set; } = [];

    [ObservableProperty]
    public partial string? Unknown { get; private set; }

    [ObservableProperty]
    public partial string BarsLabel { get; private set; } = "";

    [ObservableProperty]
    public partial BarChartData? Bars { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<NamedChart> Charts { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<StutterRow> Stutters { get; private set; } = [];

    /// <summary>What else happened at the stutters. Null when there were none, or when they are not kept.</summary>
    [ObservableProperty]
    public partial StutterReport? Meanwhile { get; private set; }

    /// <summary>Which names of other apps this session holds, and for how long.</summary>
    [ObservableProperty]
    public partial string? KeptNames { get; private set; }

    /// <summary>What the button says that shows the rest, or null.</summary>
    [ObservableProperty]
    public partial string? MoreStutters { get; private set; }

    public void ShowAllStutters()
    {
        Stutters = _allStutters;
        MoreStutters = null;
    }

    public void Show(GameSession session, ReportGroup report)
    {
        Title = report.Title;
        Summary = report.Summary;
        Lines = report.Lines;
        Unknown = report.Unknown;
        Charts = [.. ChartsOf(session, Kind)];
        (BarsLabel, Bars) = Kind switch
        {
            MetricGroup.Frames => ("How long the frames took. One narrow hill means even movement. Bars far to the right are the slow frames.", SpreadOf(session)),
            MetricGroup.Stutters => ("When they happened during the session", StuttersOver(session)),
            _ => ("", null),
        };
        Meanwhile = Kind == MetricGroup.Stutters ? StutterReport.Of(session) : null;
        KeptNames = Meanwhile is null ? null : NamesOf(session);
        _allStutters = Kind == MetricGroup.Stutters ? [.. Rows(session, Meanwhile)] : [];
        Stutters = [.. _allStutters.Take(FirstStutters)];
        MoreStutters = _allStutters.Count > FirstStutters ? $"Show all {_allStutters.Count}" : null;
    }

    private static string NamesOf(GameSession session) => session.Others switch
    {
        null => "Other apps were not noted in this session. SystemLens does that since version 1.1.0-alpha.4.",
        { Count: 0 } => "No name of another app is kept with this session, because none was busy during a stutter.",
        var others => $"Kept on this PC with this session: {string.Join(", ", others.Select(o => o.Name))}. Only apps that were busy during a stutter are noted. The names go when you erase the session, "
            + (session.IsKept ? "and otherwise stay, because you keep it in full." : $"and with the list of stutters after {Core.History.HistoryStore.SecondsRetention.Days} days."),
    };

    private static IEnumerable<StutterRow> Rows(GameSession session, StutterReport? report)
    {
        static string Ms(double value) => value.ToString("0", CultureInfo.CurrentCulture) + " ms";
        IEnumerable<(double Length, StutterRow Row)> all =
        [
            .. (session.Pauses ?? []).Select(p => (p.Seconds * 1000, new StutterRow(SessionRow.Clock(p.At), p.Seconds.ToString("0.0", CultureInfo.CurrentCulture) + " seconds", "pause, such as loading"))),
            .. (session.Stutters ?? []).Select((s, i) => (s.Milliseconds, new StutterRow(SessionRow.Clock(s.At), Ms(s.Milliseconds), "instead of about " + Ms(s.Usual), report?.Notes[i]))),
        ];
        return all.OrderByDescending(r => r.Length).Select(r => r.Row);
    }

    private static BarChartData? SpreadOf(GameSession session)
    {
        if (session.Spread is not { } spread || spread.Sum() is not (> 0 and var all))
        {
            return null;
        }

        int first = Math.Max(0, spread.TakeWhile(c => c == 0).Count() - 2);
        int last = Math.Min(spread.Count - 1, spread.Count - spread.Reverse().TakeWhile(c => c == 0).Count() + 1);
        static string Ms(double value) => value.ToString(value < 100 ? "0.0" : "0", CultureInfo.CurrentCulture);
        static string Share(double percent) => percent is > 0 and < 1 ? percent.ToString("0.00", CultureInfo.CurrentCulture) + "%" : Format.Percent(percent);
        Bar[] bars = [.. Enumerable.Range(first, last - first + 1).Select(i => new Bar(spread[i], $"{Ms(FrameSpread.From(i))} to {Ms(FrameSpread.From(i + 1))} ms: {Share(100.0 * spread[i] / all)} of the frames"))];
        double At(double ms) => ((Math.Log(ms / FrameSpread.Shortest) / Math.Log(FrameSpread.Step)) - first) / bars.Length;
        BarMark[] marks = [.. new[] { 1, 2, 1000 / 240.0, 1000 / 120.0, 1000 / 60.0, 1000 / 30.0, 100, 300 }.Select(ms => new BarMark(At(ms), Ms(ms) + " ms")).Where(m => m.At is >= 0 and <= 1)];
        return new BarChartData(bars, marks, Share(100.0 * spread.Max() / all) + " of the frames");
    }

    private static BarChartData? StuttersOver(GameSession session)
    {
        if (session.Stutters is not { Count: > 0 } stutters || session.Timeline.Count == 0)
        {
            return null;
        }

        int slice = Math.Max(1, (int)Math.Ceiling(session.Timeline.Count / 60.0));
        ILookup<int, Stutter> bySlice = stutters.ToLookup(s => (int)s.At / slice);
        Bar[] bars = [.. Enumerable.Range(0, ((session.Timeline.Count - 1) / slice) + 1).Select(i =>
        {
            Stutter[] here = [.. bySlice[i]];
            return new Bar(here.Length, $"{SessionRow.Clock(i * slice)} to {SessionRow.Clock((i + 1) * slice)}: {(here.Length == 0 ? "none" : $"{Format.Plural(here.Length, "stutter", "stutters")}, the longest {here.Max(s => s.Milliseconds):0} ms")}");
        })];
        return new BarChartData(bars, [new BarMark(0, "0:00"), new BarMark(1, SessionRow.Clock(session.Timeline.Count))], Format.Plural((long)bars.Max(b => b.Value), "stutter", "stutters") + $" in {Format.Duration(TimeSpan.FromSeconds(slice))}");
    }

    private static IEnumerable<NamedChart> ChartsOf(GameSession session, MetricGroup kind)
    {
        (string Label, string Metric, Func<SessionSecond, double?> Value, double? Top)[] wanted = kind switch
        {
            MetricGroup.Screen => [("Delay to the screen", "delay", s => s.ScreenDelay, null), ("Never shown, frames in each second", "stutters", s => s.Dropped, null)],
            MetricGroup.Graphics => [("How busy", "graphics", s => s.Graphics, 100), ("Speed", "graphicsclock", s => s.Detail?.GraphicsMegahertz, null), ("Temperature", "temperature", s => s.Detail?.Temperature, 100), ("Its memory in use", "videomemory", s => s.Detail?.VideoMemoryMegabytes, null)],
            MetricGroup.Processor => [("Busiest thread of the game", "thread", s => s.BusiestThread, 100), ("The whole processor", "processor", s => s.Processor, 100), ("Used by the game", "appprocessor", s => s.Detail?.AppProcessorPercent, 100), ("Speed", "processorclock", s => s.Detail?.ProcessorMegahertz, null)],
            MetricGroup.Memory => [("Memory used by the game", "appmemory", s => s.Detail?.AppMemoryMegabytes, null), ("Read from drives", "diskread", s => s.Detail?.DiskReadMegabytes, null)],
            MetricGroup.Network => [("Received", "received", s => s.Detail?.ReceivedKilobytes, null), ("Sent", "sent", s => s.Detail?.SentKilobytes, null)],
            _ => [],
        };
        return wanted.Select(w => (w.Label, Data: Over(session, w.Value, w.Top, SessionMetrics.Get(w.Metric)))).Where(c => c.Data is not null).Select(c => new NamedChart(c.Label, c.Data!));
    }

    /// <summary>One reading over the session. Time that does not count is left empty. Null when there is nothing to draw.</summary>
    internal static ChartData? Over(GameSession session, Func<SessionSecond, double?> value, double? top, Metric metric)
    {
        if (session.Timeline.All(s => value(s) is null))
        {
            return null;
        }

        // Sizes are drawn as bytes, so that the top of the scale is a round number.
        (double factor, ValueKind kind) = metric.Unit switch
        {
            MetricUnit.Megabytes => (1024 * 1024, ValueKind.Bytes),
            MetricUnit.MegabytesPerSecond => (1024 * 1024, ValueKind.Rate),
            MetricUnit.KilobytesPerSecond => (1024, ValueKind.Rate),
            _ => (1.0, ValueKind.Percent),
        };
        DateTimeOffset At(double second) => session.StartedAt.AddSeconds(second);
        return new ChartData([.. session.Timeline.Select(s => new ChartPoint(At(s.Second + 0.5), s.Counts ? value(s) * factor : null))], At(0), At(Math.Max(1, session.Timeline.Count)), TimeSpan.FromSeconds(3), top, kind)
        {
            Moment = at => "at " + SessionRow.Clock((at - session.StartedAt).TotalSeconds),
            Show = kind == ValueKind.Percent ? metric.Show : null,
        };
    }
}
