using System.Collections;
using System.Runtime.CompilerServices;
using Immutive.ValueCollections;

// One semantic domain. Representations are controlled by this assembly.
// Arbitrary insertion and set algebra would change the contract.
internal abstract class ValueSortedSequence<T> : IValueSequence<T>, IReadOnlyList<T>,
    IEquatable<ValueSortedSequence<T>>
{
    public int Count { get; }
    public IComparer<T> OrderingComparer { get; }
    public IEqualityComparer<T> ElementComparer { get; }
    private int cachedHash;

    private protected ValueSortedSequence(int count, IComparer<T> order, IEqualityComparer<T> equality)
        => (Count, OrderingComparer, ElementComparer) = (count, order, equality);

    // An external IValueSequence supplies an equality policy, never evidence of order.
    public static ValueSortedSequence<T> FromSorted(IEnumerable<T> source,
        IComparer<T>? orderingComparer = null, IEqualityComparer<T>? elementComparer = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var equality = elementComparer ?? (source as IValueSequence<T>)?.ElementComparer ?? EqualityComparer<T>.Default;
        if (source is ValueSortedSequence<T> existing && ReferenceEquals(equality, existing.ElementComparer)
            && (orderingComparer is null || ReferenceEquals(orderingComparer, existing.OrderingComparer)))
            return existing;
        if (orderingComparer is null && !ReferenceEquals(equality, EqualityComparer<T>.Default))
            throw new NotSupportedException("Custom equality requires an explicit compatible order.");
        var order = orderingComparer
            ?? (typeof(T) == typeof(string) ? (IComparer<T>)(object)StringComparer.Ordinal : Comparer<T>.Default);

        // Never give arbitrary ICollection.CopyTo access to our backing array.
        T[] owned;
        if (source is T[] input) owned = input.ToArray();
        else
        {
            var buffer = new List<T>();
            foreach (T item in source) buffer.Add(item);
            owned = buffer.ToArray();
        }
        var result = new Stored(owned, 0, owned.Length, order, equality);
        for (int i = 1; i < owned.Length; i++) result.CheckPair(owned[i - 1], owned[i]);
        return result;
    }

    // Keep the exact comparer instances. Expose default calls to the JIT for value types.
    private int Compare(T x, T y) => ReferenceEquals(OrderingComparer, Comparer<T>.Default)
        ? Comparer<T>.Default.Compare(x, y) : OrderingComparer.Compare(x, y);

    private bool Same(T x, T y) => ReferenceEquals(ElementComparer, EqualityComparer<T>.Default)
        ? EqualityComparer<T>.Default.Equals(x, y) : ElementComparer.Equals(x, y);

    private void CheckPair(T first, T second)
    {
        int comparison = Compare(first, second);
        if (comparison > 0) throw new ArgumentException("Input violates the requested order.");
        if ((comparison == 0) != Same(first, second))
            throw new ArgumentException("Order and equality disagree on these neighbors.");
    }

    private void CheckIndex(int index)
    {
        if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
    }

    public T this[int index] { get { CheckIndex(index); return Read(index); } }
    private protected abstract T Read(int index);
    private protected abstract ValueSortedSequence<T> Part(int start, int count);

    public ValueSortedSequence<T> Slice(int start, int count)
    {
        if ((uint)start > (uint)Count) throw new ArgumentOutOfRangeException(nameof(start));
        if ((uint)count > (uint)(Count - start)) throw new ArgumentOutOfRangeException(nameof(count));
        return Part(start, count);
    }

    // One changed element affects at most two comparisons. No claim of equal spacing survives.
    public ValueSortedSequence<T> SetItem(int index, T value)
    {
        CheckIndex(index);
        if (index > 0) CheckPair(Read(index - 1), value);
        if (index + 1 < Count) CheckPair(value, Read(index + 1));
        T[] copy = CopyValues();
        copy[index] = value;
        return new Stored(copy, 0, Count, OrderingComparer, ElementComparer);
    }

    private protected abstract T[] CopyValues();

    // Half-open interval [LowerBound(key), UpperBound(key)) contains every tie.
    public int LowerBound(T key) => Bound(key, false);
    public int UpperBound(T key) => Bound(key, true);
    public bool Contains(T item)
    {
        int index = LowerBound(item);
        return index < Count && Same(Read(index), item);
    }

    private protected abstract int Bound(T key, bool upper);

    public IEnumerator<T> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return Read(i);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(ValueSortedSequence<T>? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || Count != other.Count || !ReferenceEquals(ElementComparer, other.ElementComparer)
            || !ReferenceEquals(OrderingComparer, other.OrderingComparer)) return false;
        return SameValues(other);
    }

    private protected virtual bool SameValues(ValueSortedSequence<T> other)
    {
        for (int i = 0; i < Count; i++)
            if (!Same(Read(i), other.Read(i))) return false;
        return true;
    }

    public sealed override bool Equals(object? obj) => obj is ValueSortedSequence<T> other && Equals(other);

    public sealed override int GetHashCode()
    {
        int current = Volatile.Read(ref cachedHash);
        if (current != 0) return current;
        var hash = new HashCode();
        hash.Add(RuntimeHelpers.GetHashCode(ElementComparer));
        hash.Add(RuntimeHelpers.GetHashCode(OrderingComparer));
        hash.Add(Count);
        for (int i = 0; i < Count; i++) hash.Add(Read(i), ElementComparer);
        int result = hash.ToHashCode();
        Volatile.Write(ref cachedHash, result);
        return result;
    }

    private sealed class Stored(T[] data, int offset, int count, IComparer<T> order, IEqualityComparer<T> equality)
        : ValueSortedSequence<T>(count, order, equality)
    {
        private ReadOnlySpan<T> Values => data.AsSpan(offset, Count);
        private protected override bool SameValues(ValueSortedSequence<T> other)
            => other is Stored stored ? Values.SequenceEqual(stored.Values, ElementComparer) : base.SameValues(other);
        private protected override T Read(int index) => data[offset + index];
        private protected override ValueSortedSequence<T> Part(int start, int length)
            => new Stored(data, offset + start, length, OrderingComparer, ElementComparer);
        private protected override T[] CopyValues() => Values.ToArray();

        private protected override int Bound(T key, bool upper)
        {
            int lo = 0, hi = Count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                T value = data[offset + mid];
                int c = Compare(value, key);
                if (c == 0 && !Same(value, key))
                    throw new ArgumentException("Ordering collision.", nameof(key));
                if (c < 0 || (upper && c == 0)) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }
    }
}

internal static class ValueSortedSequence
{
    // Int32 only. Generic order does not imply a safe arithmetic or rounding policy.
    public static ValueSortedSequence<int> Progression(int start, int step, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfZero(step);
        long last = start + (long)step * (count - 1);
        if (count > 0 && (last < int.MinValue || last > int.MaxValue))
            throw new ArgumentOutOfRangeException(nameof(count));
        return new Generated(start, step, count);
    }

    private static readonly IComparer<int> Descending = Comparer<int>.Create((a, b) => b.CompareTo(a));

    private sealed class Generated(int start, int step, int count)
        : ValueSortedSequence<int>(count, step > 0 ? Comparer<int>.Default : Descending, EqualityComparer<int>.Default)
    {
        // Exact integer progressions are determined by the first two elements (when present).
        private protected override bool SameValues(ValueSortedSequence<int> other)
            => other is Generated generated
                ? Count == 0 || (start == generated.Read(0) && (Count == 1 || Read(1) == generated.Read(1)))
                : base.SameValues(other);

        private protected override int Read(int i) => (int)(start + (long)step * i);
        private protected override ValueSortedSequence<int> Part(int index, int length)
            => new Generated(length == 0 ? start : Read(index), step, length);

        private protected override int[] CopyValues()
        {
            var result = new int[Count];
            for (int i = 0; i < result.Length; i++) result[i] = Read(i);
            return result;
        }

        private protected override int Bound(int key, bool upper)
        {
            long distance = step > 0 ? (long)key - start : (long)start - key;
            if (distance < 0) return 0;
            long width = Math.Abs((long)step);
            long index = upper ? distance / width + 1 : (distance + width - 1) / width;
            return (int)Math.Min(index, Count);
        }
    }
}
