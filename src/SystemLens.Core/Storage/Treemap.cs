namespace SystemLens.Core.Storage;

public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
}

/// <summary>A rectangle in the map. FileIndex is -1 for a folder; Rest marks the remainder too small to draw one by one.</summary>
public readonly record struct TreemapCell(Box Bounds, DirectoryNode Directory, int FileIndex, int Depth, bool HasHeader, bool Rest)
{
    public bool IsFile => FileIndex >= 0;
    public long Bytes => IsFile ? Directory.Files[FileIndex].CountedBytes : Directory.AllocatedBytes;
}

/// <summary>Squarified treemap (Bruls, Huizing and van Wijk, 2000). Area is proportional to allocated space.</summary>
public static class Treemap
{
    public sealed record Options(double HeaderHeight = 18, double Padding = 2, double MinArea = 24, int MaxDepth = 6);

    public static IReadOnlyList<TreemapCell> Layout(DirectoryNode root, Box bounds, Options? options = null)
    {
        options ??= new Options();
        var cells = new List<TreemapCell>();
        LayoutChildren(root, bounds, 0, options, cells);
        return cells;
    }

    /// <summary>Splits a box in proportion to weights, which must be in descending order.</summary>
    public static Box[] Squarify(IReadOnlyList<double> weights, Box bounds)
    {
        var result = new Box[weights.Count];
        double total = weights.Sum();
        if (total <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return result;
        }

        double scale = bounds.Width * bounds.Height / total;
        int start = 0;
        while (start < weights.Count)
        {
            double side = Math.Min(bounds.Width, bounds.Height);
            double sum = weights[start] * scale;
            double largest = sum;
            int end = start + 1;
            double worst = WorstRatio(largest, sum, sum, side);
            while (end < weights.Count)
            {
                double area = weights[end] * scale;
                double next = WorstRatio(largest, area, sum + area, side);
                if (next > worst)
                {
                    break;
                }

                sum += area;
                worst = next;
                end++;
            }

            bounds = PlaceRow(weights, scale, start, end, sum, bounds, result);
            start = end;
        }

        return result;
    }

    private static double WorstRatio(double largest, double smallest, double sum, double side)
    {
        if (smallest <= 0 || sum <= 0 || side <= 0)
        {
            return double.PositiveInfinity;
        }

        double s2 = sum * sum;
        double w2 = side * side;
        return Math.Max(w2 * largest / s2, s2 / (w2 * smallest));
    }

    private static Box PlaceRow(IReadOnlyList<double> weights, double scale, int start, int end, double sum, Box bounds, Box[] result)
    {
        bool horizontal = bounds.Width >= bounds.Height;
        double side = horizontal ? bounds.Height : bounds.Width;
        double thickness = side > 0 ? Math.Min(sum / side, horizontal ? bounds.Width : bounds.Height) : 0;
        double offset = 0;
        for (int i = start; i < end; i++)
        {
            double length = thickness > 0 ? weights[i] * scale / thickness : 0;
            result[i] = horizontal
                ? new Box(bounds.X, bounds.Y + offset, thickness, length)
                : new Box(bounds.X + offset, bounds.Y, length, thickness);
            offset += length;
        }

        return horizontal
            ? new Box(bounds.X + thickness, bounds.Y, Math.Max(0, bounds.Width - thickness), bounds.Height)
            : new Box(bounds.X, bounds.Y + thickness, bounds.Width, Math.Max(0, bounds.Height - thickness));
    }

    private static void LayoutChildren(DirectoryNode node, Box bounds, int depth, Options options, List<TreemapCell> cells)
    {
        double area = bounds.Width * bounds.Height;
        if (area < options.MinArea || node.AllocatedBytes <= 0)
        {
            return;
        }

        // Files and folders arrive sorted, so a merge gives the descending order the algorithm needs.
        double bytesPerPixel = node.AllocatedBytes / area;
        var weights = new List<double>();
        var items = new List<(DirectoryNode Directory, int File)>();
        long shown = 0;
        int d = 0;
        int f = 0;
        while (d < node.Directories.Length || f < node.Files.Length)
        {
            long directoryBytes = d < node.Directories.Length ? node.Directories[d].AllocatedBytes : -1;
            long fileBytes = f < node.Files.Length ? node.Files[f].CountedBytes : -1;
            long bytes = Math.Max(directoryBytes, fileBytes);
            if (bytes <= 0 || bytes / bytesPerPixel < options.MinArea)
            {
                break;
            }

            items.Add(directoryBytes >= fileBytes ? (node.Directories[d++], -1) : (node, f++));
            weights.Add(bytes);
            shown += bytes;
        }

        // The remainder goes last even when it is large. Its position marks it as "everything else".
        long rest = node.AllocatedBytes - shown;
        if (rest > 0)
        {
            weights.Add(rest);
        }

        Box[] boxes = Squarify(weights, bounds);
        for (int i = 0; i < items.Count; i++)
        {
            (DirectoryNode directory, int file) = items[i];
            Box box = boxes[i];
            if (file >= 0)
            {
                cells.Add(new TreemapCell(box, directory, file, depth, false, false));
                continue;
            }

            bool nest = depth < options.MaxDepth && box.Width > 28 && box.Height > options.HeaderHeight + 14;
            cells.Add(new TreemapCell(box, directory, -1, depth, nest, false));
            if (nest)
            {
                double p = options.Padding;
                LayoutChildren(directory, new Box(box.X + p, box.Y + options.HeaderHeight, box.Width - (2 * p), box.Height - options.HeaderHeight - p), depth + 1, options, cells);
            }
        }

        if (rest > 0)
        {
            cells.Add(new TreemapCell(boxes[^1], node, -1, depth, false, true));
        }
    }
}
