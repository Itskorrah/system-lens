using System.Windows;
using System.Windows.Controls;

namespace SystemLens.App.Controls;

/// <summary>Cards of one width in as many columns as fit. The cards of a row share the height of the tallest one.</summary>
public sealed class CardPanel : Panel
{
    public static readonly DependencyProperty NarrowestProperty = DependencyProperty.Register(nameof(Narrowest), typeof(double), typeof(CardPanel), new FrameworkPropertyMetadata(236.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>A column is at least this wide, unless the whole panel is narrower.</summary>
    public double Narrowest { get => (double)GetValue(NarrowestProperty); set => SetValue(NarrowestProperty, value); }

    private const double Gap = 10;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? Narrowest * 3 : availableSize.Width;
        var cell = new Size(CellWidth(width, out _), double.PositiveInfinity);
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(cell);
        }

        return new Size(width, Math.Max(0, Rows(width).Sum(r => r.Height + Gap) - Gap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double cell = CellWidth(finalSize.Width, out _), top = 0;
        foreach ((UIElement[] row, double height) in Rows(finalSize.Width))
        {
            for (int i = 0; i < row.Length; i++)
            {
                row[i].Arrange(new Rect(i * (cell + Gap), top, cell, height));
            }

            top += height + Gap;
        }

        return finalSize;
    }

    private double CellWidth(double width, out int columns)
    {
        columns = Math.Max(1, (int)((width + Gap) / (Narrowest + Gap)));
        return Math.Max(0, (width - (columns - 1) * Gap) / columns);
    }

    private IEnumerable<(UIElement[] Cards, double Height)> Rows(double width)
    {
        _ = CellWidth(width, out int columns);
        return InternalChildren.Cast<UIElement>().Chunk(columns).Select(row => (row, row.Max(c => c.DesiredSize.Height)));
    }
}
