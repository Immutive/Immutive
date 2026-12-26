using System.Collections;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Immutive.ValueCollections;

// A non-null dictionary key even when the user supplies a null element or key.
internal readonly struct GroupKey<T>(T value)
{
    internal T Value { get; } = value;
}

internal sealed class GroupKeyComparer<T>(IEqualityComparer<T> policy) : IEqualityComparer<GroupKey<T>>
{
    public bool Equals(GroupKey<T> x, GroupKey<T> y) => policy.Equals(x.Value, y.Value);
    public int GetHashCode(GroupKey<T> key) => key.Value is null ? 0 : policy.GetHashCode(key.Value);
}

/// <summary>Unordered values with multiplicity. Enumeration repeats the first representative of each class.</summary>
[CollectionBuilder(typeof(ValueMultiSet), nameof(ValueMultiSet.CreateInterface))]
public interface IValueMultiSet<T> : IValueCollection<T>, IEquatable<IValueMultiSet<T>>
{
    /// <summary>Gets the comparison policy. Its identity participates in equality.</summary>
    IEqualityComparer<T> ElementComparer { get; }
    /// <summary>Gets the number of equivalence classes. Count includes all occurrences.</summary>
    int DistinctCount { get; }
    /// <summary>Gets the multiplicity or zero.</summary>
    int CountOf(T item);
    /// <summary>Tests membership under the element policy.</summary>
    bool Contains(T item);
    /// <summary>Returns a snapshot with one additional occurrence.</summary>
    IValueMultiSet<T> Add(T item);
    /// <summary>Removes one occurrence if present.</summary>
    IValueMultiSet<T> Remove(T item);
}

/// <summary>Collection expressions and sequence conversions for multisets.</summary>
public static class ValueMultiSet
{
    /// <summary>Creates an interface-typed snapshot for a collection expression.</summary>
    public static IValueMultiSet<T> CreateInterface<T>(ReadOnlySpan<T> items) => Create(items);

    /// <summary>Counts occurrences without retaining the input span.</summary>
    public static ValueMultiSet<T> Create<T>(ReadOnlySpan<T> items)
    {
        var builder = new Batch<T>(EqualityComparer<T>.Default);
        foreach (var item in items) builder.Add(item);
        return builder.Build();
    }

    /// <summary>Counts occurrences, inheriting the source domain when available.</summary>
    public static ValueMultiSet<T> ToValueMultiSet<T>(this IEnumerable<T> source, IEqualityComparer<T>? comparer = null)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));
        comparer ??= (source as IValueMultiSet<T>)?.ElementComparer
            ?? (source as IValueSequence<T>)?.ElementComparer
            ?? (source as IValueSet<T>)?.ElementComparer;
        if (source is ValueMultiSet<T> set && ReferenceEquals(comparer, set.ElementComparer)) return set;
        var builder = new Batch<T>(comparer ?? EqualityComparer<T>.Default);
        foreach (var item in source) builder.Add(item);
        return builder.Build();
    }

    // Keep the first representative in the tree. Count pairs directly so a
    // single duplicate does not force a second table. Batch further updates.
    private struct Batch<T>(IEqualityComparer<T> policy)
    {
        private readonly ImmutableDictionary<GroupKey<T>, int>.Builder counts =
            ImmutableDictionary.CreateBuilder<GroupKey<T>, int>(new GroupKeyComparer<T>(policy));
        private Dictionary<GroupKey<T>, int>? repeated;
        private int total;

        internal void Add(T item)
        {
            total = checked(total + 1);
            var key = new GroupKey<T>(item);
            if (repeated is not null && repeated.TryGetValue(key, out int count))
                repeated[key] = count + 1;
            else if (!counts.TryGetKey(key, out var stored))
                counts.Add(key, 1);
            else if (counts[stored] == 1)
                counts[stored] = 2;
            else
                (repeated ??= new(counts.KeyComparer)).Add(stored, 3);
        }

        internal readonly ValueMultiSet<T> Build()
        {
            if (repeated is not null)
                foreach (var pair in repeated) counts[pair.Key] = pair.Value;
            return new(counts.ToImmutable(), total, policy);
        }
    }
}

/// <summary>Reusable frequency table. Each Build freezes the current state.</summary>
public sealed class ValueMultiSetBuilder<T>
{
    private readonly ImmutableDictionary<GroupKey<T>, int>.Builder counts;
    private readonly IEqualityComparer<T> policy;
    private int total;

    /// <summary>Starts an empty multiset with an optional equality policy.</summary>
    public ValueMultiSetBuilder(IEqualityComparer<T>? comparer = null)
    {
        policy = comparer ?? EqualityComparer<T>.Default;
        counts = ImmutableDictionary.CreateBuilder<GroupKey<T>, int>(new GroupKeyComparer<T>(policy));
    }

    /// <summary>Adds one occurrence. Throws on total count overflow.</summary>
    public void Add(T item)
    {
        int next = checked(total + 1);
        var key = new GroupKey<T>(item);
        if (counts.TryGetKey(key, out var stored)) counts[stored]++;
        else counts.Add(key, 1);
        total = next;
    }

    /// <summary>Counts in one pass. A failing source leaves its successfully counted prefix.</summary>
    public void AddRange(IEnumerable<T> items)
    {
        if (items is null) throw new ArgumentNullException(nameof(items));
        foreach (var item in items) Add(item);
    }

    /// <summary>Returns a snapshot without consuming the builder.</summary>
    public ValueMultiSet<T> Build() => new(counts.ToImmutable(), total, policy);
}

/// <summary>An immutable unordered frequency table supporting null elements.</summary>
[CollectionBuilder(typeof(ValueMultiSet), nameof(ValueMultiSet.Create))]
public sealed class ValueMultiSet<T> : IValueMultiSet<T>
{
    private readonly ImmutableDictionary<GroupKey<T>, int> counts;
    private HashCache hashCache;

    /// <summary>Gets an empty snapshot using default comparison policies.</summary>
    public static ValueMultiSet<T> Empty { get; } = new ValueMultiSetBuilder<T>().Build();

    internal ValueMultiSet(ImmutableDictionary<GroupKey<T>, int> counts, int count, IEqualityComparer<T> policy)
    {
        this.counts = counts;
        Count = count;
        ElementComparer = policy;
    }

    /// <inheritdoc/>
    public IEqualityComparer<T> ElementComparer { get; }
    /// <summary>Gets the total multiplicity.</summary>
    public int Count { get; }
    /// <inheritdoc/>
    public int DistinctCount => counts.Count;
    /// <inheritdoc/>
    public int CountOf(T item) => counts.TryGetValue(new(item), out int n) ? n : 0;
    /// <inheritdoc/>
    public bool Contains(T item) => CountOf(item) != 0;
    /// <inheritdoc/>
    public ValueMultiSet<T> Add(T item)
    {
        int next = checked(Count + 1);
        var key = new GroupKey<T>(item);
        var result = counts.TryGetKey(key, out var stored)
            ? counts.SetItem(stored, counts[stored] + 1) : counts.Add(key, 1);
        return new(result, next, ElementComparer);
    }

    /// <inheritdoc/>
    public ValueMultiSet<T> Remove(T item)
    {
        if (!counts.TryGetKey(new(item), out var key)) return this;
        int n = counts[key];
        return new(n == 1 ? counts.Remove(key) : counts.SetItem(key, n - 1), Count - 1, ElementComparer);
    }

    IValueMultiSet<T> IValueMultiSet<T>.Add(T item) => Add(item);
    IValueMultiSet<T> IValueMultiSet<T>.Remove(T item) => Remove(item);

    /// <inheritdoc/>
    public bool Equals(IValueMultiSet<T>? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || Count != other.Count || DistinctCount != other.DistinctCount ||
            !ReferenceEquals(ElementComparer, other.ElementComparer)) return false;
        foreach (var pair in counts)
            if (other.CountOf(pair.Key.Value) != pair.Value) return false;
        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is IValueMultiSet<T> other && Equals(other);
    /// <inheritdoc/>
    public override int GetHashCode()
    {
        if (hashCache.TryGet(out int cached)) return cached;
        int hash = RuntimeHelpers.GetHashCode(ElementComparer);
        foreach (var pair in counts)
            hash = unchecked(hash + (counts.KeyComparer.GetHashCode(pair.Key) * 397 ^ pair.Value));
        return hashCache.Store(hash);
    }

    /// <summary>Compares multiplicities and policy identity.</summary>
    public static bool operator ==(ValueMultiSet<T>? x, ValueMultiSet<T>? y) => object.Equals(x, y);
    /// <summary>Tests inequality.</summary>
    public static bool operator !=(ValueMultiSet<T>? x, ValueMultiSet<T>? y) => !object.Equals(x, y);

    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator()
    {
        foreach (var pair in counts)
            for (int i = 0; i < pair.Value; i++) yield return pair.Key.Value;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
