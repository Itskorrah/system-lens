using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SystemLens.Core.Formatting;

namespace SystemLens.App.Controls;

public enum ValueKind { Percent, Rate, Bytes }

public readonly record struct ChartPoint(DateTimeOffset At, double? Value);

/// <param name="MaximumGap">A longer pause between points is drawn as a break, never bridged with a line.</param>
/// <param name="Maximum">Top of the scale. Null fits the data.</param>
public sealed record ChartData(IReadOnlyList<ChartPoint> Points, DateTimeOffset From, DateTimeOffset To, TimeSpan MaximumGap, double? Maximum, ValueKind Kind)
{
    /// <summary>How the readout names a moment. Null uses the time of day.</summary>
    public Func<DateTimeOffset, string>? Moment { get; init; }

    /// <summary>How a value reads. Null uses the kind.</summary>
    public Func<double, string>? Show { get; init; }
}

/// <summary>One measure over time, with a value readout under the pointer.</summary>
public sealed class LineChart : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(ChartData), typeof(LineChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = Brush(nameof(Stroke));
    public static readonly DependencyProperty GridBrushProperty = Brush(nameof(GridBrush));
    public static readonly DependencyProperty TextBrushProperty = Brush(nameof(TextBrush));
    public static readonly DependencyProperty SurfaceProperty = Brush(nameof(Surface));
    public static readonly DependencyProperty ShowScaleProperty = DependencyProperty.Register(nameof(ShowScale), typeof(bool), typeof(LineChart), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Typeface LabelFace = AppFont.Text;
    private double? _pointer;

    public LineChart()
    {
        SetResourceReference(StrokeProperty, "Measure");
        SetResourceReference(GridBrushProperty, "Line");
        SetResourceReference(TextBrushProperty, "InkFaint");
        SetResourceReference(SurfaceProperty, "Surface");
    }

    public ChartData? Data { get => (ChartData?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush? GridBrush { get => (Brush?)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public Brush? TextBrush { get => (Brush?)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush? Surface { get => (Brush?)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }
    /// <summary>Off for small charts beside a reading that already gives the number.</summary>
    public bool ShowScale { get => (bool)GetValue(ShowScaleProperty); set => SetValue(ShowScaleProperty, value); }

    /// <summary>Rounds a maximum up to 1, 2 or 5 times a power of ten (of 1024 for bytes), so the scale does not jitter.</summary>
    internal static double NiceMaximum(double value, ValueKind kind)
    {
        double floor = kind == ValueKind.Percent ? 1 : 1024;
        if (value <= floor)
        {
            return floor;
        }

        double unit = kind == ValueKind.Percent ? 1 : Math.Pow(1024, Math.Floor(Math.Log(value, 1024)));
        double scaled = value / unit;
        double power = Math.Pow(10, Math.Floor(Math.Log10(scaled)));
        double step = scaled / power;
        double nice = step <= 1 ? 1 : step <= 2 ? 2 : step <= 5 ? 5 : 10;
        return Math.Min(nice * power, kind == ValueKind.Percent ? double.MaxValue : 1024) * unit;
    }

    private static string Describe(double value, ChartData data) => data.Show?.Invoke(value) ?? Describe(value, data.Kind);

    internal static string Describe(double value, ValueKind kind) => kind switch
    {
        ValueKind.Percent => Format.Percent(value),
        ValueKind.Rate => Format.Rate(value),
        _ => Format.Bytes((long)value),
    };

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (Data is not { } data || width < 8 || height < 8 || Stroke is null || GridBrush is null)
        {
            return;
        }

        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height)); // Makes the whole area hoverable.
        double top = ShowScale ? 16 : 2;
        double bottom = height - 1;
        double maximum = data.Maximum ?? NiceMaximum(data.Points.Max(p => p.Value) ?? 0, data.Kind);
        double span = (data.To - data.From).TotalSeconds;
        if (span <= 0 || maximum <= 0)
        {
            return;
        }

        double X(DateTimeOffset at) => (at - data.From).TotalSeconds / span * width;
        double Y(double value) => bottom - (Math.Clamp(value / maximum, 0, 1) * (bottom - top));

        var grid = new Pen(GridBrush, 1);
        foreach (double share in ShowScale ? new[] { 0, 0.5, 1 } : [0d])
        {
            double y = Math.Round(Y(maximum * share)) + 0.5;
            drawingContext.DrawLine(grid, new Point(0, y), new Point(width, y));
        }

        if (ShowScale)
        {
            drawingContext.DrawText(Label(Describe(maximum, data)), new Point(0, 0));
        }

        DrawSeries(drawingContext, data, X, Y, bottom);
        DrawReadout(drawingContext, data, X, Y, width, top, bottom);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _pointer = e.GetPosition(this).X;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _pointer = null;
        InvalidateVisual();
    }

    private static DependencyProperty Brush(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(LineChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private void DrawSeries(DrawingContext drawingContext, ChartData data, Func<DateTimeOffset, double> x, Func<double, double> y, double bottom)
    {
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (StreamGeometryContext lineContext = line.Open())
        using (StreamGeometryContext areaContext = area.Open())
        {
            var run = new List<Point>();
            DateTimeOffset? last = null;
            foreach (ChartPoint point in data.Points)
            {
                if (point.Value is not { } value || (last is { } l && point.At - l > data.MaximumGap))
                {
                    Flush();
                }

                if (point.Value is { } v)
                {
                    run.Add(new Point(x(point.At), y(v)));
                    last = point.At;
                }
            }

            Flush();

            void Flush()
            {
                if (run.Count > 1)
                {
                    lineContext.BeginFigure(run[0], false, false);
                    lineContext.PolyLineTo(run.Skip(1).ToList(), true, true);
                    areaContext.BeginFigure(new Point(run[0].X, bottom), true, true);
                    areaContext.PolyLineTo(run, false, false);
                    areaContext.LineTo(new Point(run[^1].X, bottom), false, false);
                }

                run.Clear();
            }
        }

        line.Freeze();
        area.Freeze();
        drawingContext.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
        drawingContext.PushOpacity(0.12);
        drawingContext.DrawGeometry(Stroke, null, area);
        drawingContext.Pop();
        drawingContext.DrawGeometry(null, new Pen(Stroke, 1.75) { LineJoin = PenLineJoin.Round }, line);
        drawingContext.Pop();
    }

    private void DrawReadout(DrawingContext drawingContext, ChartData data, Func<DateTimeOffset, double> x, Func<double, double> y, double width, double top, double bottom)
    {
        if (_pointer is not { } pointer || data.Points.Where(p => p.Value is not null).ToList() is not { Count: > 0 } known)
        {
            return;
        }

        ChartPoint nearest = known.MinBy(p => Math.Abs(x(p.At) - pointer));
        double px = x(nearest.At);
        if (Math.Abs(px - pointer) > 24)
        {
            return; // The pointer is over a gap.
        }

        drawingContext.DrawLine(new Pen(TextBrush, 1), new Point(Math.Round(px) + 0.5, top), new Point(Math.Round(px) + 0.5, bottom));
        drawingContext.DrawEllipse(Stroke, new Pen(Surface, 2), new Point(px, y(nearest.Value!.Value)), 4.5, 4.5);
        string when = data.Moment is { } moment ? moment(nearest.At)
            : data.To - data.From > TimeSpan.FromMinutes(10)
            ? nearest.At.LocalDateTime.ToString("ddd HH:mm", CultureInfo.CurrentCulture)
            : Format.Ago(nearest.At, data.To) is "just now" or null ? nearest.At.LocalDateTime.ToString("HH:mm:ss", CultureInfo.CurrentCulture) : Format.Ago(nearest.At, data.To);
        FormattedText text = Label(Describe(nearest.Value.Value, data) + "  " + when);
        double tx = Math.Clamp(px - (text.Width / 2), 0, Math.Max(0, width - text.Width));
        drawingContext.DrawRectangle(Surface, null, new Rect(tx - 4, 0, text.Width + 8, text.Height));
        drawingContext.DrawText(text, new Point(tx, 0));
    }

    private FormattedText Label(string text) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LabelFace, 11, TextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
