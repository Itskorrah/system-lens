using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace SystemLens.App.Controls;

/// <param name="Normal">How far the average of the second group may be from the first by chance. Null while there is no answer.</param>
public sealed record RunDotsData(IReadOnlyList<double> Before, IReadOnlyList<double> After, double? Normal, Func<double, string> Show);

/// <summary>
/// Every run as one dot, the runs before a change above those after it, on one scale. A line marks each average, and a band shows
/// where the second one would lie by chance. So the eye sees the same as the calculation.
/// </summary>
public sealed class RunDots : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(RunDotsData), typeof(RunDots), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => Describe((RunDots)d, (RunDotsData?)e.NewValue)));
    public static readonly DependencyProperty BeforeBrushProperty = Brush(nameof(BeforeBrush));
    public static readonly DependencyProperty AfterBrushProperty = Brush(nameof(AfterBrush));
    public static readonly DependencyProperty BandBrushProperty = Brush(nameof(BandBrush));
    public static readonly DependencyProperty LineBrushProperty = Brush(nameof(LineBrush));
    public static readonly DependencyProperty TextBrushProperty = Brush(nameof(TextBrush));

    private const double Label = 50, Lane = 26, Axis = 20, Dot = 4.5;

    public RunDots()
    {
        Height = (Lane * 2) + Axis;
        SetResourceReference(BeforeBrushProperty, "Measure");
        SetResourceReference(AfterBrushProperty, "AccentInk");
        SetResourceReference(BandBrushProperty, "Track");
        SetResourceReference(LineBrushProperty, "Line");
        SetResourceReference(TextBrushProperty, "InkMuted");
    }

    public RunDotsData? Data { get => (RunDotsData?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Brush? BeforeBrush { get => (Brush?)GetValue(BeforeBrushProperty); set => SetValue(BeforeBrushProperty, value); }
    public Brush? AfterBrush { get => (Brush?)GetValue(AfterBrushProperty); set => SetValue(AfterBrushProperty, value); }
    public Brush? BandBrush { get => (Brush?)GetValue(BandBrushProperty); set => SetValue(BandBrushProperty, value); }
    public Brush? LineBrush { get => (Brush?)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }
    public Brush? TextBrush { get => (Brush?)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Data is not { } data || ActualWidth < Label + 60)
        {
            return;
        }

        Text(drawingContext, "Before", 0, Lane / 2);
        Text(drawingContext, "After", 0, Lane * 1.5);
        double[] all = [.. data.Before, .. data.After];
        if (all.Length == 0)
        {
            return;
        }

        double? middle = data.Before.Count > 0 && data.Normal is not null ? data.Before.Average() : null;
        double low = all.Min(), high = all.Max();
        if (middle is { } m)
        {
            (low, high) = (Math.Min(low, m - data.Normal!.Value), Math.Max(high, m + data.Normal.Value));
        }

        double room = high > low ? (high - low) * 0.08 : Math.Max(Math.Abs(high) * 0.1, 1e-9);
        bool neverNegative = low >= 0;
        (low, high) = (low - room, high + room);
        low = neverNegative ? Math.Max(0, low) : low;
        double X(double value) => Label + Dot + ((value - low) / (high - low) * (ActualWidth - Label - (2 * Dot)));

        if (middle is { } centre)
        {
            double left = X(Math.Max(low, centre - data.Normal!.Value)), right = X(Math.Min(high, centre + data.Normal.Value));
            drawingContext.DrawRoundedRectangle(BandBrush, null, new Rect(left, Lane + 3, Math.Max(0, right - left), Lane - 6), 3, 3);
        }

        drawingContext.DrawRectangle(LineBrush, null, new Rect(Label, Lane * 2, ActualWidth - Label, 1));
        Row(data.Before, 0, BeforeBrush);
        Row(data.After, Lane, AfterBrush);
        Text(drawingContext, data.Show(low + (neverNegative && low == 0 ? 0 : room)), Label, (Lane * 2) + (Axis / 2));
        Text(drawingContext, data.Show(high - room), ActualWidth, (Lane * 2) + (Axis / 2), fromRight: true);

        void Row(IReadOnlyList<double> values, double top, Brush? brush)
        {
            if (values.Count == 0)
            {
                return;
            }

            drawingContext.DrawRectangle(brush, null, new Rect(X(values.Average()) - 1, top + 3, 2, Lane - 6));
            drawingContext.PushOpacity(0.75);
            foreach (double value in values)
            {
                drawingContext.DrawEllipse(brush, null, new Point(X(value), top + (Lane / 2)), Dot, Dot);
            }

            drawingContext.Pop();
        }
    }

    private static DependencyProperty Brush(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(RunDots), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static void Describe(RunDots dots, RunDotsData? data) => AutomationProperties.SetName(dots, data is null ? ""
        : $"Before: {string.Join(", ", data.Before.Select(data.Show))}. After: {(data.After.Count == 0 ? "no runs yet" : string.Join(", ", data.After.Select(data.Show)))}");

    private void Text(DrawingContext drawingContext, string text, double x, double middle, bool fromRight = false)
    {
        var shaped = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, AppFont.Text, 11, TextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawingContext.DrawText(shaped, new Point(fromRight ? x - shaped.Width : x, middle - (shaped.Height / 2)));
    }
}
