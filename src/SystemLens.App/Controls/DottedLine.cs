using System.Windows;
using System.Windows.Media;

namespace SystemLens.App.Controls;

/// <summary>The underline of an explainable term. Unlike Line, it asks for no width, so it never stretches the term.</summary>
public sealed class DottedLine : FrameworkElement
{
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(DottedLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(0, 1);

    protected override void OnRender(DrawingContext drawingContext) =>
        drawingContext.DrawLine(new Pen(Stroke, 1) { DashStyle = new DashStyle([1.5, 2.5], 0) }, new Point(0, 0.5), new Point(ActualWidth, 0.5));
}
