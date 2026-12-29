// Register the family of all four-bit existential queries before any predicate is known.
// The data and predicate can be compiled independently, on different sides of an API.
internal readonly record struct Seen4(ushort Bits)
{
    public bool Any(Question4 later) => (Bits & later.Accepts) != 0;
    public static Seen4 Read(Row row) => Collect(row, null);

    internal static Seen4 Collect(Row row, int[]? counts)
    {
        Span<bool> block = stackalloc bool[4096];
        int seen = 0, suffix = 0;
        for (int offset = 0; offset < row.Length;)
        {
            var part = block[..Math.Min(block.Length, row.Length - offset)];
            row.CopyTo(offset, part);
            foreach (bool bit in part)
            {
                suffix = ((suffix << 1) | (bit ? 1 : 0)) & 15;
                if (++offset < 4) continue;
                seen |= 1 << suffix;
                if (counts != null) counts[suffix]++;
            }
        }
        return new((ushort)seen);
    }
}

internal readonly record struct Question4(ushort Accepts)
{
    public static Question4 Where(Func<ReadOnlySpan<bool>, bool> test)
    {
        Span<bool> bits = stackalloc bool[4];
        int accept = 0;
        for (int pattern = 0; pattern < 16; pattern++)
        {
            for (int i = 0; i < 4; i++) bits[i] = (pattern & (8 >> i)) != 0;
            if (test(bits)) accept |= 1 << pattern;
        }
        return new((ushort)accept);
    }
}

// Only the writer needs the counts and original row. A reader receives the two-byte Seen4.
internal sealed class Tracked4
{
    private readonly Row row;
    private readonly int[] counts;
    public Seen4 Seen { get; }

    public Tracked4(Row data)
    {
        row = data;
        counts = new int[16];
        Seen = Seen4.Collect(data, counts);
    }
    private Tracked4(Row data, int[] frequencies, Seen4 mask) => (row, counts, Seen) = (data, frequencies, mask);

    public Tracked4 Set(int index, bool value)
    {
        var next = row.Set(index, value);
        if (next == row) return this;
        int start = Math.Max(index - 3, 0);
        int length = index - start + Math.Min(4, row.Length - index);
        Span<bool> around = stackalloc bool[length];
        row.CopyTo(start, around);
        int mask = Seen.Bits;
        var updated = (int[])counts.Clone();
        for (int i = 0; i + 4 <= length; i++)
        {
            int before = 0;
            for (int j = 0; j < 4; j++) before = before * 2 + (around[i + j] ? 1 : 0);
            int after = before ^ (8 >> (index - start - i));
            if (--updated[before] == 0) mask &= ~(1 << before);
            if (++updated[after] == 1) mask |= 1 << after;
        }
        return new(next, updated, new((ushort)mask));
    }
}
