using SystemLens.Core.Storage;

namespace SystemLens.Core.Repositories;

/// <summary>Why something in a repository is unknown, in words for the user.</summary>
internal sealed class UnreadableException(string reason) : Exception(reason);

/// <summary>
/// Limits how much text one task may keep. A small hostile file can stand for very many or very long paths,
/// so a limit for each of them is not enough. A million files with paths of 100 letters fit well.
/// </summary>
internal struct TextBudget()
{
    private long _left = 150_000_000;

    public void Spend(int letters)
    {
        if ((_left -= letters) < 0)
        {
            throw new UnreadableException("It holds too many files to compare.");
        }
    }
}

/// <summary>
/// Reaches files only through folder listings. Repositories are untrusted, and a link or a network path inside one
/// could make Windows sign in to someone else's server, so neither is ever followed.
/// </summary>
/// <param name="trusted">The folder the user scanned to. Anything outside it is checked from the drive down.</param>
internal sealed class PlainFiles(IDirectoryReader directories, IFileContent content, string trusted, CancellationToken cancellation)
{
    private readonly Dictionary<string, Dictionary<string, RawEntry>?> _listed = new(StringComparer.OrdinalIgnoreCase);

    public CancellationToken Cancellation => cancellation;

    /// <summary>Null when the folder does not exist.</summary>
    public IReadOnlyDictionary<string, RawEntry>? List(string folder)
    {
        cancellation.ThrowIfCancellationRequested();
        if (_listed.TryGetValue(folder, out Dictionary<string, RawEntry>? known))
        {
            return known;
        }

        if (!folder.Equals(trusted, StringComparison.OrdinalIgnoreCase))
        {
            if (Path.GetDirectoryName(folder) is null)
            {
                RequireLocalDrive(folder);
            }
            else if (Entry(folder) is not { IsDirectory: true } entry)
            {
                return _listed[folder] = null;
            }
            else
            {
                RequirePlain(entry);
            }
        }

        var entries = new List<RawEntry>();
        try
        {
            directories.Read(folder, entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UnreadableException("Windows did not let SystemLens read all of its folders.");
        }

        var byName = new Dictionary<string, RawEntry>(entries.Count, StringComparer.OrdinalIgnoreCase);
        foreach (RawEntry entry in entries)
        {
            byName[entry.Name] = entry;
        }

        return _listed[folder] = byName;
    }

    public RawEntry? Entry(string path) =>
        Path.GetDirectoryName(path) is { } parent && List(parent) is { } entries && entries.TryGetValue(Path.GetFileName(path), out RawEntry entry) ? entry : null;

    /// <summary>Null when the file does not exist.</summary>
    public Stream? Open(string path)
    {
        cancellation.ThrowIfCancellationRequested();
        if (Entry(path) is not { IsDirectory: false } entry)
        {
            return null;
        }

        RequirePlain(entry);
        try
        {
            return content.Open(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UnreadableException("One of its files could not be opened.");
        }
    }

    public byte[]? ReadAll(string path, int limit)
    {
        using Stream? stream = Open(path);
        if (stream is null)
        {
            return null;
        }

        if (stream.Length > limit)
        {
            throw new UnreadableException("One of Git's own files is too large to be read.");
        }

        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Joins names from a repository to a folder. Null when they try to leave it.</summary>
    public static string? Below(string folder, string relative)
    {
        string[] parts = relative.Split('/');
        return parts.All(p => p.Length > 0 && p is not ("." or "..") && p.AsSpan().IndexOfAny(':', '\\', '\0') < 0) ? Path.Combine([folder, .. parts]) : null;
    }

    /// <summary>A path that a repository names, which may lie anywhere on this PC but not on another one.</summary>
    public static string Resolve(string folder, string named)
    {
        string path = named.Trim().Replace('/', '\\');
        bool isAbsolute = path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\';
        if (path.Length == 0 || path[0] == '\\' || path.Contains('\0', StringComparison.Ordinal) || path.IndexOf(':', isAbsolute ? 2 : 0) >= 0)
        {
            throw new UnreadableException("It names a place that SystemLens does not follow.");
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(isAbsolute ? path : Path.Combine(folder, path)));
    }

    private static void RequireLocalDrive(string root)
    {
        if (root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
        {
            throw new UnreadableException("Part of it is on another computer or a drive that is not there.");
        }
    }

    private static void RequirePlain(RawEntry entry)
    {
        if (entry.IsLink)
        {
            throw new UnreadableException("Part of it is a link to another place, which SystemLens does not follow.");
        }

        if (entry.IsOnlineOnly)
        {
            throw new UnreadableException("Part of it is only online, and reading it would download it.");
        }
    }
}
