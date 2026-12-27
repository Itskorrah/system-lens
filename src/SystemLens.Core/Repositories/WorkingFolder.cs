using System.Security.Cryptography;
using System.Text;
using SystemLens.Core.Storage;

namespace SystemLens.Core.Repositories;

/// <summary>
/// Compares the files on disk with Git's list of them. A file whose size and date match the list is unchanged, as in Git itself.
/// Only the others are read.
/// </summary>
internal sealed class WorkingFolder(IDirectoryReader directories, IFileContent content, PlainFiles files, string root, int hashBytes, bool ignoreCase)
{
    /// <summary>Reading more than this to learn whether one file changed would take too long.</summary>
    private const long LargestToRead = 512L << 20;

    private readonly Dictionary<string, IndexEntry> _listed = new(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly HashSet<string> _foldersWithListed = new(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private Func<byte[]?> _infoAttributes = () => null;
    private ConversionRules? _conversions;
    private long _indexWritten;
    private int _notCompared;
    private int _notListed;

    public int NewFiles { get; private set; }

    public string? Problem => (_notCompared, _notListed) switch
    {
        (0, 0) => null,
        ( > 0, 0) => _notCompared == 1 ? "One file could not be compared." : $"{Formatting.Format.Count(_notCompared)} files could not be compared.",
        _ => "Some of its folders could not be read.",
    };

    public void Compare(List<IndexEntry> entries, long indexWritten, IgnoreRules rules, Func<byte[]?> infoAttributes, HashSet<string> changed)
    {
        (_indexWritten, _infoAttributes) = (indexWritten, infoAttributes);
        var budget = new TextBudget();
        foreach (IndexEntry entry in entries.Where(e => !e.IsConflict))
        {
            // Two names that differ only in case cannot both be on this disk.
            if (!_listed.TryAdd(entry.Path, entry))
            {
                changed.Add(entry.Path);
            }

            for (int slash = entry.Path.LastIndexOf('/'); slash > 0 && _foldersWithListed.Add(entry.Path[..slash]); slash = entry.Path.LastIndexOf('/', slash - 1))
            {
                budget.Spend(slash);
            }
        }

        var conflicts = new HashSet<string>(entries.Where(e => e.IsConflict).Select(e => e.Path));
        var missing = new HashSet<string>(_listed.Keys, _listed.Comparer);
        var unread = new List<string>();
        var folders = new Stack<(string Path, IgnoreRules Rules, bool IsIgnored)>([("", rules, false)]);
        var found = new List<RawEntry>();
        while (folders.TryPop(out (string Path, IgnoreRules Rules, bool IsIgnored) folder))
        {
            files.Cancellation.ThrowIfCancellationRequested();
            found.Clear();
            try
            {
                directories.Read(folder.Path.Length == 0 ? root : Path.Combine(root, folder.Path.Replace('/', '\\').TrimEnd('\\')), found);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _notListed++;
                unread.Add(folder.Path);
                continue;
            }

            byte[]? ignore = folder.IsIgnored || !found.Exists(e => e.Name.Equals(".gitignore", StringComparison.OrdinalIgnoreCase)) ? null : ReadRules(folder.Path + ".gitignore");
            IgnoreRules here = IgnoreRules.Add(folder.Rules, folder.Path, ignore, ignoreCase);
            foreach (RawEntry entry in found)
            {
                if (entry.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                files.Cancellation.ThrowIfCancellationRequested();
                string path = folder.Path + entry.Name;
                bool isListed = _listed.TryGetValue(path, out IndexEntry listed);
                bool isFolder = entry.IsDirectory && !entry.IsLink;
                if (isFolder && isListed && listed.IsRepository)
                {
                    missing.Remove(path);
                    CompareInner(path, listed, changed);
                }
                else if (isFolder)
                {
                    bool isIgnored = folder.IsIgnored || here.Ignores(path, isFolder: true, files.Cancellation);
                    if (_foldersWithListed.Contains(path))
                    {
                        Enter(entry, path, here, isIgnored);
                    }
                    else if (!isIgnored && !IsRepository(path))
                    {
                        Enter(entry, path, here, isIgnored: false);
                    }
                }
                else if (isListed && !listed.IsRepository)
                {
                    missing.Remove(path);
                    if (Differs(path, entry, listed))
                    {
                        changed.Add(listed.Path);
                    }
                }
                else if (!conflicts.Contains(path) && !folder.IsIgnored && !here.Ignores(path, isFolder: false, files.Cancellation))
                {
                    NewFiles++;
                }
            }
        }

        void Enter(RawEntry entry, string path, IgnoreRules here, bool isIgnored)
        {
            if (entry.IsOnlineOnly)
            {
                _notListed++;
                unread.Add(path + "/");
            }
            else
            {
                folders.Push((path + "/", here, isIgnored));
            }
        }

        foreach (string path in missing)
        {
            IndexEntry entry = _listed[path];
            bool isExpected = entry.IsLeftOut || entry.IsAssumedSame || entry.IsRepository;
            if (!isExpected && !unread.Exists(u => path.StartsWith(u, StringComparison.OrdinalIgnoreCase)))
            {
                changed.Add(entry.Path);
            }
        }
    }

    /// <summary>A repository inside this one has a row of its own, so its files are not counted here.</summary>
    private bool IsRepository(string path) => TryPlain(() => files.Entry(Path.Combine(OnDisk(path), ".git")) is not null);

    private void CompareInner(string path, IndexEntry listed, HashSet<string> changed)
    {
        try
        {
            // An inner repository that was never set up is an empty folder.
            if (files.Entry(Path.Combine(OnDisk(path), ".git")) is not null && RepositoryReader.InnerHead(files, OnDisk(path)) != listed.Id)
            {
                changed.Add(listed.Path);
            }
        }
        catch (UnreadableException)
        {
            _notCompared++;
        }
    }

    private bool Differs(string path, RawEntry entry, IndexEntry listed)
    {
        // A file written in the same moment as the list may have changed without a trace in its date.
        bool sameDate = entry.LastWriteUtcTicks == listed.WrittenTicks && listed.WrittenTicks < _indexWritten;
        if (entry.IsLink)
        {
            _notCompared += listed.IsLink && !sameDate ? 1 : 0;
            return !listed.IsLink;
        }

        bool sameSize = (uint)entry.LogicalBytes == listed.Size;
        if (sameDate && sameSize)
        {
            return false;
        }

        if (entry.IsOnlineOnly)
        {
            _notCompared++;
            return false;
        }

        bool? matches = entry.LogicalBytes > LargestToRead ? null : Matches(OnDisk(path), entry.LogicalBytes, listed.Id);
        if (matches is false && Conversions(path).Converts(path, files.Cancellation))
        {
            matches = null;
        }

        if (matches is null && (sameSize || listed.Size == 0))
        {
            _notCompared++;
            return false;
        }

        return matches is not true;
    }

    /// <summary>Null when the file could not be read. A difference in line endings alone is no change, because Git often makes it itself.</summary>
    private bool? Matches(string path, long length, ObjectId id)
    {
        try
        {
            using Stream stream = content.Open(path);
            (ObjectId asIs, long pairs) = Hash(stream, length, withoutReturns: false);
            if (asIs == id || pairs == 0)
            {
                return asIs == id;
            }

            stream.Position = 0;
            return Hash(stream, length - pairs, withoutReturns: true).Id == id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private (ObjectId Id, long Pairs) Hash(Stream stream, long length, bool withoutReturns)
    {
        using var hash = IncrementalHash.CreateHash(hashBytes == 20 ? HashAlgorithmName.SHA1 : HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.ASCII.GetBytes($"blob {length}\0"));
        byte[] buffer = new byte[128 * 1024];
        long pairs = 0;
        int held = 0;
        while (true)
        {
            files.Cancellation.ThrowIfCancellationRequested();
            int read = stream.Read(buffer, held, buffer.Length - held);
            int count = held + read;
            held = 0;

            // A return at the very end of a piece waits for the next piece, which may start with the line feed.
            if (read > 0 && buffer[count - 1] == '\r')
            {
                count--;
                held = 1;
            }

            int start = 0;
            for (int i = buffer.AsSpan(0, count).IndexOf("\r\n"u8); i >= 0;)
            {
                pairs++;
                if (withoutReturns)
                {
                    hash.AppendData(buffer, start, i - start);
                    start = i + 1;
                }

                int next = buffer.AsSpan(i + 2, count - i - 2).IndexOf("\r\n"u8);
                i = next < 0 ? -1 : i + 2 + next;
            }

            hash.AppendData(buffer, start, count - start);
            if (held > 0)
            {
                buffer[0] = (byte)'\r';
            }

            if (read == 0)
            {
                return (ObjectId.From(hash.GetHashAndReset()), pairs);
            }
        }
    }

    private ConversionRules Conversions(string path)
    {
        if (_conversions is null)
        {
            _conversions = new ConversionRules(ignoreCase);
            _conversions.Add("", ReadRules(".gitattributes"));
            foreach (string folder in _foldersWithListed.OrderBy(f => f.Length))
            {
                if (_listed.ContainsKey(folder + "/.gitattributes"))
                {
                    _conversions.Add(folder + "/", ReadRules(folder + "/.gitattributes"));
                }
            }

            _conversions.Add("", _infoAttributes());
        }

        return _conversions;
    }

    /// <summary>Null when it cannot be read. Then more files count as new or changed, never fewer.</summary>
    private byte[]? ReadRules(string path)
    {
        try
        {
            return files.ReadAll(OnDisk(path), 4 << 20);
        }
        catch (UnreadableException)
        {
            return null;
        }
    }

    private static bool TryPlain(Func<bool> read)
    {
        try
        {
            return read();
        }
        catch (UnreadableException)
        {
            return false;
        }
    }

    private string OnDisk(string path) => Path.Combine(root, path.Replace('/', '\\'));
}
