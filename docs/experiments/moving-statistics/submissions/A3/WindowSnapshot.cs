#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;

namespace MathNet.Numerics.Statistics;

/// <summary>
/// An immutable, oldest-first copy of the input window. Equality compares
/// the window size and the ordered values using <see cref="double.Equals(double)"/>.
/// </summary>
public sealed class WindowSnapshot : IReadOnlyList<double>, IEquatable<WindowSnapshot>
{
    readonly double[] _values;

    internal WindowSnapshot(int windowSize, Queue<double> history)
    {
        WindowSize = windowSize;
        _values = history.ToArray();
    }

    /// <summary>Gets the capacity of the original window.</summary>
    public int WindowSize { get; }

    /// <summary>Gets the number of captured values.</summary>
    public int Count => _values.Length;

    /// <summary>Gets a captured value, with index zero denoting the oldest.</summary>
    public double this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            return _values[index];
        }
    }

    /// <inheritdoc/>
    public IEnumerator<double> GetEnumerator() => ((IEnumerable<double>)_values).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc/>
    public bool Equals(WindowSnapshot? other)
    {
        if (ReferenceEquals(this, other)) return true;
        return other is not null && WindowSize == other.WindowSize
            && _values.AsSpan().SequenceEqual(other._values);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as WindowSnapshot);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(WindowSize);
        foreach (double value in _values)
        {
            hash.Add(value);
        }

        return hash.ToHashCode();
    }
}
