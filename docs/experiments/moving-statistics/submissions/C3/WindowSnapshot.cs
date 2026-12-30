using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Immutive.ValueCollections;

namespace MathNet.Numerics.Statistics;

public sealed class WindowSnapshot : IReadOnlyList<double>, IEquatable<WindowSnapshot>
{
    // Only a short tail is copied on ordinary pushes. Completed blocks are shared.
    private const int BlockSize = 32;
    private readonly IValueList<IValueList<double>> _blocks;
    private readonly IValueList<double> _tail;
    private readonly int _start;

    internal WindowSnapshot(int width)
    {
        WindowSize = width;
        _blocks = ValueList<IValueList<double>>.Empty;
        _tail = ValueArray<double>.Empty;
    }

    private WindowSnapshot(WindowSnapshot previous, double value)
    {
        WindowSize = previous.WindowSize;
        _blocks = previous._blocks;
        _tail = previous._tail;
        _start = previous._start;
        Count = previous.Count;

        if (_tail.Count == BlockSize)
        {
            _blocks = _blocks.Add(_tail);
            _tail = ValueArray<double>.Empty;
        }

        // Append rather than replacing an equal sample: NaN payloads and zero signs matter.
        _tail = _tail.Add(value);
        if (Count < WindowSize)
        {
            Count++;
        }
        else if (++_start == BlockSize)
        {
            _blocks = _blocks.RemoveAt(0);
            _start = 0;
        }
    }

    internal WindowSnapshot Append(double value) => new(this, value);

    public int WindowSize { get; }
    public int Count { get; }

    public double this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count)
                throw new ArgumentOutOfRangeException(nameof(index));

            long position = (long)_start + index;
            int block = (int)(position / BlockSize);
            var values = block == _blocks.Count ? _tail : _blocks[block];
            return values[(int)(position % BlockSize)];
        }
    }

    public IEnumerator<double> GetEnumerator()
    {
        int start = _start;
        foreach (var block in _blocks)
        {
            for (int i = start; i < block.Count; ++i)
                yield return block[i];
            start = 0;
        }

        for (int i = start; i < _tail.Count; ++i)
            yield return _tail[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(WindowSnapshot other) =>
        ReferenceEquals(this, other) ||
        (other is not null && WindowSize == other.WindowSize && Count == other.Count &&
         this.SequenceEqual(other));

    public override bool Equals(object obj) => Equals(obj as WindowSnapshot);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(WindowSize);
        foreach (double value in this)
            hash.Add(value);
        return hash.ToHashCode();
    }
}
