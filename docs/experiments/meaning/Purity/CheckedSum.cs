// A segment records the range of its prefix sums, including the empty prefix.
// At most Int32.MaxValue Int64 terms fit in a Shared<T>, so every exact sum
// fits in Int128. Only the root starts at zero in the actual LINQ sequence.
internal readonly record struct CheckedSum
{
    private readonly Int128 total, minimum, maximum;

    private CheckedSum(Int128 total, Int128 minimum, Int128 maximum)
        => (this.total, this.minimum, this.maximum) = (total, minimum, maximum);

    public static CheckedSum Of(long x) => new(x, Math.Min(0L, x), Math.Max(0L, x));

    public static CheckedSum Combine(CheckedSum left, CheckedSum right) => new(
        left.total + right.total,
        Int128.Min(left.minimum, left.total + right.minimum),
        Int128.Max(left.maximum, left.total + right.maximum));

    public long Value => minimum < long.MinValue || maximum > long.MaxValue
        ? throw new OverflowException()
        : (long)total;
}
