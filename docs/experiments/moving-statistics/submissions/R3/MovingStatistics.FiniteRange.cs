using System;
using System.Collections.Generic;

namespace MathNet.Numerics.Statistics
{
    public partial class MovingStatistics
    {
        // The statistical buffer is reset by non-finite values, so it cannot
        // reconstruct the original sequence of observations.
        private Queue<double> _history = new();

        private void RecordObservation(double value)
        {
            if (_history.Count == _windowSize)
            {
                _history.Dequeue();
            }

            _history.Enqueue(value);
        }

        /// <summary>
        /// Captures the current observations in order, including non-finite values.
        /// </summary>
        public WindowSnapshot CaptureWindow() => new(_windowSize, _history);

        /// <summary>
        /// Pushes the entire sequence if every value is finite.
        /// The first non-finite value stops enumeration and returns false.
        /// </summary>
        public bool TryPushFiniteRange(IEnumerable<double> values)
        {
            ArgumentNullException.ThrowIfNull(values);

            // Stage one window, even for a sequence of unbounded length.
            MovingStatistics pending = null;
            foreach (var value in values)
            {
                if (!double.IsFinite(value))
                {
                    return false;
                }

                pending ??= Fork();
                pending.Push(value);
            }

            // The enumerator must have disposed successfully before we commit.
            if (pending is not null)
            {
                CopyStateFrom(pending);
            }

            return true;
        }

        /// <summary>
        /// Creates an independent copy of the current window and its statistical history.
        /// </summary>
        public MovingStatistics Fork()
        {
            var copy = new MovingStatistics(_windowSize);
            copy.CopyStateFrom(this);
            return copy;
        }

        private void CopyStateFrom(MovingStatistics source)
        {
            _history = new Queue<double>(source._history);

            // Slots beyond the active count are overwritten before they can be read.
            Array.Copy(source._oldValues, _oldValues, source._count);
            _count = source._count;
            _totalCountOffset = source._totalCountOffset;
            _lastIndex = source._lastIndex;
            _lastNaNTimeToLive = source._lastNaNTimeToLive;
            _lastPosInfTimeToLive = source._lastPosInfTimeToLive;
            _lastNegInfTimeToLive = source._lastNegInfTimeToLive;
            _m1 = source._m1;
            _m2 = source._m2;
            _max = source._max;
            _min = source._min;
        }
    }
}
