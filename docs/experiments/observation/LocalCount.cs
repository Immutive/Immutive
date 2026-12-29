// One integer per version. The predicate must be pure and total on every window.
internal sealed class LocalCount(int width, Func<ReadOnlySpan<bool>, bool> matches)
{
    private const int Block = 4096;
    private readonly int size = width > 0 ? width : throw new ArgumentOutOfRangeException(nameof(width));
    private readonly Func<ReadOnlySpan<bool>, bool> match = matches ?? throw new ArgumentNullException(nameof(matches));

    public int Build(Row row) => Count(row, false, out _);
    public bool Scan(Row row, out int evaluations) => Count(row, true, out evaluations) != 0;

    private int Count(Row row, bool stopAtFirst, out int evaluations)
    {
        evaluations = 0;
        if (row.Length < size) return 0;

        // Copy consecutive starts in blocks, overlapping by size - 1 across boundaries.
        int starts = row.Length - size + 1;
        int batch = Math.Min(starts, Math.Max(Block, size));
        int capacity = batch + (size - 1);
        Span<bool> buffer = capacity <= 2 * Block ? stackalloc bool[capacity] : new bool[capacity];
        int count = 0;
        while (evaluations < starts)
        {
            int take = Math.Min(batch, starts - evaluations);
            row.CopyTo(evaluations, buffer[..(take + (size - 1))]);
            for (int i = 0; i < take; i++)
            {
                evaluations++;
                if (!match(buffer.Slice(i, size))) continue;
                if (stopAtFirst) return 1;
                count++;
            }
        }
        return count;
    }

    // Caller guarantees count belongs to before and after differs only at index.
    public int Update(int count, Row before, Row after, int index, out int evaluations)
    {
        if (before.Length != after.Length) throw new ArgumentException("Expected a replacement.", nameof(after));
        if ((uint)index >= (uint)before.Length) throw new ArgumentOutOfRangeException(nameof(index));
        evaluations = 0;
        if (before.Length < size) return count;

        int first = Math.Max(0, index - size + 1);
        int last = Math.Min(index, before.Length - size);
        int length = last - first + size;
        Span<bool> buffer = length <= 2 * Block ? stackalloc bool[length] : new bool[length];
        before.CopyTo(first, buffer);
        bool replacement = after[index];
        if (buffer[index - first] == replacement) return count;

        for (int i = 0; i <= last - first; i++)
            if (match(buffer.Slice(i, size))) count--;
        buffer[index - first] = replacement;
        for (int i = 0; i <= last - first; i++)
            if (match(buffer.Slice(i, size))) count++;
        evaluations = 2 * (last - first + 1);
        return count;
    }
}

// Bind the count and predicate to this exact version. Never accept a caller's change hint.
internal readonly struct Counted
{
    private readonly LocalCount rule;
    private readonly int count;
    public Row Data { get; }
    public bool Found => count > 0;

    public Counted(Row row, LocalCount rule) : this(row, rule, rule.Build(row)) { }
    private Counted(Row row, LocalCount rule, int count) => (Data, this.rule, this.count) = (row, rule, count);

    public Counted Set(int index, bool bit)
    {
        var next = Data.Set(index, bit);
        return next == Data ? this : new(next, rule, rule.Update(count, Data, next, index, out _));
    }
}
