using System.Numerics;

// A finite binary64 is significand * 2^(shift - 1074). Products need at
// most 106 significant bits before shifting. Only the aggregate is wide.
static class Exact
{
    static (long significand, int shift) Parts(double x)
    {
        ulong bits = BitConverter.DoubleToUInt64Bits(x);
        int exponent = (int)((bits >> 52) & 2047);
        long n = (long)(bits & ((1UL << 52) - 1));
        if (exponent != 0) n |= 1L << 52;
        return (x < 0 ? -n : n, Math.Max(0, exponent - 1));
    }

    public static double Reduce(double[] a, double[]? b = null, bool norm = false)
    {
        BigInteger total = BigInteger.Zero;
        double special = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (!double.IsFinite(a[i]) || (b != null && !double.IsFinite(b[i])))
            {
                // NaN wins, including infinity times zero. Infinite terms
                // of opposite signs yield NaN. Never multiply finite inputs here.
                special += b == null ? a[i] : a[i] * b[i];
                continue;
            }
            var (x, k) = Parts(a[i]);
            if (b == null) total += new BigInteger(x) << k;
            else
            {
                var (y, l) = Parts(b[i]);
                total += (BigInteger)((Int128)x * y) << (k+l);
            }
        }
        if (special != 0) return special;
        if (total.IsZero) return 0;
        if (norm) return Root(total);
        int scale = b == null ? 1074 : 2148;
        BigInteger magnitude = BigInteger.Abs(total);
        int shift = Math.Max(scale - 1074, (int)magnitude.GetBitLength() - 53);
        BigInteger n = magnitude >> shift;
        if (shift > 0)
        {
            BigInteger remainder = magnitude - (n << shift);
            BigInteger half = BigInteger.One << (shift - 1);
            if (remainder > half || (remainder == half && !n.IsEven)) n++;
        }
        // n is at most 2^53, including a carry. ScaleB is exact in range.
        return Math.ScaleB(total.Sign * (double)n, shift - scale);
    }

    static double Root(BigInteger q)
    {
        int shift = Math.Max(0, ((int)q.GetBitLength() - 1) / 2 - 52);
        UInt128 local = (UInt128)(q >> (2*shift));
        // The approximate seed plays no part in the final rounding decision.
        UInt128 n = (UInt128)Math.Sqrt((double)local);
        while (n*n > local) n--;
        while ((n+1)*(n+1) <= local) n++;
        UInt128 twice = 2*n + 1;
        BigInteger midpoint = (BigInteger)(twice*twice) << (2*shift);
        int cmp = (q << 2).CompareTo(midpoint);
        if (cmp > 0 || (cmp == 0 && (n & 1) != 0)) n++;
        return Math.ScaleB((double)n, shift - 1074);
    }
}
