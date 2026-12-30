using System.Numerics;

namespace Immutive.RollingStatistics;

/// <summary>Tracks statistics of the most recent binary64 samples.</summary>
/// <remarks>Use one instance per ordered stream. Concurrent access requires external synchronization.</remarks>
public sealed class DoubleWindow
{
    private readonly WindowBuffer<double> buffer;
    private int nan, positive, negative;

    // Units are 2^-1074 and 2^-2148. A finite input has at most 2098
    // integer bits. Each independent base-2^64 bin holds <= 65536 terms,
    // so even after scaling by the count its magnitude needs <= 96 bits.
    private readonly Int128[] sum = new Int128[33];
    private readonly Int128[] squares = new Int128[66];
    private UInt128 usedSum, usedSquares;

    /// <summary>Creates an empty window for 2 through 65,536 observations.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The capacity is outside that interval.</exception>
    public DoubleWindow(int capacity) =>
        buffer = new(capacity, double.NegativeInfinity, double.PositiveInfinity);

    /// <summary>The number of observations currently in the window.</summary>
    public int Count => buffer.Count;

    /// <summary>The maximum number of observations retained.</summary>
    public int Capacity => buffer.Capacity;

    /// <summary>Includes this sample, evicting the oldest when full, and returns the updated statistics.</summary>
    /// <remarks>
    /// A NaN in the window makes all four statistics NaN. Infinities participate in the
    /// extrema, make the variance NaN and give an infinite mean unless both signs occur.
    /// The effect of each non-finite sample ends as soon as that sample leaves.
    /// </remarks>
    public WindowStatistics Push(double value)
    {
        if (value == 0) value = 0; // Treat either signed zero as positive zero.
        Update(buffer.Replace(value), -1);
        Update(value, 1);

        if (nan != 0)
            return new(Count, double.NaN, double.NaN, double.NaN, double.NaN);
        var (min, max) = buffer.Range;
        if (positive + negative != 0)
        {
            double mean = positive == 0 ? double.NegativeInfinity :
                negative == 0 ? double.PositiveInfinity : double.NaN;
            return new(Count, mean, double.NaN, min, max);
        }
        if (min == max)
            return new(Count, min, Count == 1 ? double.NaN : 0, min, max);
        var (average, variance) = Moments();
        return new(Count, average, variance, min, max);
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
        int exponent = (int)((bits >> 52) & 2047);
        ulong significand = bits & ((1UL << 52) - 1);
        if (exponent != 0) significand |= 1UL << 52;
        int shift = Math.Max(0, exponent - 1);
        Add(sum, ref usedSum, significand, shift, x < 0 ? -direction : direction);
        Add(squares, ref usedSquares, (UInt128)significand * significand, 2 * shift, direction);
    }

    private static void Add(Span<Int128> bins, ref UInt128 used, UInt128 term, int shift, int sign)
    {
        int index = shift / 64;
        int offset = shift % 64;
        UInt128 low = term << offset;
        Change(bins, ref used, index, unchecked((ulong)low), sign);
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
        int count = Count;
        Span<ulong> s = stackalloc ulong[34];
        Span<ulong> numerator = stackalloc ulong[68];
        int first = usedSum == 0 ? 0 : (int)UInt128.TrailingZeroCount(usedSum);
        int length = Normalize(sum, usedSum, first, 1, s, out bool minus);
        s = s[..length];
        double mean = Binary64.Round(s, (uint)count, 64 * first - 1074);
        if (minus) mean = -mean;

        // The sample variance is (n*Q - S*S)/(n*(n-1)) in units of 2^-2148.
        int origin = (int)UInt128.TrailingZeroCount(usedSquares);
        if (length != 0) origin = Math.Min(origin, 2 * first);
        int size = Normalize(squares, usedSquares, origin, count, numerator, out _);
        numerator = numerator[..size];
        if (length != 0)
            SubtractSquare(numerator[(2 * first - origin)..], s);
        double variance = Binary64.Round(numerator, (uint)count * (uint)(count - 1), 64 * origin - 2148);
        return (mean, variance);
    }

    // Propagate signed carries just once for this result. Keep the bins
    // untouched so any old observation can be removed exactly.
    private static int Normalize(ReadOnlySpan<Int128> bins, UInt128 used, int first, int scale,
        Span<ulong> digits, out bool negative)
    {
        int end = 128 - (int)UInt128.LeadingZeroCount(used);
        Int128 carry = 0;
        int n = 0;
        for (int i = first; i < end; ++i)
        {
            carry += bins[i] * scale;
            digits[n++] = unchecked((ulong)carry);
            carry >>= 64;
        }
        negative = carry < 0;
        if (carry != 0) digits[n++] = unchecked((ulong)carry);
        if (negative)
        {
            // Convert the two's complement representation to a magnitude.
            ulong increment = 1;
            for (int i = 0; i < n; ++i)
            {
                digits[i] = unchecked(~digits[i] + increment);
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
            // With B = 2^64, carry <= B-1. The product including carry
            // is at most B*(B-1). If its high digit is B-1, its low
            // digit is zero, so the subtraction cannot add a borrow.
            ulong carry = 0;
            ulong digit = s[i];
            int k = i;
            foreach (ulong factor in s)
            {
                UInt128 product = unchecked((UInt128)digit * factor + carry);
                ulong before = result[k];
                result[k++] = unchecked(before - (ulong)product);
                carry = unchecked((ulong)(product >> 64) + (before < (ulong)product ? 1u : 0u));
            }
            while (carry != 0)
            {
                ulong before = result[k];
                result[k++] = unchecked(before - carry);
                carry = before < carry ? 1u : 0u;
            }
        }
    }
}
