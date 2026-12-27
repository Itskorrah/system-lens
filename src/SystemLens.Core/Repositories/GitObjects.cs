using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace SystemLens.Core.Repositories;

internal enum ObjectKind { Commit = 1, Tree = 2, Blob = 3, Tag = 4 }

internal readonly record struct GitObject(ObjectKind Kind, byte[] Data);

internal sealed record GitCommit(ObjectId Tree, IReadOnlyList<ObjectId> Parents, long Date);

/// <summary>Reads commits and trees from loose objects and packs, as Git's gitformat-pack page describes them. Never fetches what is missing.</summary>
internal sealed class GitObjects(PlainFiles files, string folder, int hashBytes) : IDisposable
{
    /// <summary>Commits and trees are far smaller. A damaged or hostile file must not be able to claim more.</summary>
    private const int Largest = 64 << 20;
    private const int CacheLimit = 48 << 20;
    private const int LongestChain = 4100; // Git allows at most 4095.
    private const long LargestChain = 256L << 20;
    private readonly Dictionary<(Pack Pack, long At), GitObject> _bases = [];
    private long _cached;
    private List<string>? _stores;
    private List<Pack>? _packs;

    public GitCommit Commit(ObjectId id)
    {
        GitObject found = Read(id);
        if (found.Kind != ObjectKind.Commit)
        {
            throw Damaged();
        }

        ObjectId tree = default;
        var parents = new List<ObjectId>();
        for (int start = 0, end; start < found.Data.Length; start = end + 1)
        {
            end = Array.IndexOf(found.Data, (byte)'\n', start);
            end = end < 0 ? found.Data.Length : end;
            string line = Encoding.Latin1.GetString(found.Data, start, end - start);
            if (line.StartsWith("tree ", StringComparison.Ordinal))
            {
                tree = ObjectId.Parse(line.AsSpan(5), hashBytes) ?? throw Damaged();
            }
            else if (line.StartsWith("parent ", StringComparison.Ordinal))
            {
                parents.Add(ObjectId.Parse(line.AsSpan(7), hashBytes) ?? throw Damaged());
            }
            else if (line.StartsWith("committer ", StringComparison.Ordinal))
            {
                string[] words = line[(line.LastIndexOf('>') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return new GitCommit(tree, parents, words.Length > 0 && long.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out long date) ? date : 0);
            }
            else if (line.Length == 0)
            {
                break;
            }
        }

        return new GitCommit(tree, parents, 0);
    }

    public IEnumerable<(string Name, uint Mode, ObjectId Id)> Tree(ObjectId id)
    {
        GitObject found = Read(id);
        if (found.Kind != ObjectKind.Tree)
        {
            throw Damaged();
        }

        byte[] data = found.Data;
        for (int at = 0; at < data.Length;)
        {
            int space = Array.IndexOf(data, (byte)' ', at);
            int end = space < 0 ? -1 : Array.IndexOf(data, (byte)0, space);
            if (end < 0 || end + 1 + hashBytes > data.Length || space - at > 6)
            {
                throw Damaged();
            }

            uint mode = 0;
            foreach (byte digit in data.AsSpan(at, space - at))
            {
                mode = (mode * 8) + (uint)(digit - '0');
            }

            yield return (Encoding.UTF8.GetString(data, space + 1, end - space - 1), mode, ObjectId.From(data.AsSpan(end + 1, hashBytes)));
            at = end + 1 + hashBytes;
        }
    }

    public void Dispose()
    {
        foreach (Pack pack in _packs ?? [])
        {
            pack.Dispose();
        }
    }

    private GitObject Read(ObjectId id)
    {
        byte[] hash = id.ToBytes(hashBytes);
        string hex = Convert.ToHexStringLower(hash);
        foreach (Pack pack in _packs ??= [.. Stores().SelectMany(OpenPacks)])
        {
            if (pack.Find(hash) is { } at)
            {
                return ReadPacked(pack, at);
            }
        }

        foreach (string store in Stores())
        {
            using Stream? loose = files.Open(Path.Combine(store, hex[..2], hex[2..]));
            if (loose is not null)
            {
                return ReadLoose(loose);
            }
        }

        throw new UnreadableException("Part of its history is not on this PC.");
    }

    private static GitObject ReadLoose(Stream file)
    {
        using var data = new ZLibStream(file, CompressionMode.Decompress);
        var header = new StringBuilder();
        for (int next = data.ReadByte(); next != 0; next = data.ReadByte())
        {
            if (next < 0 || header.Length > 40)
            {
                throw Damaged();
            }

            header.Append((char)next);
        }

        string[] words = header.ToString().Split(' ');
        if (words.Length != 2 || !int.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out int size) || size > Largest)
        {
            throw Damaged();
        }

        ObjectKind kind = words[0] switch { "commit" => ObjectKind.Commit, "tree" => ObjectKind.Tree, "blob" => ObjectKind.Blob, "tag" => ObjectKind.Tag, _ => throw Damaged() };
        byte[] bytes = new byte[size];
        data.ReadExactly(bytes);
        return new GitObject(kind, bytes);
    }

    /// <summary>Most packed objects are stored as changes to another one, so this walks to the full one and applies the changes on the way back.</summary>
    private GitObject ReadPacked(Pack pack, long at)
    {
        var changes = new Stack<(long At, byte[] Delta)>();
        GitObject current;
        long held = 0;
        while (true)
        {
            if (_bases.TryGetValue((pack, at), out current))
            {
                break;
            }

            (int type, byte[] data, long baseAt, ObjectId baseId) = pack.Read(at, hashBytes);
            if (type is >= 1 and <= 4)
            {
                current = new GitObject((ObjectKind)type, data);
                Keep(pack, at, current);
                break;
            }

            changes.Push((at, data));
            held += data.Length;
            if (changes.Count > LongestChain || held > LargestChain)
            {
                throw Damaged();
            }

            // A pack on disk always holds the object a change is based on.
            at = type == 6 ? baseAt : pack.Find(baseId.ToBytes(hashBytes)) ?? throw Damaged();
        }

        while (changes.TryPop(out (long At, byte[] Delta) change))
        {
            current = new GitObject(current.Kind, Apply(current.Data, change.Delta));
            Keep(pack, change.At, current);
        }

        return current;
    }

    private void Keep(Pack pack, long at, GitObject item)
    {
        if (_cached > CacheLimit)
        {
            _bases.Clear();
            _cached = 0;
        }

        _cached += _bases.TryAdd((pack, at), item) ? item.Data.Length : 0;
    }

    private static byte[] Apply(byte[] source, byte[] delta)
    {
        int at = 0;
        long Size()
        {
            long size = 0;
            for (int shift = 0; shift < 63; shift += 7)
            {
                byte part = delta[at++];
                size |= (long)(part & 0x7F) << shift;
                if (part < 0x80)
                {
                    return size;
                }
            }

            throw Damaged();
        }

        if (Size() != source.Length || Size() is var length && length > Largest)
        {
            throw Damaged();
        }

        byte[] result = new byte[length];
        int written = 0;
        while (at < delta.Length)
        {
            int op = delta[at++];
            if (op >= 0x80)
            {
                int from = 0;
                int count = 0;
                for (int i = 0; i < 4; i++)
                {
                    from |= (op & (1 << i)) != 0 ? delta[at++] << (8 * i) : 0;
                }

                for (int i = 0; i < 3; i++)
                {
                    count |= (op & (0x10 << i)) != 0 ? delta[at++] << (8 * i) : 0;
                }

                count = count == 0 ? 0x10000 : count;
                source.AsSpan(from, count).CopyTo(result.AsSpan(written));
                written += count;
            }
            else if (op > 0)
            {
                delta.AsSpan(at, op).CopyTo(result.AsSpan(written));
                at += op;
                written += op;
            }
            else
            {
                throw Damaged();
            }
        }

        return written == result.Length ? result : throw Damaged();
    }

    /// <summary>The repository's own store, and others it borrows from. One that cannot be reached only matters when something turns out to be missing.</summary>
    private List<string> Stores()
    {
        if (_stores is not null)
        {
            return _stores;
        }

        _stores = [folder];
        for (int i = 0; i < _stores.Count && _stores.Count < 16; i++)
        {
            try
            {
                if (files.ReadAll(Path.Combine(_stores[i], "info", "alternates"), 1 << 20) is { } list)
                {
                    foreach (string line in Encoding.UTF8.GetString(list).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(l => l[0] != '#'))
                    {
                        string other = PlainFiles.Resolve(_stores[i], line);
                        if (!_stores.Contains(other, StringComparer.OrdinalIgnoreCase) && files.List(other) is not null)
                        {
                            _stores.Add(other);
                        }
                    }
                }
            }
            catch (UnreadableException)
            {
                // Reading an object that is not here then says that part of the history is missing.
            }
        }

        return _stores;
    }

    private IEnumerable<Pack> OpenPacks(string store)
    {
        string packs = Path.Combine(store, "pack");
        foreach (string name in files.List(packs)?.Keys.Where(n => n.EndsWith(".idx", StringComparison.OrdinalIgnoreCase)) ?? [])
        {
            Stream? data = files.Open(Path.Combine(packs, Path.ChangeExtension(name, ".pack")));
            if (data is not null)
            {
                Stream? index = null;
                try
                {
                    index = files.Open(Path.Combine(packs, name)) ?? throw Damaged();
                    yield return new Pack(index, data, hashBytes);
                    index = null;
                    data = null;
                }
                finally
                {
                    index?.Dispose();
                    data?.Dispose();
                }
            }
        }
    }

    internal static UnreadableException Damaged() => new("Some of Git's own files are damaged or in a form that SystemLens does not know.");

    private sealed class Pack : IDisposable
    {
        private const int NamesStart = 8 + (256 * 4);
        private readonly Stream _index;
        private readonly Stream _data;
        private readonly int _hashBytes;
        private readonly uint[] _upTo = new uint[256];
        private readonly byte[]?[] _names = new byte[256][];

        public Pack(Stream index, Stream data, int hashBytes)
        {
            (_index, _data, _hashBytes) = (index, data, hashBytes);
            byte[] head = At(index, 0, NamesStart);
            if (BinaryPrimitives.ReadUInt32BigEndian(head) != 0xFF744F63 || BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(4)) != 2)
            {
                throw Damaged();
            }

            for (int i = 0; i < 256; i++)
            {
                _upTo[i] = BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(8 + (4 * i)));
                if (i > 0 && _upTo[i] < _upTo[i - 1])
                {
                    throw Damaged();
                }
            }

            if (NamesStart + ((long)_upTo[255] * (hashBytes + 8)) > index.Length)
            {
                throw Damaged();
            }
        }

        public long? Find(byte[] hash)
        {
            uint first = hash[0] == 0 ? 0 : _upTo[hash[0] - 1];
            int count = checked((int)(_upTo[hash[0]] - first));
            byte[] names = _names[hash[0]] ??= At(_index, NamesStart + ((long)first * _hashBytes), checked(count * _hashBytes));
            int low = 0;
            int high = count - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                int order = hash.AsSpan().SequenceCompareTo(names.AsSpan(middle * _hashBytes, _hashBytes));
                if (order == 0)
                {
                    return Position(first + middle);
                }

                (low, high) = order < 0 ? (low, middle - 1) : (middle + 1, high);
            }

            return null;
        }

        /// <summary>Type 6 names its base by distance, type 7 by hash. Both hold only the changes.</summary>
        public (int Type, byte[] Data, long BaseAt, ObjectId BaseId) Read(long at, int hashBytes)
        {
            byte[] head = At(_data, at, (int)Math.Min(64, _data.Length - at));
            int used = 0;
            int part = head[used++];
            int type = (part >> 4) & 7;
            long size = part & 15;
            for (int shift = 4; part >= 0x80; shift += 7)
            {
                part = head[used++];
                size |= (long)(part & 0x7F) << shift;
                if (shift > 40)
                {
                    throw Damaged();
                }
            }

            long baseAt = 0;
            ObjectId baseId = default;
            if (type == 6)
            {
                part = head[used++];
                long back = part & 0x7F;
                while (part >= 0x80)
                {
                    part = head[used++];
                    back = checked(((back + 1) << 7) | (long)(part & 0x7F));
                }

                baseAt = at - back;
                if (back <= 0 || baseAt <= 0)
                {
                    throw Damaged();
                }
            }
            else if (type == 7)
            {
                baseId = ObjectId.From(head.AsSpan(used, hashBytes));
                used += hashBytes;
            }
            else if (type is 0 or 5)
            {
                throw Damaged();
            }

            if (size > Largest)
            {
                throw Damaged();
            }

            byte[] data = new byte[size];
            _data.Position = at + used;
            using var inflate = new ZLibStream(_data, CompressionMode.Decompress, leaveOpen: true);
            inflate.ReadExactly(data);
            return (type, data, baseAt, baseId);
        }

        public void Dispose()
        {
            _index.Dispose();
            _data.Dispose();
        }

        private long Position(long item)
        {
            long total = _upTo[255];
            long offsets = NamesStart + (total * (_hashBytes + 4));
            uint small = BinaryPrimitives.ReadUInt32BigEndian(At(_index, offsets + (item * 4), 4));
            return small < 0x8000_0000 ? small
                : checked((long)BinaryPrimitives.ReadUInt64BigEndian(At(_index, offsets + (total * 4) + ((small & 0x7FFF_FFFFL) * 8), 8)));
        }

        private static byte[] At(Stream stream, long position, int count)
        {
            byte[] bytes = new byte[count];
            stream.Position = position;
            stream.ReadExactly(bytes);
            return bytes;
        }
    }
}
