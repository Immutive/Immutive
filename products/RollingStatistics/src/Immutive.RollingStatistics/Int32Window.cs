namespace Immutive.RollingStatistics;

/// <summary>Tracks statistics of the most recent signed 32-bit integers.</summary>
/// <remarks>Use one instance per ordered stream. Concurrent access requires external synchronization.</remarks>
public sealed class Int32Window
{
    private readonly WindowBuffer<int> buffer;
    private long sum;
    private Int128 sumSquares;

    /// <summary>Creates an empty window for 2 through 65,536 observations.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The capacity is outside that interval.</exception>
    public Int32Window(int capacity) => buffer = new(capacity, int.MinValue, int.MaxValue);

    /// <summary>The number of observations currently in the window.</summary>
    public int Count => buffer.Count;

    /// <summary>The maximum number of observations retained.</summary>
    public int Capacity => buffer.Capacity;

    /// <summary>Includes this sample, evicting the oldest when full, and returns the updated statistics.</summary>
    public WindowStatistics Push(int value)
    {
        int old = buffer.Replace(value);
        sum += (long)value - old;
        sumSquares += (long)value * value - (long)old * old;
        var (min, max) = buffer.Range;

        // Count <= 2^16, |sum| <= 2^47. The numerator terms fit in 95 bits.
        // Keep the numerator exact even when the two terms nearly cancel.
        Int128 numerator = Count * sumSquares - (Int128)sum * sum;
        double variance = Count == 1 ? double.NaN
            : Binary64.Divide((UInt128)numerator, (uint)Count * (uint)(Count - 1));
        return new(Count, (double)sum / Count, variance, min, max);
    }
}
