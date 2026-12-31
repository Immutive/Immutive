namespace Immutive.Axes;

/// <summary>Finite coordinates with a fixed numeric ordering. Signed zeros compare equal.</summary>
public abstract class OrderedAxis
{
    private protected OrderedAxis(int count, bool descending)
    {
        Count = count;
        Descending = descending;
    }

    /// <summary>Number of coordinates.</summary>
    public int Count { get; }

    /// <summary>True when larger values precede smaller ones, even for an empty slice.</summary>
    public bool Descending { get; }

    /// <summary>Returns the coordinate at a zero-based index.</summary>
    public double this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            return Read(index);
        }
    }

    /// <summary>Returns a copy independent of this axis.</summary>
    public abstract double[] ToArray();

    /// <summary>Returns a view of a contiguous range in the same order.</summary>
    public abstract OrderedAxis Slice(int start, int count);

    /// <summary>
    /// Changes a single coordinate, producing a stored copy even for a generated grid.
    /// Order and the original duplicate policy are preserved.
    /// </summary>
    /// <exception cref="ArgumentException">The change violates the order or duplicate policy.</exception>
    public SampledAxis WithValue(int index, double value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        Finite(value, nameof(value));
        return new SampledAxis(this, index, value);
    }

    /// <summary>Number of elements strictly preceding the finite key in this axis's order.</summary>
    public int LowerBound(double key)
    {
        Finite(key, nameof(key));
        return Bound(key, false);
    }

    /// <summary>
    /// Finds the starting index and count of all coordinates in the inclusive numeric interval.
    /// Supply low first even for descending axes. Includes duplicates at either end.
    /// </summary>
    public (int Start, int Count) Range(double low, double high)
    {
        Finite(low, nameof(low));
        Finite(high, nameof(high));
        ArgumentOutOfRangeException.ThrowIfLessThan(high, low);
        int first = Bound(Descending ? high : low, false);
        return (first, Bound(Descending ? low : high, true) - first);
    }

    private protected static void Finite(double value, string parameter)
    {
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(parameter);
    }

    private protected void CheckSlice(int start, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start, Count);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Count - start);
    }

    private protected abstract double Read(int index);
    private protected bool Before(double x, double key) => Descending ? x > key : x < key;

    private protected virtual int Bound(double key, bool upper)
    {
        int lo = 0, hi = Count;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            double x = Read(mid);
            if (Before(x, key) || (upper && x == key)) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
}
