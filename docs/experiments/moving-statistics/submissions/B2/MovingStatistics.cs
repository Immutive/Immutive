#nullable enable
using System;
using System.Collections.Generic;

namespace MathNet.Numerics.Statistics;

public class MovingStatistics
{
    private static readonly State Empty = new();
    private State _state = Empty;

    public MovingStatistics(int windowSize)
    {
        if (windowSize < 1)
        {
            throw new ArgumentException("Value must be positive.", nameof(windowSize));
        }

        WindowSize = windowSize;
    }

    public MovingStatistics(int windowSize, IEnumerable<double> values)
        : this(windowSize)
    {
        PushRange(values);
    }

    public int WindowSize { get; }
    public long Count => _state.Offset + _state.Length;

    public double Minimum
    {
        get
        {
            var s = _state;
            if (s.NaNLeft > 0) return double.NaN;
            if (s.NegativeLeft > 0) return double.NegativeInfinity;
            return s.Length > 0 || s.PositiveLeft > 0 ? s.Low : double.NaN;
        }
    }

    public double Maximum
    {
        get
        {
            var s = _state;
            if (s.NaNLeft > 0) return double.NaN;
            if (s.PositiveLeft > 0) return double.PositiveInfinity;
            return s.Length > 0 || s.NegativeLeft > 0 ? s.High : double.NaN;
        }
    }

    public double Mean
    {
        get
        {
            var s = _state;
            if (s.NaNLeft > 0 || (s.PositiveLeft > 0 && s.NegativeLeft > 0)) return double.NaN;
            if (s.PositiveLeft > 0) return double.PositiveInfinity;
            if (s.NegativeLeft > 0) return double.NegativeInfinity;
            return s.Length > 0 ? s.Average : double.NaN;
        }
    }

    public double Variance => GetVariance(sample: true);
    public double PopulationVariance => GetVariance(sample: false);
    public double StandardDeviation => Math.Sqrt(Variance);
    public double PopulationStandardDeviation => Math.Sqrt(PopulationVariance);

    private double GetVariance(bool sample)
    {
        var s = _state;
        if (s.NaNLeft > 0 || s.NegativeLeft > 0) return double.NaN;
        if (s.PositiveLeft > 0) return double.PositiveInfinity;
        if (s.Length < 2) return double.NaN;
        return s.SumOfSquares / (sample ? s.Length - 1 : s.Length);
    }

    // Every update replaces the immutable state in just one facade.
    public MovingStatistics Fork() => new MovingStatistics(WindowSize) { _state = this._state };

    public void Push(double value) => _state = _state.Push(value, WindowSize);

    public void PushRange(IEnumerable<double> values)
    {
        foreach (double value in values)
        {
            Push(value);
        }
    }

    public bool TryPushFiniteRange(IEnumerable<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var next = _state;
        foreach (double value in values)
        {
            if (!double.IsFinite(value)) return false;
            next = next.Push(value, WindowSize);
        }

        // Commit only after the enumerator has been disposed successfully.
        _state = next;
        return true;
    }

    private sealed record State
    {
        public long Offset { get; init; }
        public int Length { get; init; }
        public double Average { get; init; }
        public double SumOfSquares { get; init; }
        public double Low { get; init; } = double.PositiveInfinity;
        public double High { get; init; } = double.NegativeInfinity;
        public int NaNLeft { get; init; }
        public int PositiveLeft { get; init; }
        public int NegativeLeft { get; init; }

        // In a full window, Prefix holds slots below Cursor in descending
        // index order. Suffix starts at Cursor and runs to the last slot.
        private int Cursor { get; init; }
        private Slot? Prefix { get; init; }
        private Slot? Suffix { get; init; }

        public State Push(double x, int width)
        {
            int nan = Math.Max(0, NaNLeft - 1);
            int positive = Math.Max(0, PositiveLeft - 1);
            int negative = Math.Max(0, NegativeLeft - 1);

            if (!double.IsFinite(x))
            {
                // All slots will be refilled before the next replacement.
                // Cursor and SumOfSquares survive the interruption.
                return this with
                {
                    Offset = Offset + Length + 1,
                    Length = 0,
                    Average = 0,
                    Prefix = null,
                    Suffix = null,
                    Low = double.IsPositiveInfinity(x) ? Low : double.PositiveInfinity,
                    High = double.IsNegativeInfinity(x) ? High : double.NegativeInfinity,
                    NaNLeft = double.IsNaN(x) ? width : nan,
                    PositiveLeft = double.IsPositiveInfinity(x) ? width : positive,
                    NegativeLeft = double.IsNegativeInfinity(x) ? width : negative
                };
            }

            int length = Length;
            int cursor = Cursor;
            var prefix = Prefix;
            var suffix = Suffix;
            double average, squares;
            double low = x < Low ? x : Low;
            double high = x > High ? x : High;

            if (length < width)
            {
                // Refill in physical order even when Cursor is nonzero.
                if (length < cursor) prefix = new Slot(x, prefix);
                else suffix = new Slot(x, suffix);

                length++;
                if (length == width) suffix = suffix!.Reverse();

                double delta = x - Average;
                double step = delta / length;
                average = Average + step;
                squares = SumOfSquares + delta * step * (length - 1);
            }
            else
            {
                double y = suffix!.Value;
                double delta = x - y;
                average = Average + delta / length;
                squares = SumOfSquares + delta * (x - average + y - Average);

                prefix = new Slot(x, prefix);
                suffix = suffix.Next;
                if (++cursor == width)
                {
                    cursor = 0;
                    suffix = prefix.Reverse();
                    prefix = null;
                }

                // Prefix wins ties because its indices are smaller.
                if (x >= Low)
                    low = prefix != null && prefix.Low <= suffix!.Low ? prefix.Low : suffix!.Low;
                if (x <= High)
                    high = prefix != null && prefix.High >= suffix!.High ? prefix.High : suffix!.High;
            }

            return this with
            {
                Length = length,
                Cursor = cursor,
                Prefix = prefix,
                Suffix = suffix,
                Average = average,
                SumOfSquares = squares,
                Low = low,
                High = high,
                NaNLeft = nan,
                PositiveLeft = positive,
                NegativeLeft = negative
            };
        }
    }

    // Each immutable stack caches both extrema. A slot is reversed at most
    // once, so the work per push is amortized O(1).
    private sealed class Slot
    {
        public readonly double Value;
        public readonly double Low;
        public readonly double High;
        public readonly Slot? Next;

        public Slot(double value, Slot? next, bool earlier = false)
        {
            Value = value;
            Next = next;
            // Preserve the sign of the earliest zero on ties.
            Low = next == null || (earlier ? value <= next.Low : value < next.Low) ? value : next.Low;
            High = next == null || (earlier ? value >= next.High : value > next.High) ? value : next.High;
        }

        public Slot Reverse()
        {
            if (Next == null) return this;
            var result = new Slot(Value, null);
            for (var p = Next; p != null; p = p.Next)
            {
                result = new Slot(p.Value, result, earlier: true);
            }

            return result;
        }
    }
}
