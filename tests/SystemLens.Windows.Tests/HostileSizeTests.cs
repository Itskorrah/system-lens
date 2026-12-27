using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using SystemLens.Core.Repositories;

namespace SystemLens.Windows.Tests;

/// <summary>Small files that would grow to many gigabytes, or take hours, if a reader trusted them. Git could never have written them.</summary>
public sealed class HostileSizeTests : GitSandbox
{
    private static readonly string Fake = new('1', 40);

    [Fact]
    public void Paths_that_each_add_to_the_one_before_are_not_all_kept()
    {
        string repo = Create("growing");
        byte[] more = Encoding.ASCII.GetBytes(new string('a', 250));
        WriteIndex(repo, Enumerable.Repeat(more, 20_000));
        Assert.True(Read(repo).Uncommitted.IsUnknown);
    }

    [Fact]
    public void One_very_deep_path_is_not_taken_apart()
    {
        string repo = Create("deep");
        WriteIndex(repo, [Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("a/", 100_000)) + "a")]);
        Assert.True(Read(repo).Uncommitted.IsUnknown);
    }

    [Fact]
    public void Long_folder_names_that_repeat_are_not_all_kept()
    {
        string repo = Create("names");
        Write(repo, "a.txt", "x");
        string blob = Git(repo, "hash-object", "-w", "a.txt").Trim();
        string tree = Run(repo, ["mktree"], $"100644 blob {blob}\ta\n").Trim();
        for (int depth = 0; depth < 9; depth++)
        {
            tree = Run(repo, ["mktree"], string.Concat(Enumerable.Range(0, 10).Select(i => $"040000 tree {tree}\t{new string('d', 3000)}{i}\n"))).Trim();
        }

        Git(repo, "update-ref", "refs/heads/main", Git(repo, "commit-tree", tree, "-m", "x").Trim());
        Assert.Contains("too many files", Read(repo).Uncommitted.Problem);
    }

    [Fact]
    public void A_long_chain_of_large_changes_is_given_up()
    {
        string repo = Create("chain");
        using var pack = new MemoryStream();
        pack.Write("PACK\0\0\0\u0002\0\0\u0001\0"u8);
        long first = pack.Position;
        pack.WriteByte(0x11); // A commit of one byte.
        pack.Write(Pressed([(byte)'x']));

        // Each of these says "60 MB of changes to the object before", and takes 60 KB.
        const int size = 60 << 20;
        byte[] change = [0x80 | (6 << 4) | (size & 15), .. Size(size >> 4)];
        byte[] body = Pressed(new byte[size]);
        long before = first;
        for (int i = 0; i < 250; i++)
        {
            long at = pack.Position;
            pack.Write(change);
            pack.Write(Distance(at - before));
            pack.Write(body);
            before = at;
        }

        byte[] index = new byte[8 + 1024 + 20 + 4 + 4 + 40];
        BinaryPrimitives.WriteUInt32BigEndian(index, 0xFF744F63);
        BinaryPrimitives.WriteUInt32BigEndian(index.AsSpan(4), 2);
        for (int i = 0x11; i < 256; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(index.AsSpan(8 + (4 * i)), 1);
        }

        index.AsSpan(1032, 20).Fill(0x11);
        BinaryPrimitives.WriteUInt32BigEndian(index.AsSpan(1056), (uint)before);
        string packs = Path.Combine(repo, ".git", "objects", "pack");
        Directory.CreateDirectory(packs);
        File.WriteAllBytes(Path.Combine(packs, "pack-1.pack"), pack.ToArray());
        File.WriteAllBytes(Path.Combine(packs, "pack-1.idx"), index);
        File.WriteAllText(Path.Combine(repo, ".git", "refs", "heads", "main"), Fake);
        Assert.True(Read(repo) is { Unpushed.IsUnknown: true, Uncommitted.IsUnknown: true });
    }

    [Fact]
    public void Commits_with_a_million_parents_are_given_up()
    {
        string repo = Create("parents");
        const int commits = 4;
        for (int i = 0; i < commits; i++)
        {
            string parent = $"parent {i + 1:x40}\n";
            byte[] data = Encoding.ASCII.GetBytes($"tree {Fake}\n" + (i == commits - 1 ? "" : string.Concat(Enumerable.Repeat(parent, 1_000_000))) + "committer a <a> 1 +0000\n\nx");
            string folder = Path.Combine(repo, ".git", "objects", "00");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, $"{i:x38}"), Pressed([.. Encoding.ASCII.GetBytes($"commit {data.Length}\0"), .. data]));
        }

        File.WriteAllText(Path.Combine(repo, ".git", "refs", "heads", "main"), new string('0', 40));
        long start = Stopwatch.GetTimestamp();
        Assert.True(Read(repo).Unpushed.IsUnknown);
        Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0, 20);
    }

    [Fact]
    public void Slow_lists_of_names_to_ignore_run_into_the_time_limit()
    {
        string repo = Create("slow");
        Write(repo, ".gitignore", string.Concat(Enumerable.Repeat(string.Concat(Enumerable.Repeat("*a", 480)) + "b\n", 4000)));
        Write(repo, new string('a', 120), "x");
        long start = Stopwatch.GetTimestamp();
        RepositoryState state = new RepositoryReader(_files, _files, limit: TimeSpan.FromSeconds(1)).Read(repo, default);
        Assert.True(state.Uncommitted.IsUnknown);
        Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0, 15);
    }

    /// <summary>Writes version 4 of the index, in which each path keeps the whole path before it and adds the given part.</summary>
    private static void WriteIndex(string repo, IEnumerable<byte[]> parts)
    {
        using var index = new MemoryStream();
        index.Write(new byte[12]);
        uint count = 0;
        byte[] entry = new byte[62];
        BinaryPrimitives.WriteUInt32BigEndian(entry.AsSpan(24), 0x81A4);
        foreach (byte[] part in parts)
        {
            index.Write(entry);
            index.WriteByte(0);
            index.Write(part);
            index.WriteByte(0);
            count++;
        }

        index.Write(new byte[20]);
        byte[] data = index.ToArray();
        "DIRC"u8.CopyTo(data);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), 4);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), count);
        File.WriteAllBytes(Path.Combine(repo, ".git", "index"), data);
    }

    private static byte[] Pressed(byte[] data)
    {
        using var result = new MemoryStream();
        using (var press = new ZLibStream(result, CompressionLevel.Fastest))
        {
            press.Write(data);
        }

        return result.ToArray();
    }

    /// <summary>The rest of an object's size, seven bits at a time with the lowest first.</summary>
    private static byte[] Size(long rest)
    {
        var bytes = new List<byte>();
        for (; rest >= 0x80; rest >>= 7)
        {
            bytes.Add((byte)(0x80 | (rest & 0x7F)));
        }

        return [.. bytes, (byte)rest];
    }

    /// <summary>How far back the earlier object is, with the highest bits first.</summary>
    private static byte[] Distance(long back)
    {
        var bytes = new List<byte> { (byte)(back & 0x7F) };
        while ((back >>= 7) > 0)
        {
            bytes.Insert(0, (byte)(0x80 | (--back & 0x7F)));
        }

        return [.. bytes];
    }
}
