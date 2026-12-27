namespace SystemLens.Core.Storage;

[Flags]
public enum FileTraits : byte
{
    None = 0,
    /// <summary>Another name for data already counted elsewhere in this scan.</summary>
    ExtraHardLink = 1,
    /// <summary>The content lives in the cloud. Reading it would download it.</summary>
    OnlineOnly = 2,
    /// <summary>A link to another location, not followed.</summary>
    Link = 4,
    Compressed = 8,
    /// <summary>The file has more than one name in this scan, so removing one name frees nothing.</summary>
    HasOtherNames = 16,
}

/// <param name="TouchedUtcTicks">The latest of created, written and changed. Unpacked files keep old write dates, so the write date alone does not show that a file is new.</param>
public readonly record struct FileEntry(string Name, long LogicalBytes, long AllocatedBytes, long LastWriteUtcTicks, long TouchedUtcTicks, ulong FileId, FileTraits Traits)
{
    /// <summary>Space this name accounts for. Extra hard links share data that is already counted.</summary>
    public long CountedBytes => (Traits & FileTraits.ExtraHardLink) != 0 ? 0 : AllocatedBytes;

    public DateTimeOffset LastWrite => new(LastWriteUtcTicks, TimeSpan.Zero);
}

public enum DirectoryStatus : byte { Pending, Read, AccessDenied, Failed, LinkNotFollowed, OnlineOnly }

/// <summary>A scanned folder. Files are stored as compact structs because a system drive can hold millions.</summary>
public sealed class DirectoryNode(string name, DirectoryNode? parent)
{
    public string Name { get; } = name;
    public DirectoryNode? Parent { get; } = parent;
    public DirectoryNode[] Directories { get; internal set; } = [];
    public FileEntry[] Files { get; internal set; } = [];
    public DirectoryStatus Status { get; internal set; }
    public string? Error { get; internal set; }
    public long TouchedUtcTicks { get; internal set; }

    /// <summary>Totals include everything below this folder.</summary>
    public long AllocatedBytes { get; internal set; }
    public long LogicalBytes { get; internal set; }
    public long FileCount { get; internal set; }
    public int UnreadableCount { get; internal set; }

    public string FullPath
    {
        get
        {
            if (Parent is null)
            {
                return Name;
            }

            var parts = new Stack<string>();
            DirectoryNode node = this;
            while (node.Parent is { } parent)
            {
                parts.Push(node.Name);
                node = parent;
            }

            return Path.Combine([node.Name, .. parts]);
        }
    }

    public IEnumerable<DirectoryNode> SelfAndDescendants()
    {
        var stack = new Stack<DirectoryNode>();
        stack.Push(this);
        while (stack.TryPop(out DirectoryNode? node))
        {
            yield return node;
            for (int i = node.Directories.Length - 1; i >= 0; i--)
            {
                stack.Push(node.Directories[i]);
            }
        }
    }

    /// <summary>Finds a descendant by full path, or null when it was not scanned.</summary>
    public DirectoryNode? Find(string fullPath)
    {
        string root = Path.TrimEndingDirectorySeparator(FullPath);
        string target = Path.TrimEndingDirectorySeparator(fullPath);
        if (target.Equals(root, StringComparison.OrdinalIgnoreCase))
        {
            return this;
        }

        // A drive root keeps its separator when trimmed; any other folder loses it.
        string prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        DirectoryNode? node = this;
        foreach (string part in target[prefix.Length..].Split(Path.DirectorySeparatorChar))
        {
            node = Array.Find(node.Directories, d => d.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
            if (node is null)
            {
                return null;
            }
        }

        return node;
    }
}

public sealed record ScanProgress(long Files, long Directories, long AllocatedBytes, string CurrentPath);

public sealed record ScanResult(DirectoryNode Root, DateTimeOffset StartedAt, TimeSpan Elapsed, bool WasCancelled)
{
    public long ExtraHardLinkBytes { get; init; }
    public long ExtraHardLinks { get; init; }
    public long OnlineOnlyBytes { get; init; }
    public long OnlineOnlyFiles { get; init; }
}

/// <summary>What the platform reports about one directory entry, before any interpretation.</summary>
public readonly record struct RawEntry(string Name, bool IsDirectory, FileAttributes Attributes, uint ReparseTag, long LogicalBytes, long AllocatedBytes, long LastWriteUtcTicks, ulong FileId, long TouchedUtcTicks = 0)
{
    // Windows attribute bits that .NET does not name.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x0004_0000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x0040_0000;

    // Set on reparse tags that stand for another path: symbolic links and junctions. Cloud folders are not surrogates.
    private const uint NameSurrogate = 0x2000_0000;

    public bool IsLink => (Attributes & FileAttributes.ReparsePoint) != 0 && (ReparseTag & NameSurrogate) != 0;

    /// <summary>Listing the folder or reading the file would download it.</summary>
    public bool IsOnlineOnly => (Attributes & (IsDirectory ? RecallOnOpen : RecallOnDataAccess | RecallOnOpen | FileAttributes.Offline)) != 0;
}

public interface IDirectoryReader
{
    /// <summary>
    /// Appends the entries of one directory, excluding "." and "..".
    /// Throws <see cref="UnauthorizedAccessException"/> or <see cref="IOException"/> on failure.
    /// </summary>
    void Read(string path, List<RawEntry> entries);
}
