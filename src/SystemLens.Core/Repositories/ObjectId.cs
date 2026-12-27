using System.Buffers;
using System.Buffers.Binary;

namespace SystemLens.Core.Repositories;

/// <summary>The hash that names a Git object. SHA-1 fills the first 20 bytes and SHA-256 all 32.</summary>
internal readonly record struct ObjectId(ulong A, ulong B, ulong C, ulong D)
{
    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");

    public static ObjectId From(ReadOnlySpan<byte> hash)
    {
        Span<byte> full = stackalloc byte[32];
        full.Clear();
        hash.CopyTo(full);
        return new ObjectId(BinaryPrimitives.ReadUInt64BigEndian(full), BinaryPrimitives.ReadUInt64BigEndian(full[8..]), BinaryPrimitives.ReadUInt64BigEndian(full[16..]), BinaryPrimitives.ReadUInt64BigEndian(full[24..]));
    }

    public static ObjectId? Parse(ReadOnlySpan<char> hex, int hashBytes) =>
        hex.Length == hashBytes * 2 && hex.IndexOfAnyExcept(HexDigits) < 0 ? From(Convert.FromHexString(hex)) : null;

    public byte[] ToBytes(int hashBytes)
    {
        byte[] full = new byte[32];
        BinaryPrimitives.WriteUInt64BigEndian(full, A);
        BinaryPrimitives.WriteUInt64BigEndian(full.AsSpan(8), B);
        BinaryPrimitives.WriteUInt64BigEndian(full.AsSpan(16), C);
        BinaryPrimitives.WriteUInt64BigEndian(full.AsSpan(24), D);
        return full[..hashBytes];
    }
}
