using System.Windows;
using System.Windows.Media;

namespace SystemLens.App.Controls;

/// <summary>A thin bar showing a share from 0 to 1.</summary>
public sealed class ShareBar : FrameworkElement
{
    public static readonly DependencyProperty ShareProperty = DependencyProperty.Register(nameof(Share), typeof(double), typeof(ShareBar), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(ShareBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(ShareBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public ShareBar()
    {
        Height = 6;
        SetResourceReference(FillProperty, "Measure");
        SetResourceReference(TrackProperty, "Track");
    }

    public double Share { get => (double)GetValue(ShareProperty); set => SetValue(ShareProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double r = ActualHeight / 2;
        drawingContext.DrawRoundedRectangle(Track, null, new Rect(0, 0, ActualWidth, ActualHeight), r, r);
        double width = Math.Clamp(Share, 0, 1) * ActualWidth;
        if (width > 0)
        {
            drawingContext.DrawRoundedRectangle(Fill, null, new Rect(0, 0, Math.Max(width, ActualHeight), ActualHeight), r, r);
        }
    }
}
