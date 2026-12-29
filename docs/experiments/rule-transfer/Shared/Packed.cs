using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;

// Only the transport changes. Plan must still check the source and the old rule.
internal static class Packed
{
    private static int PageCount(Record p)
    {
        Guard.Require(p.Format == Record.Current && p.Kind is Detail.Pages or Detail.Indexed &&
            p.PageSize is >= 1 and <= 256 && p.Length >= 0 && p.Rule?.Signatures is { Length: 8 } &&
            p.Source is { Complete: true }, "Unsupported packed record");
        return p.Length == 0 ? 0 : 1 + (p.Length - 1) / p.PageSize;
    }

    public static byte[] Write(Record p)
    {
        int n = PageCount(p);
        Guard.Require(p.Groups != null && p.Groups.Length == n &&
            (p.Kind == Detail.Indexed) == (p.Slots != null), "Unexpected page layout");
        byte[] header = (p with { Groups = [], Slots = null }).Bytes();
        using var stream = new MemoryStream();
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size, header.Length);
        stream.Write(size);
        stream.Write(header);
        int cursor = 0;
        for (int i = 0; i < n; i++)
        {
            int[] counts = p.Groups![i];
            if (counts is not { Length: 8 }) throw new InvalidDataException("Expected eight buckets");
            int left = p.Size(i), mask = 0;
            for (int b = 0; b < 8; b++)
            {
                if ((uint)counts[b] > left) throw new InvalidDataException("Invalid count");
                if (counts[b] != 0) mask |= 1 << b;
                left -= counts[b];
            }
            Guard.Require(left == 0, "Incomplete page");
            stream.WriteByte((byte)mask);
            // The highest occupied bucket is implicit. Only it can contain 256 rows.
            for (; (mask & (mask - 1)) != 0; mask &= mask - 1)
                stream.WriteByte((byte)counts[BitOperations.TrailingZeroCount((uint)mask)]);
            if (p.Slots != null) Positions.Validate(counts, p.Size(i), p.Slots, ref cursor);
        }
        if (p.Slots != null)
        {
            Guard.Require(cursor == p.Slots.Length, "Trailing offsets");
            stream.Write(p.Slots);
        }
        return stream.ToArray();
    }

    public static Record Read(byte[] bytes)
    {
        if (bytes is not { Length: >= 4 }) throw new InvalidDataException("Missing header");
        int size = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        Guard.Require(size > 0 && size <= bytes.Length - 4, "Invalid header length");
        Record p;
        try { p = JsonSerializer.Deserialize<Record>(bytes.AsSpan(4, size)) ?? throw new InvalidDataException(); }
        catch (JsonException e) { throw new InvalidDataException("Invalid packed header", e); }
        int pos = 4 + size, n = PageCount(p);
        Guard.Require(p.Groups is { Length: 0 } && p.Slots == null && n <= bytes.Length - pos, "Invalid layout");
        var groups = new int[n][];
        for (int i = 0; i < n; i++)
        {
            if (pos >= bytes.Length || bytes[pos] == 0) throw new InvalidDataException("Invalid bucket mask");
            int[] counts = groups[i] = new int[8];
            int left = p.Size(i);
            for (uint mask = bytes[pos++]; mask != 0; mask &= mask - 1)
            {
                bool last = (mask & (mask - 1)) == 0;
                if (!last && pos >= bytes.Length) throw new InvalidDataException("Truncated counts");
                int count = last ? left : bytes[pos++];
                if (count <= 0 || count > left) throw new InvalidDataException("Invalid count");
                counts[BitOperations.TrailingZeroCount(mask)] = count;
                left -= count;
            }
        }
        byte[]? slots = null;
        if (p.Kind == Detail.Indexed)
        {
            int cursor = pos;
            for (int i = 0; i < n; i++) Positions.Validate(groups[i], p.Size(i), bytes, ref cursor);
            slots = bytes[pos..cursor];
            pos = cursor;
        }
        Guard.Require(pos == bytes.Length, "Trailing bytes");
        return p with { Groups = groups, Slots = slots };
    }
}
