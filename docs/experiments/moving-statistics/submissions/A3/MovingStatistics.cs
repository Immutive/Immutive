using System;
using System.Collections.Generic;

namespace MathNet.Numerics.Statistics;

/// <summary>Updates sample statistics over a fixed-size moving window.</summary>
public class MovingStatistics
{
    // Non-finite values reset the statistical buffer, but remain in the input history.
    readonly Queue<double> _history;
    readonly double[] _values;
    readonly (int Min, int Max)[] _suffix;
    int _size;
    int _cursor;
    long _offset;

    double _mean;
    double _m2;
    double _minimum = double.PositiveInfinity;
    double _maximum = double.NegativeInfinity;

    int _nanRemaining;
    int _positiveInfinityRemaining;
    int _negativeInfinityRemaining;

    bool _needsSweep = true;
    double _prefixMin;
    double _prefixMax;

    /// <summary>Initializes an empty window.</summary>
    public MovingStatistics(int windowSize)
    {
        if (windowSize < 1)
        {
            throw new ArgumentException("Value must be positive.", nameof(windowSize));
        }

        _history = new Queue<double>(windowSize);
        _values = new double[windowSize];
        _suffix = new (int, int)[windowSize];
    }

    /// <summary>Initializes the window and processes the supplied values in order.</summary>
    public MovingStatistics(int windowSize, IEnumerable<double> values)
        : this(windowSize)
    {
        PushRange(values);
    }

    MovingStatistics(MovingStatistics source)
    {
        // Replaying the current window would lose the history of non-finite
        // values and change the rounding of the accumulated moments.
        _history = new Queue<double>(source._history);
        _values = (double[])source._values.Clone();
        _suffix = ((int, int)[])source._suffix.Clone();
        _size = source._size;
        _cursor = source._cursor;
        _offset = source._offset;

        _mean = source._mean;
        _m2 = source._m2;
        _minimum = source._minimum;
        _maximum = source._maximum;

        _nanRemaining = source._nanRemaining;
        _positiveInfinityRemaining = source._positiveInfinityRemaining;
        _negativeInfinityRemaining = source._negativeInfinityRemaining;

        _needsSweep = source._needsSweep;
        _prefixMin = source._prefixMin;
        _prefixMax = source._prefixMax;
    }

    /// <summary>Creates an independent copy of the current window and statistics.</summary>
    public MovingStatistics Fork() => new(this);

    /// <summary>Captures the most recent inputs, oldest first, including non-finite values.</summary>
    public WindowSnapshot CaptureWindow() => new(WindowSize, _history);

    /// <summary>Gets the maximum number of samples in the window.</summary>
    public int WindowSize => _values.Length;

    /// <summary>Gets the accumulated count, with each finite run capped at the window size.</summary>
    public long Count => _offset + _size;

    /// <summary>Gets the minimum observed value in the window.</summary>
    public double Minimum
    {
        get
        {
            if (_nanRemaining > 0) return double.NaN;
            if (_negativeInfinityRemaining > 0) return double.NegativeInfinity;
            return _size > 0 || _positiveInfinityRemaining > 0 ? _minimum : double.NaN;
        }
    }

    /// <summary>Gets the maximum observed value in the window.</summary>
    public double Maximum
    {
        get
        {
            if (_nanRemaining > 0) return double.NaN;
            if (_positiveInfinityRemaining > 0) return double.PositiveInfinity;
            return _size > 0 || _negativeInfinityRemaining > 0 ? _maximum : double.NaN;
        }
    }

    /// <summary>Gets the arithmetic mean.</summary>
    public double Mean
    {
        get
        {
            if (_nanRemaining > 0 || (_negativeInfinityRemaining > 0 && _positiveInfinityRemaining > 0))
            {
                return double.NaN;
            }

            if (_negativeInfinityRemaining > 0) return double.NegativeInfinity;
            if (_positiveInfinityRemaining > 0) return double.PositiveInfinity;
            return _size > 0 ? _mean : double.NaN;
        }
    }

    /// <summary>Gets the sample variance.</summary>
    public double Variance => GetVariance(_size - 1);

    /// <summary>Gets the population variance.</summary>
    public double PopulationVariance => GetVariance(_size);

    /// <summary>Gets the sample standard deviation.</summary>
    public double StandardDeviation => Math.Sqrt(Variance);

    /// <summary>Gets the population standard deviation.</summary>
    public double PopulationStandardDeviation => Math.Sqrt(PopulationVariance);

    double GetVariance(int divisor)
    {
        if (_nanRemaining > 0 || _negativeInfinityRemaining > 0) return double.NaN;
        if (_positiveInfinityRemaining > 0) return double.PositiveInfinity;
        return _size < 2 ? double.NaN : _m2 / divisor;
    }

    /// <summary>Processes the supplied values in enumeration order.</summary>
    public void PushRange(IEnumerable<double> values)
    {
        foreach (double value in values)
        {
            Push(value);
        }
    }

    /// <summary>
    /// Applies the entire sequence if all values are finite. Returns false at
    /// the first non-finite value without changing the statistics.
    /// </summary>
    public bool TryPushFiniteRange(IEnumerable<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        // Stage the input until the source enumerator has also disposed successfully.
        var pending = new List<double>();
        foreach (double value in values)
        {
            if (!double.IsFinite(value))
            {
                return false;
            }

            pending.Add(value);
        }

        foreach (double value in pending)
        {
            Push(value);
        }

        return true;
    }

    /// <summary>Updates the statistics with one more value.</summary>
    public void Push(double value)
    {
        if (_nanRemaining > 0) _nanRemaining--;
        if (_positiveInfinityRemaining > 0) _positiveInfinityRemaining--;
        if (_negativeInfinityRemaining > 0) _negativeInfinityRemaining--;

        if (_history.Count == WindowSize)
        {
            _history.Dequeue();
        }

        _history.Enqueue(value);

        if (!double.IsFinite(value))
        {
            PushNonFinite(value);
        }
        else if (_size < WindowSize)
        {
            _values[_size++] = value;
            double delta = value - _mean;
            double step = delta / _size;
            _mean += step;
            _m2 += delta * step * (_size - 1);

            if (value < _minimum) _minimum = value;
            if (value > _maximum) _maximum = value;
        }
        else
        {
            Replace(value);
        }
    }

    void PushNonFinite(double value)
    {
        // The replacement cursor and second moment survive a break in the finite run.
        _offset += _size + 1L;
        _size = 0;
        _mean = 0;
        _needsSweep = true;

        if (double.IsPositiveInfinity(value))
        {
            _positiveInfinityRemaining = WindowSize;
            _maximum = double.NegativeInfinity;
        }
        else if (double.IsNegativeInfinity(value))
        {
            _negativeInfinityRemaining = WindowSize;
            _minimum = double.PositiveInfinity;
        }
        else
        {
            _nanRemaining = WindowSize;
            _minimum = double.PositiveInfinity;
            _maximum = double.NegativeInfinity;
        }
    }

    void Replace(double value)
    {
        double previous = _values[_cursor];
        double previousMean = _mean;
        double delta = value - previous;
        _mean += delta / _size;
        _m2 += delta * (value - _mean + previous - previousMean);

        if (_needsSweep) PrepareSweep();

        _values[_cursor++] = value;
        AppendToPrefix(value);

        if (_cursor == WindowSize)
        {
            _cursor = 0;
            _needsSweep = true;
            _minimum = _prefixMin;
            _maximum = _prefixMax;
            return;
        }

        // Prefer the earlier physical slot on ties, including opposite signed zeros.
        var (min, max) = _suffix[_cursor];
        _minimum = _values[min] < _prefixMin ? _values[min] : _prefixMin;
        _maximum = _values[max] > _prefixMax ? _values[max] : _prefixMax;
    }

    void AppendToPrefix(double value)
    {
        if (value < _prefixMin) _prefixMin = value;
        if (value > _prefixMax) _prefixMax = value;
    }

    // Between wraps the cursor moves strictly right. Each untouched suffix can be
    // summarized once, giving amortized constant work per push. After a refill
    // the cursor can start mid-window, so include all slots to its left as well.
    void PrepareSweep()
    {
        _prefixMin = double.PositiveInfinity;
        _prefixMax = double.NegativeInfinity;
        for (int i = 0; i < _cursor; i++)
        {
            AppendToPrefix(_values[i]);
        }

        int min = WindowSize - 1;
        int max = min;
        for (int i = min; i > _cursor; i--)
        {
            if (_values[i] <= _values[min]) min = i;
            if (_values[i] >= _values[max]) max = i;
            _suffix[i] = (min, max);
        }

        _needsSweep = false;
    }
}
