namespace Immutive.Axes;

/// <summary>A strictly ordered finite grid defined by a single fused multiply-add per point.</summary>
public sealed class UniformAxis : OrderedAxis
{
    private readonly double origin, step;
    private readonly int offset;

    private UniformAxis(double start, double step, int count, int offset) : base(count, step < 0)
        => (origin, this.step, this.offset) = (start, step, offset);

    /// <summary>Step in the generating formula. Rounded adjacent differences can vary.</summary>
    public double Step => step;

    /// <summary>
    /// Defines coordinates by FusedMultiplyAdd(step, index, start). Rejects a zero step,
    /// non-finite inputs or outputs, and ties after rounding.
    /// </summary>
    public static UniformAxis Create(double start, double step, int count)
    {
        Finite(start, nameof(start));
        Finite(step, nameof(step));
        if (step == 0) throw new ArgumentOutOfRangeException(nameof(step));
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var axis = new UniformAxis(start, step, count, 0);
        if (count < 2) return axis;
        double last = axis.Read(count - 1);
        Finite(last, nameof(count));
        // FMA rounds once. A step wider than any rounding cell cannot collide.
        // Equality is insufficient (ties to even). Scan when we cannot certify the spacing.
        double m = Math.Max(Math.Abs(start), Math.Abs(last));
        if (Math.Abs(step) <= Math.BitIncrement(m) - m)
        {
            double previous = start;
            for (int i = 1; i < count; i++)
            {
                double x = axis.Read(i);
                if (!axis.Before(previous, x)) throw new ArgumentException("Rounded coordinates coincide.", nameof(step));
                previous = x;
            }
        }
        return axis;
    }

    private protected override double Read(int i) => Math.FusedMultiplyAdd(step, offset + i, origin);

    /// <inheritdoc/>
    public override double[] ToArray()
    {
        var data = new double[Count];
        for (int i = 0; i < Count; i++) data[i] = Read(i);
        return data;
    }

    /// <summary>Retains the original formula and index offset without rounding a new origin.</summary>
    public override UniformAxis Slice(int start, int count)
    {
        CheckSlice(start, count);
        return new(origin, step, count, offset + start);
    }

    private protected override int Bound(double key, bool upper)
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
