using System.Numerics;

namespace Immutive.RollingStatistics;

internal static class Binary64
{
    public static double Divide(UInt128 value, uint divisor)
    {
        if (value <= (UInt128.One << 53))
            return (double)(ulong)value / divisor;

        // Avoid rounding to binary64 twice for large variance numerators.
        Span<ulong> digits = stackalloc ulong[] { unchecked((ulong)value), (ulong)(value >> 64) };
        return Round(digits, divisor, 0);
    }

    // Round the nonnegative little-endian magnitude times 2^power divided by divisor.
    internal static double Round(ReadOnlySpan<ulong> digits, uint divisor, int power)
    {
        int n = digits.Length;
        while (n > 0 && digits[n - 1] == 0) --n;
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

    private static bool HasTail(ReadOnlySpan<ulong> digits, int bits)
    {
        if (bits <= 0) return false;
        int full = bits / 64;
        for (int i = 0; i < full; ++i)
            if (digits[i] != 0) return true;
        return (digits[full] & ((1UL << (bits % 64)) - 1)) != 0;
    }
}
