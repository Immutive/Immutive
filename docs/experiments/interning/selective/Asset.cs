using System.Buffers.Binary;
using Interning;

namespace Selective;

// One sealed construction schema. Never compare CLR object storage, references or padding.
internal readonly record struct Header(int Schema, string? Name, double Scale, decimal Cost)
{
    internal bool SameBits(Header other)
    {
        if (Schema != other.Schema || !string.Equals(Name, other.Name, StringComparison.Ordinal)
            || BitConverter.DoubleToInt64Bits(Scale) != BitConverter.DoubleToInt64Bits(other.Scale))
            return false;
        Span<int> a = stackalloc int[4], b = stackalloc int[4];
        decimal.GetBits(Cost, a);
        decimal.GetBits(other.Cost, b);
        return a.SequenceEqual(b);
    }

    internal int Fingerprint(ReadOnlySpan<byte> payload, IndexKind index)
    {
        if (index == IndexKind.Constant) return 0; // Test the collision path.
        var hash = new HashCode();
        hash.Add(Schema);
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(BitConverter.DoubleToInt64Bits(Scale));
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(Cost, bits);
        foreach (int part in bits) hash.Add(part);
        hash.Add(payload.Length);
        if (index == IndexKind.Full || payload.Length <= 24)
            hash.AddBytes(payload);
        else
        {
            hash.Add(BinaryPrimitives.ReadUInt64LittleEndian(payload));
            hash.Add(BinaryPrimitives.ReadUInt64LittleEndian(payload[(payload.Length / 2 - 4)..]));
            hash.Add(BinaryPrimitives.ReadUInt64LittleEndian(payload[^8..]));
        }
        return hash.ToHashCode();
    }
}

internal sealed class Asset(Header header, ReadOnlySpan<byte> data)
{
    private readonly byte[] bytes = data.ToArray();
    internal Header Metadata { get; } = header;
    internal int Length => bytes.Length;
    internal byte this[int i] => bytes[i];
    internal bool Matches(Header h, ReadOnlySpan<byte> source) =>
        bytes.Length == source.Length && Metadata.SameBits(h) && source.SequenceEqual(bytes);

    // A miss on reference identity proves nothing about structural equality.
    internal bool SameValue(Asset other) =>
        ReferenceEquals(this, other) || Matches(other.Metadata, other.bytes);
}

// Borrow only until Read returns. No caller mutation during that interval.
internal readonly ref struct Query(Header header, ReadOnlySpan<byte> data, int hash) : IKey<Asset>
{
    public int Hash { get; } = hash;
    private readonly ReadOnlySpan<byte> payload = data;
    public bool Matches(Asset value) => value.Matches(header, payload);
    public Asset Build() => new(header, payload);
}
