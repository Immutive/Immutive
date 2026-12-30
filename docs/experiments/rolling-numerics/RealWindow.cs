using System.Numerics;

internal sealed class RealWindow
{
    private const int Block = 16;
    private readonly double[] values;
    private readonly (double Min, double Max)[] tree;
    private int next, count, nan, positive, negative;

    // Units are 2^-1074 and 2^-2148. A finite input has at most 2098
    // integer bits. Each independent base-2^64 bin holds <= 65536 terms,
    // so even after scaling by the count its magnitude needs <= 96 bits.
    private readonly Int128[] sum = new Int128[33];
    private readonly Int128[] squares = new Int128[66];
    private UInt128 usedSum, usedSquares;

    internal RealWindow(int width)
    {
        if (width is < 2 or > 65536)
            throw new ArgumentOutOfRangeException(nameof(width));
        values = new double[width];
        int leaves = (int)BitOperations.RoundUpToPowerOf2((uint)((width + Block - 1) / Block));
        tree = new (double, double)[2 * leaves];
        Array.Fill(tree, (double.PositiveInfinity, double.NegativeInfinity));
    }

    internal (double Mean, double Variance, double Min, double Max) Push(double value)
    {
        if (count == values.Length)
            Update(values[next], -1);
        else
            count++;
        values[next] = value;
        Update(value, 1);
        UpdateRange(next / Block);
        if (++next == values.Length)
            next = 0;

        if (nan != 0)
            return (double.NaN, double.NaN, double.NaN, double.NaN);
        var (min, max) = tree[1];
        if (positive + negative != 0)
        {
            double mean = positive == 0 ? double.NegativeInfinity :
                negative == 0 ? double.PositiveInfinity : double.NaN;
            return (mean, double.NaN, min, max);
        }
        if (min == max)
            return (min, count == 1 ? double.NaN : 0, min, max);
        var (average, variance) = Moments();
        return (average, variance, min, max);
    }

    private void UpdateRange(int block)
    {
        int start = block * Block;
        int end = Math.Min(start + Block, count);
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int i = start; i < end; ++i)
        {
            double x = values[i];
            if (x < min) min = x;
            if (x > max) max = x;
        }

        int node = tree.Length / 2 + block;
        while (tree[node] != (min, max))
        {
            tree[node] = (min, max);
            if (node == 1) break;
            var sibling = tree[node ^ 1];
            min = Math.Min(min, sibling.Min);
            max = Math.Max(max, sibling.Max);
            node >>= 1;
        }
    }

    private void Update(double x, int direction)
    {
        if (!double.IsFinite(x))
        {
            if (double.IsNaN(x)) nan += direction;
            else if (x > 0) positive += direction;
            else negative += direction;
            return;
        }
        if (x == 0) return;
        ulong bits = BitConverter.DoubleToUInt64Bits(x);
        int exponent = (int)(bits >> 52) & 2047;
        ulong significand = bits & ((1UL << 52) - 1);
        if (exponent != 0) significand |= 1UL << 52;
        int shift = Math.Max(0, exponent - 1);
        Add(sum, ref usedSum, significand, shift, x < 0 ? -direction : direction);
        Add(squares, ref usedSquares, (UInt128)significand * significand, 2 * shift, direction);
    }

    internal static void Add(Span<Int128> bins, ref UInt128 used, UInt128 term, int shift, int sign)
    {
        int index = shift / 64;
        int offset = shift % 64;
        UInt128 low = term << offset;
        Change(bins, ref used, index, (ulong)low, sign);
        Change(bins, ref used, index + 1, (ulong)(low >> 64), sign);
        if (offset != 0)
            Change(bins, ref used, index + 2, (ulong)(term >> (128 - offset)), sign);
    }

    private static void Change(Span<Int128> bins, ref UInt128 used, int index, ulong part, int sign)
    {
        if (part == 0) return;
        Int128 after = bins[index] += sign > 0 ? (Int128)part : -(Int128)part;
        UInt128 bit = UInt128.One << index;
        used = after == 0 ? used & ~bit : used | bit;
    }

    private (double Mean, double Variance) Moments()
    {
        Span<ulong> s = stackalloc ulong[34];
        Span<ulong> numerator = stackalloc ulong[68];
        int first = usedSum == 0 ? 0 : (int)UInt128.TrailingZeroCount(usedSum);
        int length = Normalize(sum, usedSum, first, 1, s, out bool minus);
        s = s[..length];
        double mean = Round(s, (uint)count, 64 * first - 1074);
        if (minus) mean = -mean;

        // The sample variance is (n*Q - S*S)/(n*(n-1)) in units of 2^-2148.
        int origin = (int)UInt128.TrailingZeroCount(usedSquares);
        if (length != 0) origin = Math.Min(origin, 2 * first);
        int size = Normalize(squares, usedSquares, origin, count, numerator, out _);
        numerator = numerator[..size];
        if (length != 0)
            SubtractSquare(numerator[(2 * first - origin)..], s);
        double variance = Round(numerator, (uint)count * (uint)(count - 1), 64 * origin - 2148);
        return (mean, variance);
    }

    // Propagate signed carries just once for this result. Keep the bins
    // untouched so any old observation can be removed exactly.
    internal static int Normalize(ReadOnlySpan<Int128> bins, UInt128 used, int first, int scale,
        Span<ulong> digits, out bool negative)
    {
        int end = 128 - (int)UInt128.LeadingZeroCount(used);
        Int128 carry = 0;
        int n = 0;
        for (int i = first; i < end; ++i)
        {
            carry += bins[i] * scale;
            digits[n++] = (ulong)carry;
            carry >>= 64;
        }
        negative = carry < 0;
        if (carry != 0) digits[n++] = (ulong)carry;
        if (negative)
        {
            // Convert the two's complement representation to a magnitude.
            ulong increment = 1;
            for (int i = 0; i < n; ++i)
            {
                digits[i] = ~digits[i] + increment;
                if (digits[i] != 0) increment = 0;
            }
        }
        return Trim(digits[..n]);
    }

    private static int Trim(ReadOnlySpan<ulong> digits)
    {
        int n = digits.Length;
        while (n > 0 && digits[n - 1] == 0) --n;
        return n;
    }

    private static void SubtractSquare(Span<ulong> result, ReadOnlySpan<ulong> s)
    {
        // n*Q >= S*S, so subtracting the nonnegative partial products
        // cannot borrow past the high end of the initialized digits.
        for (int i = 0; i < s.Length; ++i)
        {
            if (s[i] == 0) continue;
            UInt128 carry = 0;
            int k = i;
            foreach (ulong factor in s)
            {
                UInt128 product = (UInt128)s[i] * factor + carry;
                ulong before = result[k];
                result[k++] = before - (ulong)product;
                carry = (product >> 64) + (before < (ulong)product ? 1u : 0u);
            }
            while (carry != 0)
            {
                ulong before = result[k];
                result[k++] = before - (ulong)carry;
                carry = before < (ulong)carry ? 1u : 0u;
            }
        }
    }

    internal static double Round(ReadOnlySpan<ulong> digits, uint divisor, int power)
    {
        int n = Trim(digits);
        if (n == 0) return 0;
        // Normalize the leading 128 bits. The divisor has <= 32 bits,
        // leaving at least 96 quotient bits, including the rounding bit.
        int shift = BitOperations.LeadingZeroCount(digits[n - 1]);
        UInt128 head = (UInt128)digits[n - 1] << 64;
        if (n >= 2) head |= digits[n - 2];
        head <<= shift;
        if (n >= 3 && shift != 0) head |= digits[n - 3] >> (64 - shift);
        int dropped = 64 * (n - 2) - shift;
        power += dropped;

        UInt128 quotient = head / divisor;
        int top = 127 - (int)UInt128.LeadingZeroCount(quotient);
        int exponent = power + top;
        if (exponent > 1023) return double.PositiveInfinity;
        if (exponent < -1075) return 0;
        int discard = Math.Max(top - 52, -1074 - power);
        // At half the minimum subnormal, all 128 bits can be discarded.
        ulong retained = discard == 128 ? 0 : (ulong)(quotient >> discard);
        UInt128 half = UInt128.One << (discard - 1);
        UInt128 fraction = quotient & (half | (half - 1));
        if (fraction > half || (fraction == half &&
            ((retained & 1) != 0 || head != quotient * divisor || HasTail(digits, dropped))))
            retained++;

        // The retained leading bit supplies one unit of the biased exponent.
        // Addition also carries across subnormal and overflow boundaries.
        ulong bits = ((ulong)Math.Max(0, exponent + 1022) << 52) + retained;
        return BitConverter.UInt64BitsToDouble(bits);
    }

    internal static bool HasTail(ReadOnlySpan<ulong> digits, int bits)
    {
        if (bits <= 0) return false;
        int full = bits / 64;
        for (int i = 0; i < full; ++i)
            if (digits[i] != 0) return true;
        return (digits[full] & ((1UL << (bits % 64)) - 1)) != 0;
    }
}
