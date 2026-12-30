using System;
using System.Collections;
using System.Collections.Generic;

namespace MathNet.Numerics.Statistics
{
    /// <summary>
    /// An immutable window of observations, ordered from oldest to newest.
    /// </summary>
    public sealed class WindowSnapshot : IReadOnlyList<double>, IEquatable<WindowSnapshot>
    {
        private readonly double[] _values;

        internal WindowSnapshot(int windowSize, Queue<double> observations)
        {
            WindowSize = windowSize;
            _values = observations.ToArray();
        }

        public int WindowSize { get; }

        public int Count => _values.Length;

        public double this[int index]
        {
            get
            {
                if (index < 0 || index >= Count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                return _values[index];
            }
        }

        public IEnumerator<double> GetEnumerator() =>
            ((IEnumerable<double>)_values).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public bool Equals(WindowSnapshot other) =>
            other is not null && WindowSize == other.WindowSize &&
            _values.AsSpan().SequenceEqual(other._values);

        public override bool Equals(object obj) => Equals(obj as WindowSnapshot);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(WindowSize);
            foreach (var value in _values)
            {
                hash.Add(value);
            }

            return hash.ToHashCode();
        }
    }
}
