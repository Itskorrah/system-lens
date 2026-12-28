using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SystemLens.App.Controls;

/// <param name="Counts">False while another app was in front.</param>
public readonly record struct FrameChartSecond(bool Counts, double? Average, double? Longest);

/// <param name="Typical">The middle frame time, which sets the scale so that one long frame does not flatten the rest.</param>
public sealed record FrameChartData(IReadOnlyList<FrameChartSecond> Seconds, double Typical)
{
    /// <summary>Set when two charts must share a scale. Otherwise the data decides.</summary>
    public double? Top { get; init; }
}

/// <summary>
/// Frame times of a session. The line is the average of each second, and a bar reaches up to its longest frame.
/// Time that does not count is left empty between two marks.
/// </summary>
public sealed class FrameChart : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(FrameChartData), typeof(FrameChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty StrokeProperty = Brush("Stroke");
    private static readonly DependencyProperty GridBrushProperty = Brush("GridBrush");
    private static readonly DependencyProperty TextBrushProperty = Brush("TextBrush");
    private static readonly DependencyProperty SurfaceProperty = Brush("Surface");
    private static readonly DependencyProperty MarkProperty = Brush("Mark");
    private static readonly Typeface LabelFace = new("Segoe UI");
    private static readonly double[] Tops = [5, 10, 20, 30, 40, 50, 80, 100, 150, 200, 300, 500, 1000];
    private double? _pointer;

    public FrameChart()
    {
        SetResourceReference(StrokeProperty, "Accent");
        SetResourceReference(GridBrushProperty, "Line");
        SetResourceReference(TextBrushProperty, "InkFaint");
        SetResourceReference(SurfaceProperty, "Surface");
        SetResourceReference(MarkProperty, "Attention");
    }

    public FrameChartData? Data { get => (FrameChartData?)GetValue(DataProperty); set => SetValue(DataProperty, value); }

    /// <summary>At least four typical frames, so that a stutter has room, and never more than the longest frame needs.</summary>
    internal static double Top(FrameChartData data)
    {
        if (data.Top is { } fixedTop)
        {
            return fixedTop;
        }

        double longest = data.Seconds.Max(s => s.Longest) ?? 0;
        double slowestSecond = data.Seconds.Max(s => s.Average) ?? 0;
        double wanted = Math.Max(slowestSecond, Math.Min(longest, data.Typical * 4));
        return Tops.FirstOrDefault(t => t >= wanted * 1.05, Tops[^1]);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (Data is not { Seconds.Count: > 0 } data || width < 40 || height < 40)
        {
            return;
        }

        var stroke = (Brush)GetValue(StrokeProperty);
        var gridBrush = (Brush)GetValue(GridBrushProperty);
        var mark = (Brush)GetValue(MarkProperty);
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height)); // Makes the whole area hoverable.
        const double top = 18;
        double bottom = height - 18;
        double maximum = Top(data);
        double step = width / data.Seconds.Count;
        double X(int second) => (second + 0.5) * step;
        double Y(double milliseconds) => bottom - (Math.Clamp(milliseconds / maximum, 0, 1) * (bottom - top));

        var grid = new Pen(gridBrush, 1);
        foreach (double share in new[] { 0, 0.5, 1 })
        {
            double y = Math.Round(Y(maximum * share)) + 0.5;
            drawingContext.DrawLine(grid, new Point(0, y), new Point(width, y));
        }

        drawingContext.DrawText(Label($"{maximum:0} ms"), new Point(0, 0));
        drawingContext.DrawText(Label("0:00"), new Point(0, bottom + 3));
        FormattedText end = Label(Clock(data.Seconds.Count));
        drawingContext.DrawText(end, new Point(width - end.Width, bottom + 3));

        // Bars first, so that the line stays on top. With more seconds than pixels, each column shows the longest frame of its seconds.
        // All bars are one shape, because a see-through layer for each of them would be slow to draw.
        var bars = new StreamGeometry();
        int perColumn = Math.Max(1, (int)Math.Ceiling(1.5 / step));
        using (StreamGeometryContext context = bars.Open())
        {
            for (int from = 0; from < data.Seconds.Count; from += perColumn)
            {
                double? longest = null;
                double? shortest = null;
                for (int i = from; i < Math.Min(from + perColumn, data.Seconds.Count); i++)
                {
                    longest = data.Seconds[i].Longest is { } l ? Math.Max(l, longest ?? l) : longest;
                    shortest = data.Seconds[i].Average is { } a ? Math.Min(a, shortest ?? a) : shortest;
                }

                if (longest is not { } high || shortest is not { } low)
                {
                    continue;
                }

                double x = X(from);
                context.BeginFigure(new Point(x, Y(low)), false, false);
                context.LineTo(new Point(x, Y(high)), true, false);
                if (high > maximum)
                {
                    drawingContext.DrawRectangle(mark, null, new Rect(x - 1.5, top - 5, 3, 4)); // It goes on beyond the top.
                }
            }
        }

        bars.Freeze();
        drawingContext.PushOpacity(0.35);
        drawingContext.DrawGeometry(null, new Pen(stroke, Math.Clamp(step * 0.6, 1, 4)), bars);
        drawingContext.Pop();

        var line = new StreamGeometry();
        using (StreamGeometryContext context = line.Open())
        {
            bool open = false;
            for (int i = 0; i < data.Seconds.Count; i++)
            {
                if (data.Seconds[i].Average is not { } average)
                {
                    open = false;
                }
                else if (open)
                {
                    context.LineTo(new Point(X(i), Y(average)), true, true);
                }
                else
                {
                    context.BeginFigure(new Point(X(i), Y(average)), false, false);
                    open = true;
                }
            }
        }

        line.Freeze();
        drawingContext.DrawGeometry(null, new Pen(stroke, 1.75) { LineJoin = PenLineJoin.Round }, line);
        DrawReadout(drawingContext, data, step, width, top, bottom);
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
        DependencyProperty.Register(name, typeof(Brush), typeof(FrameChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static string Clock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

    private void DrawReadout(DrawingContext drawingContext, FrameChartData data, double step, double width, double top, double bottom)
    {
        if (_pointer is not { } pointer)
        {
            return;
        }

        int second = Math.Clamp((int)(pointer / step), 0, data.Seconds.Count - 1);
        FrameChartSecond at = data.Seconds[second];
        string text = "at " + Clock(second) + "  " + (at is { Average: { } average, Longest: { } longest }
            ? $"{average.ToString("0.0", CultureInfo.CurrentCulture)} ms on average, longest {longest.ToString("0.0", CultureInfo.CurrentCulture)} ms"
            : at.Counts ? "no frames" : "not in front");
        double x = Math.Round((second + 0.5) * step) + 0.5;
        drawingContext.DrawLine(new Pen((Brush)GetValue(TextBrushProperty), 1), new Point(x, top), new Point(x, bottom));
        FormattedText label = Label(text);
        double tx = Math.Clamp(x - (label.Width / 2), 0, Math.Max(0, width - label.Width));
        drawingContext.DrawRectangle((Brush)GetValue(SurfaceProperty), null, new Rect(tx - 4, 0, label.Width + 8, label.Height));
        drawingContext.DrawText(label, new Point(tx, 0));
    }

    private FormattedText Label(string text) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LabelFace, 11, (Brush)GetValue(TextBrushProperty), VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
