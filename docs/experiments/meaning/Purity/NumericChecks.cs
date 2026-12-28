using System.Numerics;

internal static class NumericChecks
{
    public static void Run()
    {
        long[] terms = [long.MinValue, long.MaxValue, -2, -1, 0, 1, 2];
        long[] sequence = new long[6];
        int count = 0, overflow = 0;
        Enumerate(0);
        Console.WriteLine($"Int64: {count} ordered sums matched LINQ, including {overflow} overflows.");
        DecimalChecks();

        void Enumerate(int position)
        {
            if (position < sequence.Length)
            {
                foreach (long value in terms)
                {
                    sequence[position] = value;
                    Enumerate(position + 1);
                }
                return;
            }
            CheckedSum Pair(int i) => CheckedSum.Combine(CheckedSum.Of(sequence[i]), CheckedSum.Of(sequence[i + 1]));
            var a = Pair(0);
            var b = Pair(2);
            var c = Pair(4);
            var total = CheckedSum.Combine(CheckedSum.Combine(a, b), c);
            var expected = Try(() => sequence.Sum(x => x));
            if (total != CheckedSum.Combine(a, CheckedSum.Combine(b, c)) || Try(() => total.Value) != expected)
                throw new InvalidOperationException($"Incorrect Int64 prefix summary for {string.Join(", ", sequence)}");
            if (expected == null) overflow++;
            count++;
        }
    }

    private static void DecimalChecks()
    {
        decimal[] terms = [
            0m, 0.00m, new(0, 0, 0, false, 28), new(0, 0, 0, true, 0), new(0, 0, 0, true, 28),
            0.0000000000000000000000000001m, 0.4m, 0.5m, 1m, 1.00m, -1m,
            7.9228162514264337593543950335m, 7922816251426433759354395033.5m,
            10000000000000000000000000000m, decimal.MaxValue, decimal.MinValue
        ];
        int verified = 0, fallback = 0, regroupingDifferences = 0;
        foreach (var x in terms)
        foreach (var y in terms)
        foreach (var z in terms)
        {
            decimal[] values = [x, y, z];
            var expected = Try(() => values.Sum(x => x));
            var a = MoneySum.Of(x);
            var b = MoneySum.Of(y);
            var c = MoneySum.Of(z);
            var left = MoneySum.Combine(MoneySum.Combine(a, b), c);
            var right = MoneySum.Combine(a, MoneySum.Combine(b, c));
            if (MoneySum.Identical(x, y) != SameBits(x, y) || left.Safe != Exact(values) || right.Safe != left.Safe ||
                left.Safe && (!SameBits(left.Value, expected) || !SameBits(right.Value, expected)))
                throw new InvalidOperationException($"Incorrect decimal certificate for {x}, {y}, {z}");
            if (left.Safe) verified++; else fallback++;
            if (!SameBits(Try(() => x + (y + z)), expected)) regroupingDifferences++;
        }
        // 10^28 + 0.4 + 0.4 rounds twice, whereas 10^28 + (0.4 + 0.4) rounds up.
        if (verified == 0 || fallback == 0 || regroupingDifferences == 0)
            throw new InvalidOperationException("Missing decimal boundary cases");
        Console.WriteLine($"Decimal: {verified} exact triples (same bits), {fallback} fallbacks, " +
            $"{regroupingDifferences} differences from unguarded right grouping.");
    }

    // Independent oracle: align all unsigned coefficients at the largest scale.
    private static bool Exact(decimal[] values)
    {
        int scale = values.Max(v => v.Scale);
        BigInteger sum = 0;
        foreach (decimal value in values)
        {
            if (decimal.IsNegative(value)) return false;
            var bits = decimal.GetBits(value);
            var coefficient = (uint)bits[0] + ((BigInteger)(uint)bits[1] << 32) + ((BigInteger)(uint)bits[2] << 64);
            sum += coefficient * BigInteger.Pow(10, scale - value.Scale);
        }
        return sum < (BigInteger.One << 96);
    }

    private static bool SameBits(decimal? a, decimal? b) => a is decimal x && b is decimal y
        ? decimal.GetBits(x).SequenceEqual(decimal.GetBits(y))
        : a == null && b == null;

    private static T? Try<T>(Func<T> read) where T : struct
    {
        try { return read(); }
        catch (OverflowException) { return null; }
    }
}
