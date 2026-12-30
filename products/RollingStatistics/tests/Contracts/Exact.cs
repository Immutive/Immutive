using System.Numerics;
using Immutive.RollingStatistics;

// Recompute a window from scratch as arbitrary precision multiples of the
// smallest positive binary64. No eviction logic or product helpers are shared.
internal static class Exact
{
    internal static WindowStatistics Evaluate(ReadOnlySpan<double> samples)
    {
        int n = samples.Length;
        BigInteger sum = 0, squares = 0;
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        foreach (double x in samples)
        {
            if (double.IsNaN(x))
                return new(n, double.NaN, double.NaN, double.NaN, double.NaN);
            min = Math.Min(x, min);
            max = Math.Max(x, max);
            if (!double.IsFinite(x)) continue;
            long bits = BitConverter.DoubleToInt64Bits(Math.Abs(x));
            int exponent = (int)(bits >> 52);
            long fraction = bits % (1L << 52);
            BigInteger units = exponent == 0 ? fraction :
                new BigInteger(fraction + (1L << 52)) << (exponent - 1);
            sum += x < 0 ? -units : units;
            squares += units * units;
        }
        if (!double.IsFinite(min) || !double.IsFinite(max))
            return new(n, double.IsNaN(min + max) ? double.NaN : min + max, double.NaN, min, max);
        return new(n, Ratio(sum, new BigInteger(n) << 1074),
            n == 1 ? double.NaN : Ratio(n * squares - sum * sum, new BigInteger(n) * (n - 1) << 2148),
            min, max);
    }

    // Find the representable spacing at this magnitude. Compare exact
    // distances on either side, with even parity breaking a tie.
    private static double Ratio(BigInteger numerator, BigInteger denominator)
    {
        if (numerator.IsZero) return 0;
        if (numerator.Sign < 0) return -Ratio(-numerator, denominator);
        int exponent = (int)(numerator.GetBitLength() - denominator.GetBitLength());
        if (numerator << Math.Max(0, -exponent) < denominator << Math.Max(0, exponent))
            exponent--;
        if (exponent > 1023) return double.PositiveInfinity;
        int spacing = Math.Max(-1074, exponent - 52);
        numerator <<= Math.Max(0, -spacing);
        denominator <<= Math.Max(0, spacing);
        var lower = BigInteger.DivRem(numerator, denominator, out var distance);
        var upperDistance = denominator - distance;
        if (distance > upperDistance || (distance == upperDistance && !lower.IsEven)) lower++;
        return Math.ScaleB((double)lower, spacing);
    }
}
