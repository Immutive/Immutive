using System.Collections;
using System.Collections.Immutable;

namespace Immutive.ValueCollections;

/// <summary>Persistent FIFO queue; enumeration is dequeue order. Dequeue is amortized constant time for linear use.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueQueue))]
public sealed class ValueQueue<T> : IValueQueue<T>, IEquatable<ValueQueue<T>>
{
    private readonly ImmutableQueue<T> items;
    private HashCache hashCache;
    /// <summary>Gets the element equality comparer; its reference identity is part of the value domain.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    private ValueQueue(ImmutableQueue<T> items, int count, IEqualityComparer<T> comparer)
    { this.items = items; Count = count; ElementComparer = comparer; }
    /// <summary>Input is enumerated in dequeue order.</summary>
    /// <remarks>An omitted or null comparer inherits an IValueSequence source's comparer, otherwise uses EqualityComparer&lt;T&gt;.Default. Pass the default comparer explicitly to reset the policy.</remarks>
    public ValueQueue(IEnumerable<T> items, IEqualityComparer<T>? comparer = null)
    {
        Guard.NotNull(items, nameof(items));
        ElementComparer = comparer ?? (items as IValueSequence<T>)?.ElementComparer ?? EqualityComparer<T>.Default;
        var current = ImmutableQueue<T>.Empty;
        int count = 0;
        foreach (var item in items) { current = current.Enqueue(item); count = checked(count + 1); }
        this.items = current;
        Count = count;
    }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueQueue<T> Empty { get; } = new(ImmutableQueue<T>.Empty, 0, EqualityComparer<T>.Default);
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count { get; }
    /// <summary>Gets whether this collection contains no elements.</summary>
    public bool IsEmpty => Count == 0;
    /// <summary>Returns the next element without removing it; throws if empty.</summary>
    public T Peek() => items.Peek();
    /// <summary>Returns a queue with the specified element appended.</summary>
    public ValueQueue<T> Enqueue(T item) => new(items.Enqueue(item), checked(Count + 1), ElementComparer);
    /// <summary>Returns a queue with its first element removed; throws if empty.</summary>
    public ValueQueue<T> Dequeue() => new(items.Dequeue(), Count - 1, ElementComparer);
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueQueue<T> Clear() => IsEmpty ? this : ReferenceEquals(ElementComparer, EqualityComparer<T>.Default) ? Empty : new(ImmutableQueue<T>.Empty, 0, ElementComparer);
    IValueQueue<T> IValueQueue<T>.Enqueue(T item) => Enqueue(item);
    IValueQueue<T> IValueQueue<T>.Dequeue() => Dequeue();
    IValueQueue<T> IValueQueue<T>.Clear() => Clear();

    // Standard immutable contracts are implemented on the concrete type so the
    // same API can run on runtimes without default interface implementations.
    bool IImmutableQueue<T>.IsEmpty => IsEmpty;
    T IImmutableQueue<T>.Peek() => ((IValueQueue<T>)this).Peek();
    IImmutableQueue<T> IImmutableQueue<T>.Enqueue(T value) => ((IValueQueue<T>)this).Enqueue(value);
    IImmutableQueue<T> IImmutableQueue<T>.Dequeue() => ((IValueQueue<T>)this).Dequeue();
    IImmutableQueue<T> IImmutableQueue<T>.Clear() => ((IValueQueue<T>)this).Clear();

    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(ValueQueue<T>? other) => Equals((IValueQueue<T>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueQueue<T>? other) =>
        other is ValueQueue<T> queue && ReferenceEquals(ElementComparer, queue.ElementComparer) && ReferenceEquals(items, queue.items) || ValueEquality.OrderedEquals(this, other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueQueue<T> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ValueEquality.OrderedHash(this));
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueQueue<T>? left, ValueQueue<T>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueQueue<T>? left, ValueQueue<T>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public ImmutableQueue<T>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
}
