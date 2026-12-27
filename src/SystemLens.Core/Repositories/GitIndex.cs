using System.Buffers.Binary;
using System.Text;

namespace SystemLens.Core.Repositories;

/// <summary>One file as Git last saw it. The path is only ever compared with folder listings, never opened.</summary>
internal readonly record struct IndexEntry(string Path, uint Mode, ObjectId Id, uint Size, uint Seconds, uint Nanoseconds, bool IsAssumedSame, bool IsLeftOut, bool IsConflict)
{
    public bool IsLink => (Mode & 0xF000) == 0xA000;

    /// <summary>A repository inside this one, kept as the name of a commit.</summary>
    public bool IsRepository => (Mode & 0xF000) == 0xE000;

    /// <summary>When Git last matched the file with its content, in the ticks that folder listings use.</summary>
    public long WrittenTicks => DateTime.UnixEpoch.Ticks + (Seconds * TimeSpan.TicksPerSecond) + (Nanoseconds / 100);
}

/// <summary>Reads .git/index, the list of files Git follows, as Git's index-format page describes it.</summary>
internal static class GitIndex
{
    public static List<IndexEntry> Parse(byte[] data, int hashBytes)
    {
        int end = data.Length - hashBytes;
        if (end < 12 || !data.AsSpan(0, 4).SequenceEqual("DIRC"u8))
        {
            throw GitObjects.Damaged();
        }

        uint version = Number(data, 4);
        uint count = Number(data, 8);
        int smallest = 40 + hashBytes + 2;
        if (version is < 2 or > 4 || count > (uint)(end / smallest))
        {
            throw GitObjects.Damaged();
        }

        var budget = new TextBudget();
        var entries = new List<IndexEntry>((int)count);
        byte[] path = [];
        int at = 12;
        for (uint i = 0; i < count; i++)
        {
            int start = at;
            at += 40 + hashBytes;
            int flags = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));
            at += 2;
            bool isLeftOut = false;
            if ((flags & 0x4000) != 0)
            {
                isLeftOut = (BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at)) & 0x4000) != 0;
                at += 2;
            }

            int keep = 0;
            if (version == 4)
            {
                // Each path says how much to cut from the end of the one before it.
                int cut = 0;
                byte part;
                do
                {
                    part = data[at++];
                    cut = checked((cut << 7) | (part & 0x7F));
                    cut += part >= 0x80 ? 1 : 0;
                }
                while (part >= 0x80);
                keep = path.Length - cut;
            }

            int stop = Array.IndexOf(data, (byte)0, at, end - at);
            if (stop < 0 || keep < 0)
            {
                throw GitObjects.Damaged();
            }

            budget.Spend(keep + stop - at);
            path = [.. path.AsSpan(0, keep), .. data.AsSpan(at, stop - at)];

            // Older versions pad every entry with one to eight zeros.
            at = version == 4 ? stop + 1 : start + (((stop - start) + 8) & ~7);
            entries.Add(new IndexEntry(
                Encoding.UTF8.GetString(path),
                Number(data, start + 24),
                ObjectId.From(data.AsSpan(start + 40, hashBytes)),
                Number(data, start + 36),
                Number(data, start + 8),
                Number(data, start + 12),
                (flags & 0x8000) != 0,
                isLeftOut,
                (flags & 0x3000) != 0));
        }

        while (at + 8 <= end)
        {
            // Capital letters mark extras that may be skipped. The others change what the entries mean.
            if (data[at] is < (byte)'A' or > (byte)'Z')
            {
                throw new UnreadableException("Its list of files is split up or shortened in a way that SystemLens does not read yet.");
            }

            at = checked(at + 8 + (int)Number(data, at + 4));
        }

        return at == end ? entries : throw GitObjects.Damaged();
    }

    private static uint Number(byte[] data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at));
}
