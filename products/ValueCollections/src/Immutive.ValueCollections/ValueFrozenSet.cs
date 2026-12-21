using System.Collections.Immutable;
using System.Collections;
using System.Collections.Frozen;

namespace Immutive.ValueCollections;

/// <summary>Read-optimized immutable set. Updates rebuild the frozen table.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueFrozenSet))]
public sealed class ValueFrozenSet<T> : IValueSet<T>, IEquatable<ValueFrozenSet<T>>
{
    private readonly FrozenSet<T> items;
    private HashCache hashCache;
    /// <summary>Gets the element equality comparer; its reference identity is part of the value domain.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueFrozenSet(IEnumerable<T> items) : this(items, EqualityComparer<T>.Default) { }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueFrozenSet(IEnumerable<T> items, IEqualityComparer<T> comparer)
    {
        ElementComparer = comparer ?? throw new ArgumentNullException(nameof(comparer));
        this.items = items.ToFrozenSet(ElementComparer);
    }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueFrozenSet<T> Empty { get; } = new(Array.Empty<T>());
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Tests membership using the element equality policy.</summary>
    public bool Contains(T item) => items.Contains(item);
    /// <summary>Tests whether this set is a strict subset of the supplied elements under its equality policy.</summary>
    public bool IsProperSubsetOf(IEnumerable<T> other) => items.IsProperSubsetOf(other);
    /// <summary>Tests whether this set is a strict superset of the supplied elements under its equality policy.</summary>
    public bool IsProperSupersetOf(IEnumerable<T> other) => items.IsProperSupersetOf(other);
    /// <summary>Tests whether all elements of this set occur in the supplied elements under its equality policy.</summary>
    public bool IsSubsetOf(IEnumerable<T> other) => items.IsSubsetOf(other);
    /// <summary>Tests whether this set contains all supplied elements under its equality policy.</summary>
    public bool IsSupersetOf(IEnumerable<T> other) => items.IsSupersetOf(other);
    /// <summary>Tests whether the sets have at least one element in common under this set's equality policy.</summary>
    public bool Overlaps(IEnumerable<T> other) => items.Overlaps(other);
    /// <summary>Tests membership equivalence to the supplied elements under this set's equality policy.</summary>
    public bool SetEquals(IEnumerable<T> other) => items.SetEquals(other);
    /// <summary>Returns a snapshot with the element added; equivalent existing elements are unchanged.</summary>
    public ValueFrozenSet<T> Add(T item) => Contains(item) ? this : new(items.Append(item), ElementComparer);
    /// <summary>Returns a snapshot without the specified element; a missing element is a no-op.</summary>
    public ValueFrozenSet<T> Remove(T item) => Contains(item) ? new(items.Where(x => !ElementComparer.Equals(x, item)), ElementComparer) : this;
    /// <summary>Returns a snapshot containing the union of this set and the supplied elements.</summary>
    public ValueFrozenSet<T> Union(IEnumerable<T> other) { var copy = new HashSet<T>(items, ElementComparer); copy.UnionWith(other); return new(copy, ElementComparer); }
    /// <summary>Returns a snapshot containing only elements common to both sets.</summary>
    public ValueFrozenSet<T> Intersect(IEnumerable<T> other) { var copy = new HashSet<T>(items, ElementComparer); copy.IntersectWith(other); return new(copy, ElementComparer); }
    /// <summary>Returns a snapshot excluding the supplied elements.</summary>
    public ValueFrozenSet<T> Except(IEnumerable<T> other) { var copy = new HashSet<T>(items, ElementComparer); copy.ExceptWith(other); return new(copy, ElementComparer); }
    /// <summary>Returns a snapshot containing elements in exactly one of the two sets.</summary>
    public ValueFrozenSet<T> SymmetricExcept(IEnumerable<T> other) { var copy = new HashSet<T>(items, ElementComparer); copy.SymmetricExceptWith(other); return new(copy, ElementComparer); }
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueFrozenSet<T> Clear() => Count == 0 ? this : new(Array.Empty<T>(), ElementComparer);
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
    public bool Equals(ValueFrozenSet<T>? other) => Equals((IValueSet<T>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueSet<T>? other)
    {
        if (other is not ValueFrozenSet<T> set) return ValueEquality.SetEquals(this, other);
        if (Count != set.Count || !ReferenceEquals(ElementComparer, set.ElementComparer)) return false;
        if (ReferenceEquals(items, set.items)) return true;
        foreach (var item in items)
            if (!set.items.Contains(item)) return false;
        return true;
    }
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueSet<T> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ValueEquality.SetHash(this));
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueFrozenSet<T>? left, ValueFrozenSet<T>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueFrozenSet<T>? left, ValueFrozenSet<T>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public FrozenSet<T>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
}
