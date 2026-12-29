using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SystemLens.App.Controls;

/// <param name="Readout">Shown while the pointer is near the dot.</param>
/// <param name="IsHollow">Something held the value back, so it cannot be compared with the others.</param>
public readonly record struct TrendPoint(double Value, string Readout, bool IsHollow);

/// <param name="Before">The number of the point that comes right after the mark.</param>
/// <param name="Name">One or two characters that the list below the chart explains.</param>
public readonly record struct TrendMark(int Before, string Name);

/// <param name="Show">Writes a value of the scale.</param>
public sealed record TrendData(IReadOnlyList<TrendPoint> Points, IReadOnlyList<TrendMark> Marks, Func<double, string> Show, string First, string Last);

/// <summary>One dot for each session, side by side in order, with marks where something changed in between.</summary>
public sealed class TrendChart : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(TrendData), typeof(TrendChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty StrokeProperty = Brush("Stroke");
    private static readonly DependencyProperty GridBrushProperty = Brush("GridBrush");
    private static readonly DependencyProperty TextBrushProperty = Brush("TextBrush");
    private static readonly DependencyProperty SurfaceProperty = Brush("Surface");
    private static readonly DependencyProperty MarkBrushProperty = Brush("MarkBrush");
    private double? _pointer;

    public TrendChart()
    {
        SetResourceReference(StrokeProperty, "Measure");
        SetResourceReference(GridBrushProperty, "Line");
        SetResourceReference(TextBrushProperty, "InkFaint");
        SetResourceReference(SurfaceProperty, "Surface");
        SetResourceReference(MarkBrushProperty, "Accent");
    }

    public TrendData? Data { get => (TrendData?)GetValue(DataProperty); set => SetValue(DataProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (Data is not { Points.Count: > 0 } data || width < 60 || height < 70)
        {
            return;
        }

        var stroke = (Brush)GetValue(StrokeProperty);
        var grid = new Pen((Brush)GetValue(GridBrushProperty), 1);
        var marked = (Brush)GetValue(MarkBrushProperty);
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height)); // Makes the whole area hoverable.
        const double top = 34;
        double bottom = height - 20;
        (double low, double high) = Scale(data);
        double step = width / data.Points.Count;
        Point At(int i) => new((i + 0.5) * step, bottom - ((data.Points[i].Value - low) / (high - low) * (bottom - top)));

        foreach (double y in new[] { top, bottom })
        {
            drawingContext.DrawLine(grid, new Point(0, Math.Round(y) + 0.5), new Point(width, Math.Round(y) + 0.5));
        }

        var dashed = new Pen(marked, 1) { DashStyle = new DashStyle([3, 3], 0) };
        double free = double.NegativeInfinity;
        foreach (TrendMark mark in data.Marks)
        {
            double x = Math.Round(mark.Before * step) + 0.5;
            drawingContext.DrawLine(dashed, new Point(x, 16), new Point(x, bottom));
            FormattedText name = Label(mark.Name);
            double left = Math.Clamp(x - (name.Width / 2), 0, width - name.Width);
            if (left > free)
            {
                drawingContext.DrawText(name, new Point(left, 1));
                free = left + name.Width + 4;
            }
        }

        var line = new StreamGeometry();
        using (StreamGeometryContext path = line.Open())
        {
            path.BeginFigure(At(0), false, false);
            path.PolyLineTo([.. Enumerable.Range(1, data.Points.Count - 1).Select(At)], true, true);
        }

        line.Freeze();
        drawingContext.DrawGeometry(null, new Pen((Brush)GetValue(GridBrushProperty), 1.5), line);
        int? under = _pointer is { } pointer ? Math.Clamp((int)(pointer / step), 0, data.Points.Count - 1) : null;
        double size = Math.Clamp(step / 5, 1.5, 4);
        for (int i = 0; i < data.Points.Count; i++)
        {
            double radius = under == i ? size + 2 : size;
            bool hollow = data.Points[i].IsHollow;
            drawingContext.DrawEllipse(hollow ? (Brush)GetValue(SurfaceProperty) : stroke, hollow ? new Pen(stroke, 1.5) : null, At(i), radius, radius);
        }

        foreach ((double y, double value) in new[] { (top, high), (bottom, low) })
        {
            FormattedText label = Label(data.Show(value));
            drawingContext.DrawRectangle((Brush)GetValue(SurfaceProperty), null, new Rect(0, y - label.Height - 1, label.Width + 4, label.Height)); // A mark may run through here.
            drawingContext.DrawText(label, new Point(0, y - label.Height - 1));
        }

        FormattedText last = Label(data.Last);
        drawingContext.DrawText(Label(data.First), new Point(0, bottom + 4));
        drawingContext.DrawText(last, new Point(width - last.Width, bottom + 4));
        if (under is { } index)
        {
            FormattedText readout = Label(data.Points[index].Readout);
            double x = Math.Clamp(At(index).X - (readout.Width / 2), 0, Math.Max(0, width - readout.Width));
            drawingContext.DrawRectangle((Brush)GetValue(SurfaceProperty), null, new Rect(x - 4, 0, readout.Width + 8, readout.Height + 2));
            drawingContext.DrawText(readout, new Point(x, 1));
        }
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

    /// <summary>Small differences stay small: the scale never shows less than a fifth of the values' own size.</summary>
    internal static (double Low, double High) Scale(TrendData data)
    {
        double low = data.Points.Min(p => p.Value);
        double high = data.Points.Max(p => p.Value);
        double least = Math.Max(Math.Abs(high) * 0.2, 1e-6);
        double room = Math.Max((high - low) * 0.1, (least - (high - low)) / 2);
        return (low >= 0 ? Math.Max(0, low - room) : low - room, high + room);
    }

    private static DependencyProperty Brush(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(TrendChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private FormattedText Label(string text) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, AppFont.Text, 11, (Brush)GetValue(TextBrushProperty), VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
