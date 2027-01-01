using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SystemLens.App.Controls;

/// <param name="Shown">The value as text, such as "12 GB".</param>
/// <param name="Brush">The theme key of the colour. Null takes the next one of <see cref="Breakdown.Colours"/>.</param>
public sealed record BreakdownPart(string Label, double Value, string Shown, string? Brush = null)
{
    public override string ToString() => $"{Label}, {Shown}";
}

/// <summary>One bar that is split into its parts, with a legend that names each of them. For two to eight parts of one whole.</summary>
public sealed class Breakdown : StackPanel
{
    /// <summary>In this order, so that neighbours are easy to tell apart.</summary>
    public static IReadOnlyList<string> Colours { get; } = ["Kind.Applications", "Kind.Archives", "Kind.Development", "Kind.Documents", "Kind.Media", "Kind.GamesAndDiskImages", "Kind.System", "Kind.Other"];

    public static readonly DependencyProperty PartsProperty = DependencyProperty.Register(nameof(Parts), typeof(IEnumerable<BreakdownPart>), typeof(Breakdown), new FrameworkPropertyMetadata(null, (d, _) => ((Breakdown)d).Build()));
    public static readonly DependencyProperty WholeProperty = DependencyProperty.Register(nameof(Whole), typeof(double), typeof(Breakdown), new FrameworkPropertyMetadata(0d, (d, _) => ((Breakdown)d).Build()));

    public IEnumerable<BreakdownPart>? Parts { get => (IEnumerable<BreakdownPart>?)GetValue(PartsProperty); set => SetValue(PartsProperty, value); }

    /// <summary>What a full bar stands for. Zero uses the sum of the parts.</summary>
    public double Whole { get => (double)GetValue(WholeProperty); set => SetValue(WholeProperty, value); }

    private void Build()
    {
        Children.Clear();
        BreakdownPart[] parts = [.. (Parts ?? []).Where(p => p.Value > 0)];
        if (parts.Length == 0)
        {
            return;
        }

        var bar = new Grid { Height = 12, ClipToBounds = true };
        var track = new Border { CornerRadius = new CornerRadius(3) };
        track.SetResourceReference(Border.BackgroundProperty, "Track");
        Grid.SetColumnSpan(track, parts.Length + 1);
        bar.Children.Add(track);
        var legend = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        for (int i = 0; i < parts.Length; i++)
        {
            string colour = parts[i].Brush ?? Colours[i % Colours.Count];
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(parts[i].Value, GridUnitType.Star), MinWidth = 3 });
            var piece = new Rectangle { Margin = new Thickness(0, 0, i < parts.Length - 1 ? 2 : 0, 0), RadiusX = 2, RadiusY = 2, ToolTip = parts[i].ToString() };
            piece.SetResourceReference(Shape.FillProperty, colour);
            Grid.SetColumn(piece, i);
            bar.Children.Add(piece);
            legend.Children.Add(Entry(parts[i], colour));
        }

        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, Whole - parts.Sum(p => p.Value)), GridUnitType.Star) });
        AutomationProperties.SetName(this, string.Join("; ", parts.Select(p => p.ToString())));
        Children.Add(bar);
        Children.Add(legend);
    }

    private static StackPanel Entry(BreakdownPart part, string colour)
    {
        var mark = new Rectangle { Width = 9, Height = 9, RadiusX = 2, RadiusY = 2, VerticalAlignment = VerticalAlignment.Center };
        mark.SetResourceReference(Shape.FillProperty, colour);
        var label = new TextBlock { Text = part.Label, Margin = new Thickness(6, 0, 6, 0) };
        label.SetResourceReference(StyleProperty, "Small");
        var value = new TextBlock { Text = part.Shown };
        value.SetResourceReference(StyleProperty, "Small");
        value.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 4), Children = { mark, label, value } };
    }
}
