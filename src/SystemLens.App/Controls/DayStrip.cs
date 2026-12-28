using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SystemLens.App.Controls;

public sealed record DayCount(DateOnly Day, int Problems, int Changes);

/// <summary>One column for each day: problems above the line and changes below it. Clicking a day selects it. The table below holds the same for the keyboard.</summary>
public sealed class DayStrip : FrameworkElement
{
    public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(nameof(Days), typeof(IReadOnlyList<DayCount>), typeof(DayStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectedDayProperty = DependencyProperty.Register(nameof(SelectedDay), typeof(DateOnly?), typeof(DayStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty ProblemBrushProperty = DependencyProperty.Register(nameof(ProblemBrush), typeof(Brush), typeof(DayStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ChangeBrushProperty = DependencyProperty.Register(nameof(ChangeBrush), typeof(Brush), typeof(DayStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(nameof(LineBrush), typeof(Brush), typeof(DayStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectionBrushProperty = DependencyProperty.Register(nameof(SelectionBrush), typeof(Brush), typeof(DayStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>More than this on one day is drawn as this many, so that one bad day does not flatten the others.</summary>
    private const int Tallest = 6;

    public DayStrip()
    {
        Height = 56;
        Cursor = Cursors.Hand;
        SetResourceReference(ProblemBrushProperty, "Attention");
        SetResourceReference(ChangeBrushProperty, "Measure");
        SetResourceReference(LineBrushProperty, "ControlLine");
        SetResourceReference(SelectionBrushProperty, "Hover");
    }

    public IReadOnlyList<DayCount>? Days { get => (IReadOnlyList<DayCount>?)GetValue(DaysProperty); set => SetValue(DaysProperty, value); }
    public DateOnly? SelectedDay { get => (DateOnly?)GetValue(SelectedDayProperty); set => SetValue(SelectedDayProperty, value); }
    public Brush? ProblemBrush { get => (Brush?)GetValue(ProblemBrushProperty); set => SetValue(ProblemBrushProperty, value); }
    public Brush? ChangeBrush { get => (Brush?)GetValue(ChangeBrushProperty); set => SetValue(ChangeBrushProperty, value); }
    public Brush? LineBrush { get => (Brush?)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }
    public Brush? SelectionBrush { get => (Brush?)GetValue(SelectionBrushProperty); set => SetValue(SelectionBrushProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // Makes the gaps react to the mouse too.
        if (Days is not { Count: > 0 } days)
        {
            return;
        }

        double column = ActualWidth / days.Count;
        double bar = Math.Clamp(column * 0.5, 3, 14);
        double middle = Math.Round(ActualHeight / 2);
        double step = (middle - 2) / Tallest;
        for (int i = 0; i < days.Count; i++)
        {
            if (days[i].Day == SelectedDay)
            {
                drawingContext.DrawRectangle(SelectionBrush, null, new Rect(i * column, 0, column, ActualHeight));
            }

            double left = (i * column) + ((column - bar) / 2);
            double up = Math.Min(days[i].Problems, Tallest) * step;
            double down = Math.Min(days[i].Changes, Tallest) * step;
            if (up > 0)
            {
                drawingContext.DrawRectangle(ProblemBrush, null, new Rect(left, middle - 1 - up, bar, up));
            }

            if (down > 0)
            {
                drawingContext.DrawRectangle(ChangeBrush, null, new Rect(left, middle + 1, bar, down));
            }
        }

        drawingContext.DrawRectangle(LineBrush, null, new Rect(0, middle - 0.5, ActualWidth, 1));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        ToolTip = At(e) is { } day ? $"{day.Day.ToString("d MMM", CultureInfo.CurrentCulture)}: {Core.Formatting.Format.Plural(day.Problems, "problem", "problems")}, {Core.Formatting.Format.Plural(day.Changes, "change", "changes")}" : null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (At(e) is { } day)
        {
            SetCurrentValue(SelectedDayProperty, day.Day);
            e.Handled = true;
        }
    }

    private DayCount? At(MouseEventArgs e) =>
        Days is { Count: > 0 } days && ActualWidth > 0 ? days[Math.Clamp((int)(e.GetPosition(this).X / ActualWidth * days.Count), 0, days.Count - 1)] : null;
}
