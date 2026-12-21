using System.Collections.Immutable;
using System.Collections;

namespace Immutive.ValueCollections;

/// <summary>Immutable snapshot backed by a privately owned hash set. Updates copy storage.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueHashSet))]
public sealed class ValueHashSet<T> : IValueSet<T>, IEquatable<ValueHashSet<T>>
{
    private readonly HashSet<T> items;
    private HashCache hashCache;
    /// <summary>Gets the element equality comparer; its reference identity is part of the value domain.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    private ValueHashSet(HashSet<T> owned, IEqualityComparer<T> comparer)
    { items = owned; ElementComparer = comparer; }
    internal HashSet<T> CreateNativeBuilder() => Clone();
    /// <summary>Takes ownership of a hash set without copying its entries and replaces the source variable with an empty set using the same comparer.</summary>
    /// <param name="source">The exclusively owned set to transfer. The variable is empty after a successful transfer.</param>
    /// <returns>A value set that owns the transferred storage and retains the source's comparer.</returns>
    /// <remarks>
    /// This operation takes O(1) time and additional storage and retains the source's allocated capacity.
    /// The caller must stop using every other alias or mutable view that can modify the transferred set.
    /// Changing it after transfer violates snapshot immutability and can invalidate cached hash codes.
    /// Resetting one source variable does not establish exclusive ownership; the compiler and analyzer do not verify it.
    /// Element objects and the comparer are not deep-cloned and must retain stable equality and hashing behavior.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    public static ValueHashSet<T> UnsafeMoveFrom(ref HashSet<T> source)
    {
        Guard.NotNull(source, nameof(source));
        var replacement = new HashSet<T>(source.Comparer);
        var snapshot = new ValueHashSet<T>(source, source.Comparer);
        source = replacement;
        return snapshot;
    }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueHashSet(IEnumerable<T> items) : this(items, EqualityComparer<T>.Default) { }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueHashSet(IEnumerable<T> items, IEqualityComparer<T> comparer)
    {
        ElementComparer = comparer ?? throw new ArgumentNullException(nameof(comparer));
        this.items = new(items, ElementComparer);
    }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueHashSet<T> Empty { get; } = new(new HashSet<T>(EqualityComparer<T>.Default), EqualityComparer<T>.Default);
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
    public ValueHashSet<T> Add(T item)
    {
        if (items.Contains(item)) return this;
        var copy = Clone();
        copy.Add(item);
        return new(copy, ElementComparer);
    }

    /// <summary>Returns a snapshot without the specified element; a missing element is a no-op.</summary>
    public ValueHashSet<T> Remove(T item)
    {
        if (!items.Contains(item)) return this;
        var copy = Clone();
        copy.Remove(item);
        return new(copy, ElementComparer);
    }

    /// <summary>Returns a snapshot containing the union of this set and the supplied elements.</summary>
    public ValueHashSet<T> Union(IEnumerable<T> other)
    {
        Guard.NotNull(other, nameof(other));
        var copy = Clone();
        copy.UnionWith(other);
        return new(copy, ElementComparer);
    }

    /// <summary>Returns a snapshot containing only elements common to both sets.</summary>
    public ValueHashSet<T> Intersect(IEnumerable<T> other)
    {
        Guard.NotNull(other, nameof(other));
        var copy = Clone();
        copy.IntersectWith(other);
        return new(copy, ElementComparer);
    }

    /// <summary>Returns a snapshot excluding the supplied elements.</summary>
    public ValueHashSet<T> Except(IEnumerable<T> other)
    {
        Guard.NotNull(other, nameof(other));
        var copy = Clone();
        copy.ExceptWith(other);
        return new(copy, ElementComparer);
    }

    /// <summary>Returns a snapshot containing elements in exactly one of the two sets.</summary>
    public ValueHashSet<T> SymmetricExcept(IEnumerable<T> other)
    {
        Guard.NotNull(other, nameof(other));
        var copy = Clone();
        copy.SymmetricExceptWith(other);
        return new(copy, ElementComparer);
    }
    private HashSet<T> Clone() => new(items, ElementComparer);
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueHashSet<T> Clear() => ReferenceEquals(ElementComparer, EqualityComparer<T>.Default) ? Empty : new(Array.Empty<T>(), ElementComparer);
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
    public bool Equals(ValueHashSet<T>? other) => Equals((IValueSet<T>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueSet<T>? other)
    {
        if (other is not ValueHashSet<T> set) return ValueEquality.SetEquals(this, other);
        if (ReferenceEquals(this, set)) return true;
        if (Count != set.Count || !ReferenceEquals(ElementComparer, set.ElementComparer)) return false;
        foreach (var item in items)
            if (!set.items.Contains(item)) return false;
        return true;
    }
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueSet<T> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ValueEquality.SetHash(this));
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueHashSet<T>? left, ValueHashSet<T>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueHashSet<T>? left, ValueHashSet<T>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public HashSet<T>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
}
