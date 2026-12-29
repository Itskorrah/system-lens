using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SystemLens.App.Controls;

/// <param name="Readout">Shown while the pointer is over the bar.</param>
public readonly record struct Bar(double Value, string Readout);

/// <param name="At">Where on the width, from 0 to 1.</param>
public readonly record struct BarMark(double At, string Text);

/// <param name="Top">Names the top of the scale.</param>
public sealed record BarChartData(IReadOnlyList<Bar> Bars, IReadOnlyList<BarMark> Marks, string Top);

/// <summary>How something is spread, as bars side by side. A bar that is not zero stays visible, however small it is.</summary>
public sealed class BarChart : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(BarChartData), typeof(BarChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty StrokeProperty = Brush("Stroke");
    private static readonly DependencyProperty GridBrushProperty = Brush("GridBrush");
    private static readonly DependencyProperty TextBrushProperty = Brush("TextBrush");
    private static readonly DependencyProperty SurfaceProperty = Brush("Surface");
    private static readonly Typeface LabelFace = AppFont.Text;
    private double? _pointer;

    public BarChart()
    {
        SetResourceReference(StrokeProperty, "Measure");
        SetResourceReference(GridBrushProperty, "Line");
        SetResourceReference(TextBrushProperty, "InkFaint");
        SetResourceReference(SurfaceProperty, "Surface");
    }

    public BarChartData? Data { get => (BarChartData?)GetValue(DataProperty); set => SetValue(DataProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (Data is not { Bars.Count: > 0 } data || width < 40 || height < 50)
        {
            return;
        }

        var stroke = (Brush)GetValue(StrokeProperty);
        var grid = new Pen((Brush)GetValue(GridBrushProperty), 1);
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height)); // Makes the whole area hoverable.
        const double top = 18;
        double bottom = height - 18;
        foreach (double y in new[] { top, bottom })
        {
            drawingContext.DrawLine(grid, new Point(0, Math.Round(y) + 0.5), new Point(width, Math.Round(y) + 0.5));
        }

        double step = width / data.Bars.Count;
        double gap = step > 5 ? 1 : 0;
        double maximum = Math.Max(data.Bars.Max(b => b.Value), double.Epsilon);
        int? under = _pointer is { } pointer ? Math.Clamp((int)(pointer / step), 0, data.Bars.Count - 1) : null;
        for (int i = 0; i < data.Bars.Count; i++)
        {
            if (data.Bars[i].Value > 0)
            {
                double tall = Math.Max(2, data.Bars[i].Value / maximum * (bottom - top));
                drawingContext.PushOpacity(under is null || under == i ? 1 : 0.45);
                drawingContext.DrawRectangle(stroke, null, new Rect(i * step, bottom - tall, Math.Max(1, step - gap), tall));
                drawingContext.Pop();
            }
        }

        double free = double.NegativeInfinity;
        foreach (BarMark mark in data.Marks)
        {
            FormattedText text = Label(mark.Text);
            double x = Math.Clamp((mark.At * width) - (text.Width / 2), 0, Math.Max(0, width - text.Width));
            if (x < free)
            {
                continue; // Two labels on top of each other help nobody.
            }

            free = x + text.Width + 10;
            drawingContext.DrawLine(grid, new Point(mark.At * width, bottom), new Point(mark.At * width, bottom + 3));
            drawingContext.DrawText(text, new Point(x, bottom + 3));
        }

        FormattedText heading = Label(under is { } index ? data.Bars[index].Readout : data.Top);
        double at = under is { } i2 ? Math.Clamp((i2 * step) - (heading.Width / 2), 0, Math.Max(0, width - heading.Width)) : 0;
        drawingContext.DrawRectangle((Brush)GetValue(SurfaceProperty), null, new Rect(at, 0, heading.Width + 4, heading.Height));
        drawingContext.DrawText(heading, new Point(at, 0));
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
        DependencyProperty.Register(name, typeof(Brush), typeof(BarChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private FormattedText Label(string text) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LabelFace, 11, (Brush)GetValue(TextBrushProperty), VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
