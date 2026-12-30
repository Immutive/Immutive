using System.Collections;
using System.Collections.Immutable;

namespace Immutive.ValueCollections;

/// <summary>Persistent sorted set; sorting is not part of set identity.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueSortedSet))]
public sealed class ValueSortedSet<T> : IValueSortedSet<T>, IEquatable<ValueSortedSet<T>>
{
    private readonly ImmutableSortedSet<T> items;
    private HashCache hashCache;
    /// <summary>Gets the element equality comparer; its reference identity is part of the value domain.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    /// <summary>Gets the ordering comparer used by this storage; zero comparison must agree with key or element equality.</summary>
    public IComparer<T> OrderingComparer => items.KeyComparer;
    private ValueSortedSet(ImmutableSortedSet<T> owned, IEqualityComparer<T> equality)
    { items = owned; ElementComparer = equality; }
    internal static ValueSortedSet<T> FromImmutable(ImmutableSortedSet<T> items, IEqualityComparer<T> equality) => new(items, equality);
    internal ImmutableSortedSet<T>.Builder CreateNativeBuilder() => items.ToBuilder();
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueSortedSet(IEnumerable<T> items) : this(items, Sorting<T>.Default) { }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    /// <remarks>The ordering comparer must not be null. An omitted or null equality comparer uses EqualityComparer&lt;T&gt;.Default; source policies are not inherited.</remarks>
    public ValueSortedSet(IEnumerable<T> items, IComparer<T> orderingComparer, IEqualityComparer<T>? equalityComparer = null)
    {
        Guard.NotNull(items, nameof(items));
        Guard.NotNull(orderingComparer, nameof(orderingComparer));
        ElementComparer = equalityComparer ?? EqualityComparer<T>.Default;
        var builder = ImmutableSortedSet.CreateBuilder<T>(orderingComparer);
        foreach (var item in items)
        {
            if (builder.TryGetValue(item, out var actual)) Sorting<T>.RequireSame(item, actual, ElementComparer);
            builder.Add(item);
        }
        this.items = builder.ToImmutable();
    }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueSortedSet<T> Empty { get; } = new(ImmutableSortedSet.Create<T>(Sorting<T>.Default), EqualityComparer<T>.Default);
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Tests membership using the element equality policy.</summary>
    public bool Contains(T item) => items.TryGetValue(item, out var actual) && ElementComparer.Equals(item, actual);
    private ValueSortedSet<T> With(ImmutableSortedSet<T> next) => ReferenceEquals(items, next) ? this : new(next, ElementComparer);
    /// <summary>Returns a snapshot with the element added; equivalent existing elements are unchanged.</summary>
    public ValueSortedSet<T> Add(T item)
    {
        if (!HasKnownSemantics && items.TryGetValue(item, out var actual))
            Sorting<T>.RequireSame(item, actual, ElementComparer);
        return With(items.Add(item));
    }
    /// <summary>Returns a snapshot without the specified element; a missing element is a no-op.</summary>
    public ValueSortedSet<T> Remove(T item) => Contains(item) ? With(items.Remove(item)) : this;
    // Algebra and relations use the selected equality policy, not accidental comparer-zero matches.
    private HashSet<T> HashSet() => new(items, ElementComparer);
    /// <summary>Tests whether this set is a strict subset of the supplied elements under its equality policy.</summary>
    public bool IsProperSubsetOf(IEnumerable<T> other) => HashSet().IsProperSubsetOf(other);
    /// <summary>Tests whether this set is a strict superset of the supplied elements under its equality policy.</summary>
    public bool IsProperSupersetOf(IEnumerable<T> other) => HashSet().IsProperSupersetOf(other);
    /// <summary>Tests whether all elements of this set occur in the supplied elements under its equality policy.</summary>
    public bool IsSubsetOf(IEnumerable<T> other) => HashSet().IsSubsetOf(other);
    /// <summary>Tests whether this set contains all supplied elements under its equality policy.</summary>
    public bool IsSupersetOf(IEnumerable<T> other) => HashSet().IsSupersetOf(other);
    /// <summary>Tests whether the sets have at least one element in common under this set's equality policy.</summary>
    public bool Overlaps(IEnumerable<T> other)
    {
        // The hash-based implementation never orders a probe. Do not start calling
        // application code through CompareTo, or omit calls to a custom hash policy.
        if (!HasKnownSemantics || Count < 8)
            return HashSet().Overlaps(other);

        Guard.NotNull(other, nameof(other));
        // Read the input once, without asking it for a count. Bound the extra tree
        // work on long streams (including many repetitions of a missing value).
        int remaining = Math.Min(Count / 8, 32);
        using var probes = other.GetEnumerator();
        while (remaining-- > 0)
        {
            if (!probes.MoveNext()) return false;
            if (items.Contains(probes.Current)) return true;
        }
        if (!probes.MoveNext()) return false;
        var index = HashSet();
        do
        {
            if (index.Contains(probes.Current)) return true;
        } while (probes.MoveNext());
        return false;
    }

    // Some legacy runtimes hash equal NaNs differently. Keep floating-point
    // membership on one path regardless of where a match occurs in the input.
    // Native integers lack default ordering on older .NET Framework targets.
    private static readonly bool BuiltInElement =
        (typeof(T).IsPrimitive && typeof(T) != typeof(float) && typeof(T) != typeof(double)
            && typeof(T) != typeof(IntPtr) && typeof(T) != typeof(UIntPtr))
        || typeof(T).IsEnum
        || typeof(T) == typeof(string) || typeof(T) == typeof(decimal) || typeof(T) == typeof(Guid)
        || typeof(T) == typeof(TimeSpan) || typeof(T) == typeof(DateTime)
#if NET6_0_OR_GREATER
        || typeof(T) == typeof(DateOnly) || typeof(T) == typeof(TimeOnly)
#endif
        || typeof(T) == typeof(DateTimeOffset);
    private bool HasKnownSemantics => BuiltInElement
        && ReferenceEquals(OrderingComparer, Sorting<T>.Default)
        && ReferenceEquals(ElementComparer, EqualityComparer<T>.Default);

    /// <summary>Tests membership equivalence to the supplied elements under this set's equality policy.</summary>
    public bool SetEquals(IEnumerable<T> other)
    {
        // Preserve custom comparer calls and specialized collection paths
        // (including observable Count calls on user-defined collections).
        if (!HasKnownSemantics || Count == 0 ||
            (other is ICollection<T> && other is not T[] && other.GetType() != typeof(List<T>)))
            return HashSet().SetEquals(other);

        Guard.NotNull(other, nameof(other));
        if (other is ValueSortedSet<T> set && set.HasKnownSemantics) return Equals(set);
        using var input = other.GetEnumerator();
        using var sorted = items.GetEnumerator();
        int matched = 0, probes = 32;
        bool hasNext = sorted.MoveNext();
        while (input.MoveNext())
        {
            T value = input.Current;
            if (hasNext && ElementComparer.Equals(sorted.Current, value))
            {
                matched++;
                hasNext = sorted.MoveNext();
                continue;
            }

            // The matched prefix contains every rank below 'matched'. Skip
            // occasional repetitions, but bound tree lookups on duplicate runs.
            if (probes-- > 0)
            {
                int rank = items.IndexOf(value);
                if (rank < 0) return false;
                if (rank < matched) continue;
            }

            // Different order or a long run. Replay the distinct prefix
            // from the immutable receiver without restarting the input.
            return HashSet().SetEquals(WithPrefix(matched, value, input));
        }
        return !hasNext;
    }

    private IEnumerable<T> WithPrefix(int count, T current, IEnumerator<T> input)
    {
        if (count > 0)
        {
            using var prefix = items.GetEnumerator();
            for (int i = 0; i < count; i++)
            {
                prefix.MoveNext();
                yield return prefix.Current;
            }
        }
        yield return current;
        while (input.MoveNext()) yield return input.Current;
    }

    /// <summary>Returns a snapshot containing the union of this set and the supplied elements.</summary>
    public ValueSortedSet<T> Union(IEnumerable<T> other) { var builder = this.ToBuilder(); builder.UnionWith(other); return (ValueSortedSet<T>)builder.Build(); }
    /// <summary>Returns a snapshot containing only elements common to both sets.</summary>
    public ValueSortedSet<T> Intersect(IEnumerable<T> other) { var builder = this.ToBuilder(); builder.IntersectWith(other); return (ValueSortedSet<T>)builder.Build(); }
    /// <summary>Returns a snapshot excluding the supplied elements.</summary>
    public ValueSortedSet<T> Except(IEnumerable<T> other) { var builder = this.ToBuilder(); builder.ExceptWith(other); return (ValueSortedSet<T>)builder.Build(); }
    /// <summary>Returns a snapshot containing elements in exactly one of the two sets.</summary>
    public ValueSortedSet<T> SymmetricExcept(IEnumerable<T> other) { var builder = this.ToBuilder(); builder.SymmetricExceptWith(other); return (ValueSortedSet<T>)builder.Build(); }
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueSortedSet<T> Clear() => With(items.Clear());
    IValueSortedSet<T> IValueSortedSet<T>.Add(T item) => Add(item);
    IValueSortedSet<T> IValueSortedSet<T>.Remove(T item) => Remove(item);
    IValueSortedSet<T> IValueSortedSet<T>.Union(IEnumerable<T> items) => Union(items);
    IValueSortedSet<T> IValueSortedSet<T>.Intersect(IEnumerable<T> items) => Intersect(items);
    IValueSortedSet<T> IValueSortedSet<T>.Except(IEnumerable<T> items) => Except(items);
    IValueSortedSet<T> IValueSortedSet<T>.SymmetricExcept(IEnumerable<T> items) => SymmetricExcept(items);
    IValueSortedSet<T> IValueSortedSet<T>.Clear() => Clear();
    IValueSet<T> IValueSet<T>.Add(T item) => Add(item);
    IValueSet<T> IValueSet<T>.Remove(T item) => Remove(item);
    IValueSet<T> IValueSet<T>.Union(IEnumerable<T> items) => Union(items);
    IValueSet<T> IValueSet<T>.Intersect(IEnumerable<T> items) => Intersect(items);
    IValueSet<T> IValueSet<T>.Except(IEnumerable<T> items) => Except(items);
    IValueSet<T> IValueSet<T>.SymmetricExcept(IEnumerable<T> items) => SymmetricExcept(items);
    IValueSet<T> IValueSet<T>.Clear() => Clear();

    // Standard immutable contracts are implemented on the concrete type so the
    // same API can run on runtimes without default interface implementations.
    bool IImmutableSet<T>.TryGetValue(T equalValue, out T actualValue)
        => ImmutableLookupOperations.TryGetValue(this, equalValue, out actualValue);
    bool IImmutableSet<T>.Contains(T value) => ((IValueSet<T>)this).Contains(value);
    bool IImmutableSet<T>.IsSubsetOf(IEnumerable<T> other) => ((IValueSet<T>)this).IsSubsetOf(other);
    bool IImmutableSet<T>.IsSupersetOf(IEnumerable<T> other) => ((IValueSet<T>)this).IsSupersetOf(other);
    bool IImmutableSet<T>.IsProperSubsetOf(IEnumerable<T> other) => ((IValueSet<T>)this).IsProperSubsetOf(other);
    bool IImmutableSet<T>.IsProperSupersetOf(IEnumerable<T> other) => ((IValueSet<T>)this).IsProperSupersetOf(other);
    bool IImmutableSet<T>.Overlaps(IEnumerable<T> other) => ((IValueSet<T>)this).Overlaps(other);
    bool IImmutableSet<T>.SetEquals(IEnumerable<T> other) => ((IValueSet<T>)this).SetEquals(other);
    IImmutableSet<T> IImmutableSet<T>.Add(T value) => ((IValueSet<T>)this).Add(value);
    IImmutableSet<T> IImmutableSet<T>.Remove(T value) => ((IValueSet<T>)this).Remove(value);
    IImmutableSet<T> IImmutableSet<T>.Union(IEnumerable<T> other) => ((IValueSet<T>)this).Union(other);
    IImmutableSet<T> IImmutableSet<T>.Intersect(IEnumerable<T> other) => ((IValueSet<T>)this).Intersect(other);
    IImmutableSet<T> IImmutableSet<T>.Except(IEnumerable<T> other) => ((IValueSet<T>)this).Except(other);
    IImmutableSet<T> IImmutableSet<T>.SymmetricExcept(IEnumerable<T> other) => ((IValueSet<T>)this).SymmetricExcept(other);
    IImmutableSet<T> IImmutableSet<T>.Clear() => ((IValueSet<T>)this).Clear();

    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(ValueSortedSet<T>? other) => Equals((IValueSet<T>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueSet<T>? other)
    {
        if (other is not ValueSortedSet<T> set || !ReferenceEquals(OrderingComparer, set.OrderingComparer))
            return ValueEquality.SetEquals(this, other);
        if (Count != set.Count || !ReferenceEquals(ElementComparer, set.ElementComparer)) return false;
        if (ReferenceEquals(items, set.items)) return true;
        var order = OrderingComparer;
        var equality = ElementComparer;
        using var x = items.GetEnumerator();
        using var y = set.items.GetEnumerator();
        while (x.MoveNext())
        {
            y.MoveNext(); // Same count and ordering.
            if (order.Compare(x.Current, y.Current) != 0 || !equality.Equals(x.Current, y.Current)) return false;
        }
        return true;
    }
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueSet<T> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ValueEquality.SetHash(this));
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueSortedSet<T>? left, ValueSortedSet<T>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueSortedSet<T>? left, ValueSortedSet<T>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public ImmutableSortedSet<T>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
}
