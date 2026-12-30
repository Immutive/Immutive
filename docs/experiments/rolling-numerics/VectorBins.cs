using System.Numerics;

// Exact binary64 reductions. Each signed base-2^64 bin receives at most
// 65536 terms. All scratch storage belongs to the current call.
internal static class VectorBins
{
    internal static double Sum(ReadOnlySpan<double> x) => Reduce(x, default, false);

    internal static double Dot(ReadOnlySpan<double> x, ReadOnlySpan<double> y)
    {
        if (x.Length != y.Length)
            throw new ArgumentException("Lengths must match.", nameof(y));
        return Reduce(x, y, false);
    }

    internal static double Norm(ReadOnlySpan<double> x) => Reduce(x, x, true);

    private static double Reduce(ReadOnlySpan<double> x, ReadOnlySpan<double> y, bool norm)
    {
        if (x.Length is < 1 or > 65536)
            throw new ArgumentOutOfRangeException(nameof(x));
        bool product = !y.IsEmpty;
        Span<Int128> bins = stackalloc Int128[product ? 66 : 33];
        bins.Clear();
        UInt128 used = 0;
        int infinity = 0;
        for (int i = 0; i < x.Length; ++i)
        {
            double a = x[i], b = product ? y[i] : 1;
            if (!double.IsFinite(a) || !double.IsFinite(b))
            {
                // Only nonfinite inputs reach this multiplication. The sign
                // of an infinite product is exact, and 0 * infinity is NaN.
                double term = a * b;
                if (double.IsNaN(term)) return double.NaN;
                int sign = term < 0 ? -1 : 1;
                if (infinity != 0 && sign != infinity) return double.NaN;
                infinity = sign;
                continue;
            }
            if (a == 0 || b == 0 || infinity != 0) continue;

            var (m, shift) = Parts(a);
            UInt128 magnitude = m;
            if (product)
            {
                var (factor, extra) = norm ? (m, shift) : Parts(b);
                magnitude *= factor;
                shift += extra;
            }
            RealWindow.Add(bins, ref used, magnitude, shift, (a < 0) != (b < 0) ? -1 : 1);
        }
        if (infinity != 0) return infinity * double.PositiveInfinity;
        if (used == 0) return 0;

        Span<ulong> digits = stackalloc ulong[bins.Length + 1];
        int first = (int)UInt128.TrailingZeroCount(used);
        int length = RealWindow.Normalize(bins, used, first, 1, digits, out bool negative);
        if (length == 0) return 0;
        digits = digits[..length];
        if (norm) return RoundedRoot(digits, first);
        double result = RealWindow.Round(digits, 1, 64 * first - (product ? 2148 : 1074));
        return negative ? -result : result;
    }

    private static (ulong Significand, int Shift) Parts(double value)
    {
        ulong bits = BitConverter.DoubleToUInt64Bits(value);
        int exponent = (int)(bits >> 52) & 2047;
        ulong fraction = bits & ((1UL << 52) - 1);
        return exponent == 0 ? (fraction, 0) : (fraction | (1UL << 52), exponent - 1);
    }

    private static double RoundedRoot(ReadOnlySpan<ulong> digits, int first)
    {
        // Norm = sqrt(digits * 2^(64*first)) * 2^-1074. Scale its
        // squared integer part so the root has one extra rounding bit.
        int top = 64 * (digits.Length + first) - 1 - BitOperations.LeadingZeroCount(digits[^1]);
        int exponent = top / 2 - 1074;
        if (exponent > 1023) return double.PositiveInfinity;
        int step = Math.Max(0, exponent + 1022);
        int drop = 2 * step - 64 * first - 2;
        UInt128 head = ShiftedHead(digits, drop);

        // At most 108 bits remain. Correct the floating-point estimate to
        // floor(sqrt(head)) before testing the exact midpoint.
        ulong root = (ulong)Math.Sqrt((double)head);
        while ((UInt128)root * root > head) --root;
        while ((UInt128)(root + 1) * (root + 1) <= head) ++root;
        ulong kept = root >> 1;
        if ((root & 1) != 0 && ((kept & 1) != 0 ||
            (UInt128)root * root != head || RealWindow.HasTail(digits, drop)))
            ++kept;
        return BitConverter.UInt64BitsToDouble(((ulong)step << 52) + kept);
    }

    private static UInt128 ShiftedHead(ReadOnlySpan<ulong> digits, int drop)
    {
        // Negative drop pads the bottom with zeros, including for subnormals.
        int index = drop >> 6;
        int offset = drop & 63;
        UInt128 head = ((UInt128)At(digits, index + 1) << 64) | At(digits, index);
        if (offset == 0) return head;
        return (head >> offset) | ((UInt128)At(digits, index + 2) << (128 - offset));
    }

    private static ulong At(ReadOnlySpan<ulong> digits, int index) =>
        index < 0 || index >= digits.Length ? 0 : digits[index];
}
