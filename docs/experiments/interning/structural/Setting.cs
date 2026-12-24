namespace Interning;

// Intentionally coarse application equality. The pool must preserve the other fields too.
internal sealed record Setting(int Id, string? Text, decimal Amount, float Scale, double Factor, int? Retry)
    : IInternable<Setting>
{
    public bool Equals(Setting? other) => other?.Id == Id;
    public override int GetHashCode() => Id;

    public static Setting Normalize(InterningContext c, Setting value) =>
        c.GetOrAdd<Setting, Key>(new(value));

    readonly struct Key(Setting input) : IKey<Setting>
    {
        public int Hash => int.MinValue; // stress every pair in one bucket
        public Setting Build() => input;
        public bool Matches(Setting x)
        {
            Span<int> a = stackalloc int[4], b = stackalloc int[4];
            decimal.GetBits(x.Amount, a);
            decimal.GetBits(input.Amount, b);
            return x.Id == input.Id && string.Equals(x.Text, input.Text, StringComparison.Ordinal)
                && a.SequenceEqual(b) && x.Retry == input.Retry
                && BitConverter.SingleToInt32Bits(x.Scale) == BitConverter.SingleToInt32Bits(input.Scale)
                && BitConverter.DoubleToInt64Bits(x.Factor) == BitConverter.DoubleToInt64Bits(input.Factor);
        }
    }
}

internal sealed class Plain(int id) : IInternable<Plain>
{
    public int Id { get; } = id;
    public static Plain Normalize(InterningContext c, Plain p) => c.GetOrAdd<Plain, Key>(new(p));

    readonly struct Key(Plain input) : IKey<Plain>
    {
        public int Hash => input.Id;
        public bool Matches(Plain value) => input.Id == value.Id;
        public Plain Build() => input;
    }
}
