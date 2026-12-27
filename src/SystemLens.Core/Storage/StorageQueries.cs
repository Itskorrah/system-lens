namespace SystemLens.Core.Storage;

public sealed record FoundFile(DirectoryNode Directory, FileEntry Entry)
{
    public string FullPath => Path.Combine(Directory.FullPath, Entry.Name);
}

public static class StorageQueries
{
    /// <summary>Largest files by space on disk. Uses a bounded heap so a full-drive scan does not need a full sort.</summary>
    public static IReadOnlyList<FoundFile> LargestFiles(DirectoryNode root, int count)
    {
        var heap = new PriorityQueue<FoundFile, long>(count + 1);
        foreach (DirectoryNode node in root.SelfAndDescendants())
        {
            foreach (FileEntry file in node.Files)
            {
                long bytes = file.CountedBytes;
                if (bytes <= 0)
                {
                    break; // Files are sorted by counted size, so nothing after this one counts either.
                }

                if (heap.Count < count)
                {
                    heap.Enqueue(new FoundFile(node, file), bytes);
                }
                else if (heap.TryPeek(out _, out long smallest) && bytes > smallest)
                {
                    heap.EnqueueDequeue(new FoundFile(node, file), bytes);
                }
                else
                {
                    break;
                }
            }
        }

        return [.. heap.UnorderedItems.OrderByDescending(i => i.Priority).Select(i => i.Element)];
    }
}

public static class ScanEdits
{
    /// <summary>
    /// Takes a moved item out of an earlier scan and lowers the totals above it, so the view matches without
    /// a full rescan. Returns false when the item was not part of the scan.
    /// </summary>
    public static bool Remove(DirectoryNode root, string fullPath)
    {
        if (root.Find(fullPath) is { Parent: { } parent } directory)
        {
            parent.Directories = [.. parent.Directories.Where(d => d != directory)];
            Subtract(parent, directory.AllocatedBytes, directory.LogicalBytes, directory.FileCount, directory.UnreadableCount);
            return true;
        }

        if (Path.GetDirectoryName(fullPath) is not { } folder || root.Find(folder) is not { } holder)
        {
            return false;
        }

        string name = Path.GetFileName(fullPath);
        int index = Array.FindIndex(holder.Files, f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return false;
        }

        FileEntry file = holder.Files[index];
        holder.Files = [.. holder.Files.Where((_, i) => i != index)];
        Subtract(holder, file.CountedBytes, file.LogicalBytes, 1, 0);
        return true;
    }

    /// <summary>
    /// Follows a move or rename in an earlier scan. When the new place was not part of the scan, the item only leaves it.
    /// </summary>
    public static bool Move(DirectoryNode root, string from, string to)
    {
        DirectoryNode? directory = root.Find(from);
        FileEntry? file = directory is null && root.Find(Path.GetDirectoryName(from)!) is { } holder
            ? holder.Files.Cast<FileEntry?>().FirstOrDefault(f => f!.Value.Name.Equals(Path.GetFileName(from), StringComparison.OrdinalIgnoreCase))
            : null;
        if (!Remove(root, from))
        {
            return false;
        }

        if (root.Find(Path.GetDirectoryName(to)!) is not { Status: DirectoryStatus.Read } target)
        {
            return true;
        }

        if (directory is not null)
        {
            DirectoryNode moved = Copy(directory, Path.GetFileName(to), target);
            target.Directories = [.. target.Directories, moved];
            Subtract(target, -moved.AllocatedBytes, -moved.LogicalBytes, -moved.FileCount, -moved.UnreadableCount);
            Array.Sort(target.Directories, static (a, b) => b.AllocatedBytes.CompareTo(a.AllocatedBytes));
        }
        else if (file is { } entry)
        {
            target.Files = [.. target.Files.Append(entry with { Name = Path.GetFileName(to) }).OrderByDescending(f => f.CountedBytes)];
            Subtract(target, -entry.CountedBytes, -entry.LogicalBytes, -1, 0);
        }

        return true;
    }

    /// <summary>A node knows its name and parent for life, so a moved folder is built again around the same files.</summary>
    private static DirectoryNode Copy(DirectoryNode node, string name, DirectoryNode parent)
    {
        var copy = new DirectoryNode(name, parent)
        {
            Files = node.Files,
            Status = node.Status,
            Error = node.Error,
            TouchedUtcTicks = node.TouchedUtcTicks,
            AllocatedBytes = node.AllocatedBytes,
            LogicalBytes = node.LogicalBytes,
            FileCount = node.FileCount,
            UnreadableCount = node.UnreadableCount,
        };
        copy.Directories = [.. node.Directories.Select(d => Copy(d, d.Name, copy))];
        return copy;
    }

    private static void Subtract(DirectoryNode from, long allocated, long logical, long files, int unreadable)
    {
        for (DirectoryNode? node = from; node is not null; node = node.Parent)
        {
            node.AllocatedBytes -= allocated;
            node.LogicalBytes -= logical;
            node.FileCount -= files;
            node.UnreadableCount -= unreadable;
            if (node.Parent is { } parent)
            {
                Array.Sort(parent.Directories, static (a, b) => b.AllocatedBytes.CompareTo(a.AllocatedBytes));
            }
        }
    }
}
