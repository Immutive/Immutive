using System.Numerics;

// Signed 32-bit samples in the instrument's smallest unit. No rounding at ingress.
internal sealed class TickWindow
{
    const int Block = 16;
    readonly int[] ring;
    readonly (int Min, int Max)[] ranges;
    int next, count;
    long sum;
    Int128 sumSquares;

    public TickWindow(int width)
    {
        if (width is < 2 or > 65536) throw new ArgumentOutOfRangeException(nameof(width));
        ring = new int[width];
        int size = (int)BitOperations.RoundUpToPowerOf2((uint)((width + Block - 1) / Block));
        ranges = new (int, int)[2 * size];
        Array.Fill(ranges, (int.MaxValue, int.MinValue));
    }

    public (double Mean, double Variance, double Min, double Max) Push(double value)
    {
        if (!(value >= int.MinValue && value <= int.MaxValue) || (int)value != value)
            throw new ArgumentOutOfRangeException(nameof(value));
        int x = (int)value;
        int old = ring[next]; // unfilled entries are zero
        if (count < ring.Length) count++;
        sum += (long)x - old;
        sumSquares += (long)x * x - (long)old * old;
        ring[next] = x;

        int block = next / Block, start = block * Block;
        int end = Math.Min(start + Block, count);
        int lo = x, hi = x;
        for (int i = start; i < end; i++)
        {
            lo = Math.Min(lo, ring[i]);
            hi = Math.Max(hi, ring[i]);
        }
        int j = ranges.Length / 2 + block;
        ranges[j] = (lo, hi);
        while (j > 1)
        {
            var other = ranges[j ^ 1];
            lo = Math.Min(lo, other.Min);
            hi = Math.Max(hi, other.Max);
            j >>= 1;
            if (ranges[j] == (lo, hi)) break;
            ranges[j] = (lo, hi);
        }
        if (++next == ring.Length) next = 0;

        // count <= 2^16, |sum| <= 2^47 and both numerator terms <= 2^94.
        Int128 numerator = count * sumSquares - (Int128)sum * sum;
        double variance = count == 1 ? double.NaN : (double)numerator / ((double)count * (count - 1));
        return ((double)sum / count, variance, ranges[1].Min, ranges[1].Max);
    }
}
