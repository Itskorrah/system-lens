using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SystemLens.Core.Formatting;
using SystemLens.Core.Storage;

namespace SystemLens.App.Controls;

public sealed class TreemapCellEventArgs(TreemapCell cell) : EventArgs
{
    public TreemapCell Cell { get; } = cell;
}

/// <summary>
/// Draws the storage map. The list beside it on the page offers the same items to keyboard and screen reader
/// users, so this control handles the pointer only.
/// </summary>
public sealed class TreemapView : FrameworkElement
{
    public static readonly DependencyProperty RootProperty = DependencyProperty.Register(nameof(Root), typeof(DirectoryNode), typeof(TreemapView), new FrameworkPropertyMetadata(null, (d, _) => ((TreemapView)d).Rebuild()));
    public static readonly DependencyProperty InkProperty = ThemeBrush(nameof(Ink));
    public static readonly DependencyProperty SurfaceProperty = ThemeBrush(nameof(Surface));
    public static readonly DependencyProperty AccentProperty = ThemeBrush(nameof(Accent));

    private static readonly Typeface Face = new("Segoe UI");
    private readonly DrawingVisual _map = new();
    private readonly DrawingVisual _hover = new();
    private readonly System.Windows.Controls.ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Relative };
    private IReadOnlyList<TreemapCell> _cells = [];
    private int _hovered = -1;

    public TreemapView()
    {
        AddVisualChild(_map);
        AddVisualChild(_hover);
        ClipToBounds = true;
        SetResourceReference(InkProperty, "Ink");
        SetResourceReference(SurfaceProperty, "Surface");
        SetResourceReference(AccentProperty, "Accent");
        _tip.PlacementTarget = this;
        SizeChanged += (_, _) => Rebuild();
        Unloaded += (_, _) => _tip.IsOpen = false;
    }

    public event EventHandler<TreemapCellEventArgs>? CellSelected;
    public event EventHandler<TreemapCellEventArgs>? CellOpened;

    public DirectoryNode? Root { get => (DirectoryNode?)GetValue(RootProperty); set => SetValue(RootProperty, value); }
    public Brush? Ink { get => (Brush?)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public Brush? Surface { get => (Brush?)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }
    public Brush? Accent { get => (Brush?)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    protected override int VisualChildrenCount => 2;

    protected override Visual GetVisualChild(int index) => index == 0 ? _map : _hover;

    protected override void OnRender(DrawingContext drawingContext) =>
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point at = e.GetPosition(this);
        SetHover(HitTest(at));
        if (_hovered >= 0)
        {
            _tip.Content = Describe(_cells[_hovered]);
            _tip.HorizontalOffset = at.X + 14;
            _tip.VerticalOffset = at.Y + 18;
            _tip.IsOpen = true;
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e) => SetHover(-1);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        int index = HitTest(e.GetPosition(this));
        if (index < 0)
        {
            return;
        }

        var args = new TreemapCellEventArgs(_cells[index]);
        if (e.ClickCount == 2)
        {
            _tip.IsOpen = false;
            CellOpened?.Invoke(this, args);
        }
        else
        {
            CellSelected?.Invoke(this, args);
        }
    }

    private static DependencyProperty ThemeBrush(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(TreemapView), new FrameworkPropertyMetadata(null, (d, _) => ((TreemapView)d).Draw()));

    private static string Describe(TreemapCell cell) => cell.Rest
        ? "Smaller items in " + cell.Directory.FullPath
        : cell.IsFile
            ? $"{Path.Combine(cell.Directory.FullPath, cell.Directory.Files[cell.FileIndex].Name)}\n{Format.Bytes(cell.Bytes)}, {FileCategories.Label(FileCategories.Of(cell.Directory.Files[cell.FileIndex].Name)).ToLower(CultureInfo.CurrentCulture)}"
            : $"{cell.Directory.FullPath}\n{Format.Bytes(cell.Bytes)} in {Format.Plural(cell.Directory.FileCount, "file", "files")}";

    /// <summary>Children come after their folder in the list, so the last match is the innermost.</summary>
    private int HitTest(Point at)
    {
        for (int i = _cells.Count - 1; i >= 0; i--)
        {
            if (_cells[i].Bounds.Contains(at.X, at.Y))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Lays the map out again, for when the folder on show has changed inside.</summary>
    public void Rebuild()
    {
        _cells = Root is null || ActualWidth < 10 || ActualHeight < 10 ? [] : Treemap.Layout(Root, new Box(0, 0, ActualWidth, ActualHeight));
        SetHover(-1);
        Draw();
    }

    private void SetHover(int index)
    {
        if (index < 0)
        {
            _tip.IsOpen = false;
        }

        if (index == _hovered)
        {
            return;
        }

        _hovered = index;
        using DrawingContext drawing = _hover.RenderOpen();
        if (index >= 0 && index < _cells.Count)
        {
            Box b = _cells[index].Bounds;
            drawing.DrawRectangle(null, new Pen(Accent, 2), new Rect(b.X + 1, b.Y + 1, Math.Max(0, b.Width - 2), Math.Max(0, b.Height - 2)));
        }
    }

    private void Draw()
    {
        using DrawingContext drawing = _map.RenderOpen();
        if (Ink is not SolidColorBrush ink || Surface is not SolidColorBrush surface)
        {
            return;
        }

        // Fills are blended toward the surface so the labels on them stay readable in both themes.
        Color Blend(Color color, double amount) => Color.FromRgb(
            (byte)((color.R * amount) + (surface.Color.R * (1 - amount))),
            (byte)((color.G * amount) + (surface.Color.G * (1 - amount))),
            (byte)((color.B * amount) + (surface.Color.B * (1 - amount))));
        static Brush Solid(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        Brush[] kinds = [.. Enum.GetNames<FileCategory>().Select(n => Solid(Blend(((SolidColorBrush)FindResource("Kind." + n)).Color, 0.42)))];
        Brush[] folders = [.. Enumerable.Range(0, 8).Select(d => Solid(Blend(ink.Color, 0.09 + (0.025 * d))))];
        Brush rest = Solid(Blend(ink.Color, 0.07));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (TreemapCell cell in _cells)
        {
            // A one-pixel gap of surface separates neighbours without drawing outlines.
            var box = new Rect(cell.Bounds.X, cell.Bounds.Y, Math.Max(0.5, cell.Bounds.Width - 1), Math.Max(0.5, cell.Bounds.Height - 1));
            string name = cell.Rest ? "Smaller items" : cell.IsFile ? cell.Directory.Files[cell.FileIndex].Name : cell.Directory.Name;
            drawing.DrawRectangle(cell.Rest ? rest : cell.IsFile ? kinds[(int)FileCategories.Of(name)] : folders[Math.Min(cell.Depth, 7)], null, box);
            if (box.Width > (cell.Rest ? 84 : 44) && box.Height > 15)
            {
                bool twoLines = !cell.HasHeader && !cell.Rest && box.Height > 34;
                string label = cell.HasHeader && box.Width > 130 ? name + "   " + Format.Bytes(cell.Bytes) : name;
                drawing.DrawText(Text(label, box.Width - 8, cell.HasHeader, ink, dpi), new Point(box.X + 4, box.Y + 1.5));
                if (twoLines)
                {
                    drawing.DrawText(Text(Format.Bytes(cell.Bytes), box.Width - 8, false, ink, dpi), new Point(box.X + 4, box.Y + 16));
                }
            }
        }
    }

    private static FormattedText Text(string text, double width, bool strong, Brush ink, double dpi)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 11, ink, dpi)
        {
            MaxTextWidth = Math.Max(1, width),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        if (strong)
        {
            formatted.SetFontWeight(FontWeights.SemiBold);
        }

        return formatted;
    }
}
