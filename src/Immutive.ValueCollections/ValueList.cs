using System.Collections;
using System.Collections.Immutable;

namespace Immutive.ValueCollections;

/// <summary>Persistent immutable tree list with ordered list equality; indexed access and single edits are O(log n).</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueList))]
public sealed class ValueList<T> : IValueList<T>, IEquatable<ValueList<T>>
{
    private readonly ImmutableList<T> items;
    private HashCache hashCache;
    /// <summary>Gets the element equality comparer; its reference identity is part of the value domain.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    private ValueList(ImmutableList<T> items, IEqualityComparer<T> comparer)
    { this.items = items; ElementComparer = comparer; }
    internal static ValueList<T> FromImmutable(ImmutableList<T> items, IEqualityComparer<T> comparer) => new(items, comparer);
    internal ImmutableList<T>.Builder CreateNativeBuilder() => items.ToBuilder();
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    /// <remarks>An omitted or null comparer inherits an IValueSequence source's comparer, otherwise uses EqualityComparer&lt;T&gt;.Default. Pass the default comparer explicitly to reset the policy.</remarks>
    public ValueList(IEnumerable<T> items, IEqualityComparer<T>? comparer = null)
        : this(items.ToImmutableList(), comparer ?? (items as IValueSequence<T>)?.ElementComparer ?? EqualityComparer<T>.Default) { }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueList<T> Empty { get; } = new(ImmutableList<T>.Empty, EqualityComparer<T>.Default);
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Gets the element at the specified zero-based index.</summary>
    public T this[int index] => items[index];

    /// <summary>Returns a snapshot with the element appended.</summary>
    public ValueList<T> Add(T item) => With(this.items.Add(item));
    IValueList<T> IValueList<T>.Add(T item) => Add(item);
    /// <summary>Returns a snapshot with the element inserted at the specified index.</summary>
    public ValueList<T> Insert(int index, T item) => With(this.items.Insert(index, item));
    IValueList<T> IValueList<T>.Insert(int index, T item) => Insert(index, item);
    /// <summary>Returns a snapshot with the specified element replaced.</summary>
    public ValueList<T> SetItem(int index, T item) => With(this.items.SetItem(index, item));
    IValueList<T> IValueList<T>.SetItem(int index, T item) => SetItem(index, item);
    /// <summary>Returns a snapshot with the entry at the specified zero-based index removed.</summary>
    public ValueList<T> RemoveAt(int index) => With(this.items.RemoveAt(index));
    IValueList<T> IValueList<T>.RemoveAt(int index) => RemoveAt(index);
    private ValueList<T> With(ImmutableList<T> next) => ReferenceEquals(items, next) ? this : new(next, ElementComparer);
    /// <summary>Returns a snapshot with the supplied elements appended in enumeration order.</summary>
    public ValueList<T> AddRange(IEnumerable<T> values) => With(items.AddRange(values));
    /// <summary>Returns a snapshot with the supplied elements inserted at the specified index in enumeration order.</summary>
    public ValueList<T> InsertRange(int index, IEnumerable<T> values) => With(items.InsertRange(index, values));
    /// <summary>Returns a snapshot with the specified contiguous range removed.</summary>
    public ValueList<T> RemoveRange(int index, int count) => With(items.RemoveRange(index, count));
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueList<T> Clear() => ReferenceEquals(ElementComparer, EqualityComparer<T>.Default) ? Empty : With(ImmutableList<T>.Empty);
    IValueList<T> IValueList<T>.Clear() => Clear();

    // Standard immutable contracts are implemented on the concrete type so the
    // same API can run on runtimes without default interface implementations.
    IValueList<T> IValueList<T>.AddRange(IEnumerable<T> items) => ValueCollectionExtensions.AddRange(this, items);
    IValueList<T> IValueList<T>.InsertRange(int index, IEnumerable<T> items) => ValueCollectionExtensions.InsertRange(this, index, items);
    IValueList<T> IValueList<T>.Remove(T value, IEqualityComparer<T>? equalityComparer) => ImmutableListOperations.Remove(this, value, equalityComparer);
    IValueList<T> IValueList<T>.RemoveAll(Predicate<T> match) => ImmutableListOperations.RemoveAll(this, match);
    IValueList<T> IValueList<T>.RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer) => ImmutableListOperations.RemoveRange(this, items, equalityComparer);
    IValueList<T> IValueList<T>.RemoveRange(int index, int count) => ValueCollectionExtensions.RemoveRange(this, index, count);
    IValueList<T> IValueList<T>.Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer) => ImmutableListOperations.Replace(this, oldValue, newValue, equalityComparer);
    int IImmutableList<T>.IndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer)
        => ImmutableListOperations.IndexOf(this, item, index, count, equalityComparer);
    int IImmutableList<T>.LastIndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer)
        => ImmutableListOperations.LastIndexOf(this, item, index, count, equalityComparer);
    IImmutableList<T> IImmutableList<T>.Add(T value) => ((IValueList<T>)this).Add(value);
    IImmutableList<T> IImmutableList<T>.AddRange(IEnumerable<T> items) => ((IValueList<T>)this).AddRange(items);
    IImmutableList<T> IImmutableList<T>.Insert(int index, T element) => ((IValueList<T>)this).Insert(index, element);
    IImmutableList<T> IImmutableList<T>.InsertRange(int index, IEnumerable<T> items) => ((IValueList<T>)this).InsertRange(index, items);
    IImmutableList<T> IImmutableList<T>.Remove(T value, IEqualityComparer<T>? equalityComparer) => ((IValueList<T>)this).Remove(value, equalityComparer);
    IImmutableList<T> IImmutableList<T>.RemoveAll(Predicate<T> match) => ((IValueList<T>)this).RemoveAll(match);
    IImmutableList<T> IImmutableList<T>.RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer) => ((IValueList<T>)this).RemoveRange(items, equalityComparer);
    IImmutableList<T> IImmutableList<T>.RemoveRange(int index, int count) => ((IValueList<T>)this).RemoveRange(index, count);
    IImmutableList<T> IImmutableList<T>.RemoveAt(int index) => ((IValueList<T>)this).RemoveAt(index);
    IImmutableList<T> IImmutableList<T>.SetItem(int index, T value) => ((IValueList<T>)this).SetItem(index, value);
    IImmutableList<T> IImmutableList<T>.Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer) => ((IValueList<T>)this).Replace(oldValue, newValue, equalityComparer);
    IImmutableList<T> IImmutableList<T>.Clear() => ((IValueList<T>)this).Clear();

    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(ValueList<T>? other) => Equals((IValueList<T>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueList<T>? other)
    {
        if (other is not ValueList<T> list) return ValueEquality.OrderedEquals(this, other);
        if (!ReferenceEquals(ElementComparer, list.ElementComparer)) return false;
        if (ReferenceEquals(items, list.items)) return true;
        if (Count != list.Count) return false;
        var comparer = ElementComparer;
        using var left = items.GetEnumerator();
        using var right = list.items.GetEnumerator();
        while (left.MoveNext())
        {
            right.MoveNext(); // Both immutable lists have the same count.
            if (!comparer.Equals(left.Current, right.Current)) return false;
        }
        return true;
    }
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueList<T> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ValueEquality.OrderedHash(this));
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueList<T>? left, ValueList<T>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueList<T>? left, ValueList<T>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public ImmutableList<T>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
}
