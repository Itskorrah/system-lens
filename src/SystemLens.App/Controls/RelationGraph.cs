using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SystemLens.App.Controls;

/// <param name="Column">Counted from the left. Links usually go from one column to the next.</param>
/// <param name="Brush">The theme key for the mark of this node, such as "Kind.Development". Null for no mark.</param>
public sealed record GraphNode(string Id, string Title, string? Detail, int Column, string? Brush = null)
{
    /// <summary>Drawn with a dashed edge, for something that is pointed at but is not there.</summary>
    public bool IsMissing { get; init; }
}

public sealed record GraphLink(string From, string To);

/// <param name="Columns">A heading for each column.</param>
public sealed record GraphData(IReadOnlyList<string> Columns, IReadOnlyList<GraphNode> Nodes, IReadOnlyList<GraphLink> Links)
{
    /// <summary>The node, everything it leads to and everything that leads to it. Siblings are left out.</summary>
    public IReadOnlySet<string> Related(string id)
    {
        var found = new HashSet<string> { id };
        Follow(l => l.From, l => l.To);
        Follow(l => l.To, l => l.From);
        return found;

        void Follow(Func<GraphLink, string> from, Func<GraphLink, string> to)
        {
            var open = new Queue<string>([id]);
            var seen = new HashSet<string> { id };
            while (open.TryDequeue(out string? next))
            {
                foreach (string other in Links.Where(l => from(l) == next).Select(to).Where(seen.Add))
                {
                    found.Add(other);
                    open.Enqueue(other);
                }
            }
        }
    }
}

/// <summary>
/// What belongs to what, in columns from left to right. Selecting a node keeps its relations clear and fades the rest.
/// Each node is a real button, so the keyboard and a screen reader can use it. Put it in a ScrollViewer when there can be many nodes.
/// </summary>
public sealed class RelationGraph : Panel
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(GraphData), typeof(RelationGraph), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure, (d, _) => ((RelationGraph)d).Build()));
    public static readonly DependencyProperty SelectedIdProperty = DependencyProperty.Register(nameof(SelectedId), typeof(string), typeof(RelationGraph), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((RelationGraph)d).Mark()));
    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(nameof(LineBrush), typeof(Brush), typeof(RelationGraph), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrongBrushProperty = DependencyProperty.Register(nameof(StrongBrush), typeof(Brush), typeof(RelationGraph), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double HeadingHeight = 26, RowHeight = 46, NodeHeight = 38, ColumnGap = 56, NarrowestColumn = 150;
    private readonly Dictionary<string, (ToggleButton Button, int Column, double Row)> _nodes = [];
    private readonly List<TextBlock> _headings = [];
    private IReadOnlySet<string>? _related;

    public RelationGraph()
    {
        SetResourceReference(LineBrushProperty, "ButtonLine");
        SetResourceReference(StrongBrushProperty, "AccentInk");
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
    }

    public GraphData? Data { get => (GraphData?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public string? SelectedId { get => (string?)GetValue(SelectedIdProperty); set => SetValue(SelectedIdProperty, value); }
    public Brush? LineBrush { get => (Brush?)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }
    public Brush? StrongBrush { get => (Brush?)GetValue(StrongBrushProperty); set => SetValue(StrongBrushProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        int columns = Math.Max(1, _headings.Count);
        double width = Math.Max(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, (columns * NarrowestColumn) + ((columns - 1) * ColumnGap));
        var cell = new Size(ColumnWidth(width), NodeHeight);
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(cell);
        }

        return new Size(width, HeadingHeight + (RowHeight * (_nodes.Count == 0 ? 0 : _nodes.Values.Max(n => n.Row) + 1)));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double cell = ColumnWidth(finalSize.Width);
        for (int i = 0; i < _headings.Count; i++)
        {
            _headings[i].Arrange(new Rect(i * (cell + ColumnGap), 0, cell, HeadingHeight));
        }

        foreach ((ToggleButton button, int column, double row) in _nodes.Values)
        {
            button.Arrange(Place(column, row, cell));
        }

        return finalSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (Data is not { } data || LineBrush is null)
        {
            return;
        }

        double cell = ColumnWidth(ActualWidth);
        var quiet = new Pen(LineBrush, 1.2);
        var strong = new Pen(StrongBrush, 1.8);
        foreach (GraphLink link in data.Links.OrderBy(IsStrong))
        {
            if (!_nodes.TryGetValue(link.From, out var from) || !_nodes.TryGetValue(link.To, out var to))
            {
                continue;
            }

            Rect a = Place(from.Column, from.Row, cell), b = Place(to.Column, to.Row, cell);
            bool forward = from.Column <= to.Column;
            var start = new Point(forward ? a.Right : a.Left, a.Top + (NodeHeight / 2));
            var end = new Point(forward ? b.Left : b.Right, b.Top + (NodeHeight / 2));
            double bend = (end.X - start.X) / 2;
            var curve = new PathGeometry([new PathFigure(start, [new BezierSegment(new Point(start.X + bend, start.Y), new Point(end.X - bend, end.Y), end, true)], false)]);
            curve.Freeze();
            dc.PushOpacity(_related is null || IsStrong(link) ? 1 : 0.35);
            dc.DrawGeometry(null, IsStrong(link) ? strong : quiet, curve);
            dc.Pop();
        }
    }

    private bool IsStrong(GraphLink link) => _related is { } related && related.Contains(link.From) && related.Contains(link.To);

    private static Rect Place(int column, double row, double cell) => new(column * (cell + ColumnGap), HeadingHeight + (row * RowHeight), cell, NodeHeight);

    private double ColumnWidth(double width)
    {
        int columns = Math.Max(1, _headings.Count);
        return Math.Max(0, (width - ((columns - 1) * ColumnGap)) / columns);
    }

    private void Build()
    {
        InternalChildren.Clear();
        _nodes.Clear();
        _headings.Clear();
        if (Data is not { } data)
        {
            return;
        }

        foreach (string heading in data.Columns)
        {
            var text = new TextBlock { Text = heading, TextTrimming = TextTrimming.CharacterEllipsis };
            text.SetResourceReference(StyleProperty, "Small");
            _headings.Add(text);
            InternalChildren.Add(text);
        }

        foreach (GraphNode[] column in Ordered(data))
        {
            for (int i = 0; i < column.Length; i++)
            {
                GraphNode node = column[i];
                var button = new ToggleButton { Content = node };
                button.SetResourceReference(StyleProperty, "GraphNode");
                if (node.Brush is { } brush)
                {
                    button.SetResourceReference(TagProperty, brush);
                }

                AutomationProperties.SetName(button, string.Join(", ", new[] { node.Title, node.Detail }.Where(s => !string.IsNullOrEmpty(s))));
                button.Click += (_, _) => SetCurrentValue(SelectedIdProperty, SelectedId == node.Id ? null : node.Id);
                _nodes[node.Id] = (button, node.Column, i);
                InternalChildren.Add(button);
            }
        }

        Mark();
    }

    /// <summary>Each column follows the average place of what its nodes are linked to, which keeps most lines from crossing.</summary>
    private static IEnumerable<GraphNode[]> Ordered(GraphData data)
    {
        var place = new Dictionary<string, double>();
        foreach (IGrouping<int, GraphNode> column in data.Nodes.Where(n => n.Column >= 0 && n.Column < data.Columns.Count).GroupBy(n => n.Column).OrderBy(g => g.Key))
        {
            GraphNode[] nodes = [.. column.Select((n, i) => (Node: n, Index: i)).OrderBy(x => Middle(x.Node.Id) ?? x.Index).Select(x => x.Node)];
            for (int i = 0; i < nodes.Length; i++)
            {
                place[nodes[i].Id] = i;
            }

            yield return nodes;
        }

        double? Middle(string id)
        {
            double[] others = [.. data.Links.Where(l => l.To == id || l.From == id).Select(l => l.To == id ? l.From : l.To).Where(place.ContainsKey).Select(o => place[o])];
            return others.Length == 0 ? null : others.Average();
        }
    }

    private void Mark()
    {
        _related = SelectedId is { } id && _nodes.ContainsKey(id) ? Data?.Related(id) : null;
        foreach ((string key, (ToggleButton button, _, _)) in _nodes)
        {
            button.IsChecked = key == SelectedId;
            button.Opacity = _related is null || _related.Contains(key) ? 1 : 0.55;
        }

        InvalidateVisual();
    }

    /// <summary>For tests and tools that print the graph.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{_nodes.Count} nodes");
}
