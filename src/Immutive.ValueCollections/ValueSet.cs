using System.Collections;
using System.Collections.Immutable;

namespace Immutive.ValueCollections;

/// <summary>Persistent immutable hash set; equality is unordered and updates share unchanged nodes.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueSet))]
public sealed class ValueSet<T> : IValueSet<T>, IEquatable<ValueSet<T>>
{
    private readonly ImmutableHashSet<T> items;
    private HashCache hashCache;
    private ValueSet(ImmutableHashSet<T> items) => this.items = items;
    internal static ValueSet<T> FromImmutable(ImmutableHashSet<T> items) => new(items);
    internal ImmutableHashSet<T>.Builder CreateNativeBuilder() => items.ToBuilder();
    /// <summary>Gets the element equality comparer; its reference identity is part of the value domain.</summary>
    public IEqualityComparer<T> ElementComparer => items.KeyComparer;
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueSet(IEnumerable<T> items) : this(items, EqualityComparer<T>.Default) { }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueSet(IEnumerable<T> items, IEqualityComparer<T> comparer)
        : this(ImmutableHashSet.Create<T>(comparer ?? throw new ArgumentNullException(nameof(comparer))).Union(items)) { }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueSet<T> Empty { get; } = new(ImmutableHashSet<T>.Empty);
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Tests membership using the element equality policy.</summary>
    public bool Contains(T item) => items.Contains(item);
    /// <summary>Tests whether this set is a strict subset of the supplied elements under its equality policy.</summary>
    public bool IsProperSubsetOf(IEnumerable<T> other) => items.IsProperSubsetOf(other);
    /// <summary>Tests whether this set is a strict superset of the supplied elements under its equality policy.</summary>
    /// <remarks>Equivalent input values count once. Streams the input at most once using O(r) temporary storage for r distinct elements consumed.</remarks>
    public bool IsProperSupersetOf(IEnumerable<T> other)
    {
        Guard.NotNull(other, nameof(other));
        return items.IsProperSupersetOf(other.Distinct(ElementComparer));
    }
    /// <summary>Tests whether all elements of this set occur in the supplied elements under its equality policy.</summary>
    public bool IsSubsetOf(IEnumerable<T> other) => items.IsSubsetOf(other);
    /// <summary>Tests whether this set contains all supplied elements under its equality policy.</summary>
    public bool IsSupersetOf(IEnumerable<T> other) => items.IsSupersetOf(other);
    /// <summary>Tests whether the sets have at least one element in common under this set's equality policy.</summary>
    public bool Overlaps(IEnumerable<T> other) => items.Overlaps(other);
    /// <summary>Tests membership equivalence to the supplied elements under this set's equality policy.</summary>
    public bool SetEquals(IEnumerable<T> other) => items.SetEquals(other);
    /// <summary>Returns a snapshot with the element added; equivalent existing elements are unchanged.</summary>
    public ValueSet<T> Add(T item) => With(this.items.Add(item));
    IValueSet<T> IValueSet<T>.Add(T item) => Add(item);
    /// <summary>Returns a snapshot without the specified element; a missing element is a no-op.</summary>
    public ValueSet<T> Remove(T item) => With(this.items.Remove(item));
    IValueSet<T> IValueSet<T>.Remove(T item) => Remove(item);
    /// <summary>Returns a snapshot containing the union of this set and the supplied elements.</summary>
    public ValueSet<T> Union(IEnumerable<T> items) => With(this.items.Union(items));
    IValueSet<T> IValueSet<T>.Union(IEnumerable<T> items) => Union(items);
    /// <summary>Returns a snapshot containing only elements common to both sets.</summary>
    public ValueSet<T> Intersect(IEnumerable<T> items) => With(this.items.Intersect(items));
    IValueSet<T> IValueSet<T>.Intersect(IEnumerable<T> items) => Intersect(items);
    /// <summary>Returns a snapshot excluding the supplied elements.</summary>
    public ValueSet<T> Except(IEnumerable<T> items) => With(this.items.Except(items));
    IValueSet<T> IValueSet<T>.Except(IEnumerable<T> items) => Except(items);
    /// <summary>Returns a snapshot containing elements in exactly one of the two sets.</summary>
    public ValueSet<T> SymmetricExcept(IEnumerable<T> items) => With(this.items.SymmetricExcept(items));
    IValueSet<T> IValueSet<T>.SymmetricExcept(IEnumerable<T> items) => SymmetricExcept(items);
    private ValueSet<T> With(ImmutableHashSet<T> next) => ReferenceEquals(items, next) ? this : new(next);
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueSet<T> Clear() => With(items.Clear());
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
    public bool Equals(ValueSet<T>? other) => Equals((IValueSet<T>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueSet<T>? other)
    {
        if (other is not ValueSet<T> set) return ValueEquality.SetEquals(this, other);
        if (ReferenceEquals(items, set.items)) return true;
        if (Count != set.Count || !ReferenceEquals(ElementComparer, set.ElementComparer)) return false;
        foreach (var item in items) if (!set.items.Contains(item)) return false;
        return true;
    }
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueSet<T> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ValueEquality.SetHash(this));
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueSet<T>? left, ValueSet<T>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueSet<T>? left, ValueSet<T>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public ImmutableHashSet<T>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
}
