using System;
using System.Collections.Generic;
using Immutive.ValueCollections;

namespace MathNet.Numerics.Statistics;

public class MovingStatistics
{
    private State _state;

    public MovingStatistics(int windowSize)
    {
        if (windowSize < 1)
            throw new ArgumentException("Value must be positive.", nameof(windowSize));

        WindowSize = windowSize;
        _state = State.Initial(windowSize);
    }

    public MovingStatistics(int windowSize, IEnumerable<double> values) : this(windowSize)
    {
        PushRange(values);
    }

    public int WindowSize { get; }
    public long Count => _state.Offset + _state.Size;
    public double Minimum => _state.Minimum;
    public double Maximum => _state.Maximum;
    public double Mean => _state.Mean;
    public double Variance => _state.Variance(sample: true);
    public double PopulationVariance => _state.Variance(sample: false);
    public double StandardDeviation => Math.Sqrt(Variance);
    public double PopulationStandardDeviation => Math.Sqrt(PopulationVariance);

    private MovingStatistics(State state)
    {
        _state = state;
        WindowSize = state.Window.WindowSize;
    }

    public MovingStatistics Fork() => new(_state);

    public WindowSnapshot CaptureWindow() => _state.Window;

    public void Push(double value) => _state = _state.Push(value, WindowSize);

    public void PushRange(IEnumerable<double> values)
    {
        foreach (double value in values)
            Push(value);
    }

    public bool TryPushFiniteRange(IEnumerable<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var candidate = _state;
        foreach (double value in values)
        {
            if (!double.IsFinite(value))
                return false;

            candidate = candidate.Push(value, WindowSize);
        }

        // Publish only after the enumerator has been disposed successfully.
        _state = candidate;
        return true;
    }

    private readonly record struct Remaining(int NaN, int Negative, int Positive)
    {
        public Remaining Advance(double value, int width) => new(
            double.IsNaN(value) ? width : Math.Max(0, NaN - 1),
            double.IsNegativeInfinity(value) ? width : Math.Max(0, Negative - 1),
            double.IsPositiveInfinity(value) ? width : Math.Max(0, Positive - 1));
    }

    private readonly record struct State
    {
        private Ring Slots { get; init; }
        private Remaining Special { get; init; }
        private Bounds Limits { get; init; }
        private double Average { get; init; }
        private double SumSquares { get; init; }
        public long Offset { get; private init; }
        public int Size { get; private init; }
        public WindowSnapshot Window { get; private init; }

        public static State Initial(int width) => new()
        {
            Slots = Ring.Empty(0),
            Limits = Bounds.Empty,
            Window = new WindowSnapshot(width)
        };

        public double Minimum => Special switch
        {
            { NaN: > 0 } => double.NaN,
            { Negative: > 0 } => double.NegativeInfinity,
            { Positive: > 0 } => Limits.Low,
            _ => Size > 0 ? Limits.Low : double.NaN
        };

        public double Maximum => Special switch
        {
            { NaN: > 0 } => double.NaN,
            { Positive: > 0 } => double.PositiveInfinity,
            { Negative: > 0 } => Limits.High,
            _ => Size > 0 ? Limits.High : double.NaN
        };

        public double Mean => Special switch
        {
            { NaN: > 0 } or { Negative: > 0, Positive: > 0 } => double.NaN,
            { Negative: > 0 } => double.NegativeInfinity,
            { Positive: > 0 } => double.PositiveInfinity,
            _ => Size > 0 ? Average : double.NaN
        };

        public double Variance(bool sample) => Special switch
        {
            { NaN: > 0 } or { Negative: > 0 } => double.NaN,
            { Positive: > 0 } => double.PositiveInfinity,
            _ when Size < 2 => double.NaN,
            _ => SumSquares / (sample ? Size - 1 : Size)
        };

        public State Push(double value, int width)
        {
            // Input order is independent of the cursor retained across nonfinite samples.
            var window = Window.Append(value);
            var special = Special.Advance(value, width);
            if (!double.IsFinite(value))
            {
                // The cursor and sum of squares survive a break in finite samples.
                return this with
                {
                    Window = window,
                    Special = special,
                    Offset = Offset + Size + 1,
                    Size = 0,
                    Average = 0,
                    Slots = Ring.Empty(Slots.Cursor),
                    Limits = new Bounds(
                        double.IsPositiveInfinity(value) ? Limits.Low : double.PositiveInfinity,
                        double.IsNegativeInfinity(value) ? Limits.High : double.NegativeInfinity)
                };
            }

            if (Size < width)
            {
                int size = Size + 1;
                double delta = value - Average;
                double step = delta / size;
                return this with
                {
                    Window = window,
                    Special = special,
                    Slots = Slots.Append(Size, value, width),
                    Size = size,
                    Average = Average + step,
                    SumSquares = SumSquares + delta * step * (size - 1),
                    Limits = Bounds.Join(Limits, new Bounds(value, value))
                };
            }

            var slots = Slots.Replace(value, out double old);
            double difference = value - old;
            double mean = Average + difference / Size;
            return this with
            {
                Window = window,
                Special = special,
                Slots = slots,
                Average = mean,
                SumSquares = SumSquares + difference * (value - mean + old - Average),
                // The old limits enclose all physical values even after a refill.
                // A strict new extreme therefore also wins the physical scan.
                Limits = slots.Limits
            };
        }
    }

    private readonly record struct Bounds(double Low, double High)
    {
        public static Bounds Empty => new(double.PositiveInfinity, double.NegativeInfinity);

        // Keep the first physical slot on ties, including opposite signs of zero.
        public static Bounds Join(Bounds left, Bounds right) => new(
            right.Low < left.Low ? right.Low : left.Low,
            right.High > left.High ? right.High : left.High);
    }

    private readonly record struct Slot(double Value, Bounds Limits);

    // Split physical slots at Cursor. The prefix grows at its high end.
    // Once full, the suffix exposes its lowest index for replacement.
    private readonly record struct Ring(IValueStack<Slot> Prefix, IValueStack<Slot> Suffix, int Cursor)
    {
        public static Ring Empty(int cursor) => new(ValueStack<Slot>.Empty, ValueStack<Slot>.Empty, cursor);

        public Bounds Limits => Bounds.Join(LimitsOf(Prefix), LimitsOf(Suffix));

        public Ring Append(int index, double value, int width)
        {
            if (index < Cursor)
                return this with { Prefix = AppendTo(Prefix, value) };

            var suffix = AppendTo(Suffix, value);
            return this with { Suffix = index + 1 == width ? Reverse(suffix) : suffix };
        }

        public Ring Replace(double value, out double old)
        {
            old = Suffix.Peek().Value;
            var suffix = Suffix.Pop();
            var prefix = AppendTo(Prefix, value);
            return suffix.IsEmpty
                ? new Ring(ValueStack<Slot>.Empty, Reverse(prefix), 0)
                : new Ring(prefix, suffix, Cursor + 1);
        }

        private static Bounds LimitsOf(IValueStack<Slot> stack) =>
            stack.IsEmpty ? Bounds.Empty : stack.Peek().Limits;

        private static IValueStack<Slot> AppendTo(IValueStack<Slot> stack, double value) =>
            stack.Push(new Slot(value, Bounds.Join(LimitsOf(stack), new Bounds(value, value))));

        // Each sample moves from an ascending build to a descending build at most once.
        private static IValueStack<Slot> Reverse(IValueStack<Slot> source)
        {
            IValueStack<Slot> result = ValueStack<Slot>.Empty;
            var limits = Bounds.Empty;
            while (!source.IsEmpty)
            {
                double value = source.Peek().Value;
                limits = Bounds.Join(new Bounds(value, value), limits);
                result = result.Push(new Slot(value, limits));
                source = source.Pop();
            }
            return result;
        }
    }
}
