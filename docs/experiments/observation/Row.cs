// Immutable input shared by all three strategies. Only indexed rows use the byte field.
// Build splits in half. Join deliberately does not rebalance (single splices in the experiment).
internal sealed partial class Row
{
    private const int PageSize = 64;
    private readonly Row? left, right;
    private readonly bool[]? page;
    private readonly Segments? table;
    private readonly byte summary;
    public int Length { get; }
    public bool Found => (table ?? throw new InvalidOperationException("Unindexed row.")).Found(summary);

    private Row(bool[] data, Segments? table)
    {
        page = data;
        Length = data.Length;
        this.table = table;
        if (table != null) summary = table.Summarize(data);
    }

    private Row(Row left, Row right)
    {
        this.left = left;
        this.right = right;
        Length = checked(left.Length + right.Length);
        table = left.table;
        if (table != null) summary = table.Join(left.summary, right.summary);
    }

    public static Row Build(ReadOnlySpan<bool> bits, Segments? table = null) =>
        bits.Length <= PageSize ? new(bits.ToArray(), table) :
        new(Build(bits[..(bits.Length / 2)], table), Build(bits[(bits.Length / 2)..], table));

    public Row Join(Row other)
    {
        if (other.table != table) throw new ArgumentException("Incompatible observation.", nameof(other));
        return new(this, other);
    }

    public bool this[int i] => page != null ? page[i] :
        i < left!.Length ? left[i] : right![i - left.Length];

    public Row Set(int i, bool value)
    {
        if (page != null)
        {
            if (page[i] == value) return this;
            var copy = (bool[])page.Clone();
            copy[i] = value;
            return new(copy, table);
        }
        if (i < left!.Length)
        {
            var next = left.Set(i, value);
            return next == left ? this : new(next, right!);
        }
        var updated = right!.Set(i - left.Length, value);
        return updated == right ? this : new(left, updated);
    }

    public void CopyTo(int start, Span<bool> destination)
    {
        if (start < 0 || start > Length - destination.Length)
            throw new ArgumentOutOfRangeException(nameof(start));
        if (page != null) { page.AsSpan(start, destination.Length).CopyTo(destination); return; }
        int cut = Math.Clamp(left!.Length - start, 0, destination.Length);
        if (cut > 0) left.CopyTo(start, destination[..cut]);
        if (cut < destination.Length) right!.CopyTo(start + cut - left.Length, destination[cut..]);
    }

    // Diagnostic only. Count the work of rebuilding this path when the bit changes.
    public (int Bits, int Joins) Path(int i)
    {
        if (page != null) return (Length, 0);
        var path = i < left!.Length ? left.Path(i) : right!.Path(i - left.Length);
        return (path.Bits, path.Joins + 1);
    }
    public int Nodes => page != null ? 1 : 1 + left!.Nodes + right!.Nodes;
}
