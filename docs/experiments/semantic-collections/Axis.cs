// Finite binary64 values, numeric order (+0 equals -0). No caller-supplied comparer.
internal abstract class Axis(int count, bool descending)
{
    public int Count { get; } = count;
    public bool Descending { get; } = descending;

    protected static void Finite(double x)
    {
        if (!double.IsFinite(x)) throw new ArgumentOutOfRangeException(nameof(x));
    }

    protected void CheckIndex(int i)
    {
        if ((uint)i >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(i));
    }

    protected void CheckSlice(int start, int length)
    {
        if ((uint)start > (uint)Count || (uint)length > (uint)(Count - start))
            throw new ArgumentOutOfRangeException(nameof(length));
    }

    public double this[int i] { get { CheckIndex(i); return Read(i); } }
    protected abstract double Read(int i);
    public abstract double Sum();
    public abstract double[] ToArray();

    public int LowerBound(double key)
    {
        Finite(key);
        return Bound(key, false);
    }

    public (int Start, int Count) Range(double low, double high)
    {
        Finite(low);
        Finite(high);
        if (high < low) throw new ArgumentOutOfRangeException(nameof(high));
        int first = Bound(Descending ? high : low, false);
        return (first, Bound(Descending ? low : high, true) - first);
    }

    protected bool Before(double x, double key) => Descending ? x > key : x < key;

    protected virtual int Bound(double key, bool upper)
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

internal abstract class StoredAxis : Axis
{
    private readonly double[] data;
    private readonly int offset;
    protected sealed override double Read(int i) => data[offset + i];

    public sealed override double[] ToArray() => data.AsSpan(offset, Count).ToArray();

    public sealed override double Sum()
    {
        double total = 0;
        foreach (double value in data.AsSpan(offset, Count)) total += value;
        return total;
    }

    protected StoredAxis(ReadOnlySpan<double> source, bool down, bool strict) : base(source.Length, down)
    {
        data = source.ToArray();
        double previous = down ? double.PositiveInfinity : double.NegativeInfinity;
        foreach (double value in data)
        {
            Finite(value);
            CheckPair(previous, value, strict);
            previous = value;
        }
    }

    protected StoredAxis(StoredAxis source, int start, int length) : base(length, source.Descending)
    {
        source.CheckSlice(start, length);
        data = source.data;
        offset = source.offset + start;
    }

    private void CheckPair(double left, double right, bool strict)
    {
        if (Before(right, left) || (strict && left == right))
            throw new ArgumentException("Order violation");
    }

    // The sealed factories below supply only already verified snapshots of the right strength.
    protected StoredAxis(Axis source, int index, double value, bool strict)
        : base(source.Count, source.Descending)
    {
        CheckIndex(index);
        Finite(value);
        if (index > 0) CheckPair(source[index - 1], value, strict);
        if (index + 1 < Count) CheckPair(value, source[index + 1], strict);
        data = source.ToArray();
        data[index] = value;
    }
}

internal sealed class SortedAxis : StoredAxis
{
    private SortedAxis(ReadOnlySpan<double> x, bool down) : base(x, down, false) { }
    private SortedAxis(SortedAxis x, int i, int n) : base(x, i, n) { }
    private SortedAxis(SortedAxis x, int i, double v) : base(x, i, v, false) { }
    public static SortedAxis Copy(ReadOnlySpan<double> values, bool descending = false) => new(values, descending);
    public SortedAxis Slice(int start, int count) => new(this, start, count);
    public SortedAxis With(int index, double value) => new(this, index, value);
}

internal sealed class StrictAxis : StoredAxis
{
    private StrictAxis(ReadOnlySpan<double> x, bool down) : base(x, down, true) { }
    private StrictAxis(StrictAxis x, int i, int n) : base(x, i, n) { }
    private StrictAxis(StrictAxis x, int i, double v) : base(x, i, v, true) { }
    internal StrictAxis(UniformAxis x, int i, double v) : base(x, i, v, true) { }
    public static StrictAxis Copy(ReadOnlySpan<double> values, bool descending = false) => new(values, descending);
    public StrictAxis Slice(int start, int count) => new(this, start, count);
    public StrictAxis With(int index, double value) => new(this, index, value);
}

internal sealed class UniformAxis : Axis
{
    private readonly double origin, step;
    private readonly int offset;

    private UniformAxis(double start, double step, int count, int offset) : base(count, step < 0)
        => (origin, this.step, this.offset) = (start, step, offset);

    public static UniformAxis Create(double start, double step, int count)
    {
        Finite(start);
        Finite(step);
        if (step == 0) throw new ArgumentOutOfRangeException(nameof(step));
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var axis = new UniformAxis(start, step, count, 0);
        if (count < 2) return axis;
        double last = axis.Read(count - 1);
        Finite(last);
        // FMA rounds once. A step wider than any rounding cell cannot collide.
        // Equality is insufficient (ties to even). Scan when we cannot certify the spacing.
        double m = Math.Max(Math.Abs(start), Math.Abs(last));
        if (Math.Abs(step) <= Math.BitIncrement(m) - m)
        {
            double previous = start;
            for (int i = 1; i < count; i++)
            {
                double x = axis.Read(i);
                if (!axis.Before(previous, x)) throw new ArgumentException("Rounded knots coincide");
                previous = x;
            }
        }
        return axis;
    }

    protected override double Read(int i) => Math.FusedMultiplyAdd(step, offset + i, origin);

    public override double[] ToArray()
    {
        var data = new double[Count];
        for (int i = 0; i < Count; i++) data[i] = Read(i);
        return data;
    }

    public override double Sum()
    {
        double total = 0;
        for (int i = 0; i < Count; i++) total += Read(i);
        return total;
    }

    public UniformAxis Slice(int start, int count)
    {
        CheckSlice(start, count);
        return new(origin, step, count, offset + start);
    }

    public StrictAxis With(int index, double value) => new(this, index, value);

    protected override int Bound(double key, bool upper)
    {
        if (Count == 0) return 0;
        // The inverse is only a hint. Verify the cut on the actual represented knots.
        double estimate = (key - origin) / step - offset;
        int i = (int)Math.Clamp(estimate, 0, Count - 1);
        if (Left(i))
        {
            if (i + 1 == Count || !Left(i + 1)) return i + 1;
        }
        else if (i == 0 || Left(i - 1)) return i;
        return base.Bound(key, upper);

        bool Left(int j)
        {
            double value = Read(j);
            return Before(value, key) || (upper && value == key);
        }
    }
}

internal sealed class LinearSeries
{
    private readonly Axis x;
    private readonly double[] y;

    private LinearSeries(Axis axis, ReadOnlySpan<double> values)
    {
        ArgumentNullException.ThrowIfNull(axis);
        if (axis.Count < 2 || axis.Count != values.Length) throw new ArgumentException("Mismatched samples");
        x = axis;
        y = values.ToArray();
        foreach (double v in y)
            if (!double.IsFinite(v)) throw new ArgumentException("Non-finite sample");
    }

    public static LinearSeries Create(StrictAxis axis, ReadOnlySpan<double> values) => new(axis, values);
    public static LinearSeries Create(UniformAxis axis, ReadOnlySpan<double> values) => new(axis, values);

    public double At(double key)
    {
        int i = x.LowerBound(key);
        if (i < x.Count && key == x[i]) return y[i];
        if (i == 0 || i == x.Count) throw new ArgumentOutOfRangeException(nameof(key));
        double left = x[i - 1], right = x[i];
        double a = y[i - 1], b = y[i];
        // Measure from the nearer knot: rounding a weight to one can lose the entire residual.
        if (Math.Abs(right - key) < Math.Abs(key - left))
        {
            (left, right) = (right, left);
            (a, b) = (b, a);
        }
        double dx = right - left, distance = key - left;
        bool wide = !double.IsFinite(dx);
        if (wide) dx = right / 2 - left / 2;
        double t = (wide ? distance / 2 : distance) / dx;
        double delta = b - a;
        double result;
        if (t < 2.2250738585072014e-308)
        {
            // Scale before division to keep a tiny weight times a large ordinate representable.
            double scaled = Math.ScaleB(distance, wide ? 1019 : 1020) / dx;
            result = a + Math.ScaleB(scaled * (b / 2 - a / 2), -1019);
        }
        else result = double.IsFinite(delta) ? a + t * delta : (1 - t) * a + t * b;
        return Math.Clamp(result, Math.Min(a, b), Math.Max(a, b));
    }
}

internal sealed class NonNegative
{
    private readonly double[] values;
    private NonNegative(double[] verified) => values = verified;
    public int Count => values.Length;
    public double this[int i] => (uint)i < (uint)Count ? values[i] : throw new ArgumentOutOfRangeException(nameof(i));
    private static void Check(double v)
    {
        if (v < 0 || !double.IsFinite(v)) throw new ArgumentOutOfRangeException(nameof(v));
    }

    public static NonNegative Copy(ReadOnlySpan<double> source)
    {
        double[] copy = source.ToArray();
        foreach (double v in copy) Check(v);
        return new(copy);
    }

    public NonNegative With(int index, double value)
    {
        if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
        Check(value);
        double[] copy = (double[])values.Clone();
        copy[index] = value;
        return new(copy);
    }
}
