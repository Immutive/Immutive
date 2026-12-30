using System.Collections.Immutable;
using System.Collections;
using System.Threading;

namespace Immutive.ValueCollections;

/// <summary>Persistent, value-equal LIFO stack. Each nonempty stack is itself a shared node.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueStack))]
public sealed class ValueStack<T> : IValueStack<T>, IEquatable<ValueStack<T>>
{
    private readonly T item = default!;
    private readonly ValueStack<T>? tail;
    // Count never goes negative. Its sign bit publishes the cached hash, so
    // each shared node needs no separate ready field and zero is cacheable.
    private int countAndHashReady;
    private int cachedHash;
    /// <summary>Gets the element equality comparer; its reference identity is part of the value domain.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    private ValueStack(IEqualityComparer<T> comparer) => ElementComparer = comparer;
    private ValueStack(T item, ValueStack<T> tail)
    {
        this.item = item;
        this.tail = tail;
        countAndHashReady = checked(tail.Count + 1);
        ElementComparer = tail.ElementComparer;
    }

    /// <summary>Input is enumerated in top-to-bottom order and snapshotted.</summary>
    /// <remarks>An omitted or null comparer inherits an IValueSequence source's comparer, otherwise uses EqualityComparer&lt;T&gt;.Default. Pass the default comparer explicitly to reset the policy.</remarks>
    public ValueStack(IEnumerable<T> items, IEqualityComparer<T>? comparer = null)
    {
        Guard.NotNull(items, nameof(items));
        ElementComparer = comparer ?? (items as IValueSequence<T>)?.ElementComparer ?? EqualityComparer<T>.Default;
        if (items is ValueStack<T> stack && ReferenceEquals(ElementComparer, stack.ElementComparer))
        {
            item = stack.item; tail = stack.tail; countAndHashReady = stack.Count;
            return;
        }
        var values = items.ToArray();
        if (values.Length == 0) return;
        var current = ReferenceEquals(ElementComparer, EqualityComparer<T>.Default) ? Empty : new ValueStack<T>(ElementComparer);
        for (int i = values.Length - 1; i > 0; i--) current = current.Push(values[i]);
        item = values[0]; tail = current; countAndHashReady = values.Length;
    }

    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueStack<T> Empty { get; } = new(EqualityComparer<T>.Default);
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => countAndHashReady & int.MaxValue;
    /// <summary>Gets whether this collection contains no elements.</summary>
    public bool IsEmpty => tail is null;
    /// <summary>Returns the next element without removing it; throws if empty.</summary>
    public T Peek() => !IsEmpty ? item : throw new InvalidOperationException("Empty stack.");
    /// <summary>Returns a new stack with the specified element on top.</summary>
    public ValueStack<T> Push(T item) => new(item, this);
    /// <summary>Returns the existing shared tail; throws if the stack is empty.</summary>
    public ValueStack<T> Pop() => tail ?? throw new InvalidOperationException("Empty stack.");
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueStack<T> Clear() => IsEmpty ? this : ReferenceEquals(ElementComparer, EqualityComparer<T>.Default) ? Empty : new ValueStack<T>(ElementComparer);
    IValueStack<T> IValueStack<T>.Push(T item) => Push(item);
    IValueStack<T> IValueStack<T>.Pop() => Pop();
    IValueStack<T> IValueStack<T>.Clear() => Clear();

    // Standard immutable contracts are implemented on the concrete type so the
    // same API can run on runtimes without default interface implementations.
    bool IImmutableStack<T>.IsEmpty => IsEmpty;
    T IImmutableStack<T>.Peek() => ((IValueStack<T>)this).Peek();
    IImmutableStack<T> IImmutableStack<T>.Push(T value) => ((IValueStack<T>)this).Push(value);
    IImmutableStack<T> IImmutableStack<T>.Pop() => ((IValueStack<T>)this).Pop();
    IImmutableStack<T> IImmutableStack<T>.Clear() => ((IValueStack<T>)this).Clear();

    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(ValueStack<T>? other) => Equals((IValueStack<T>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueStack<T>? other)
    {
        if (other is not ValueStack<T> stack) return ValueEquality.OrderedEquals(this, other);
        if (Count != stack.Count || !ReferenceEquals(ElementComparer, stack.ElementComparer)) return false;
        var x = this;
        var y = stack;
        var comparer = ElementComparer;
        while (!ReferenceEquals(x, y))
        {
            if (x.IsEmpty || y.IsEmpty) return x.IsEmpty && y.IsEmpty;
            if (!comparer.Equals(x.item, y.item)) return false;
            x = x.tail!;
            y = y.tail!;
        }
        return true;
    }

    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueStack<T> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode()
    {
        int count = Volatile.Read(ref countAndHashReady);
        if (count < 0) return cachedHash;
        // Exactly the same algorithm as ValueEquality.OrderedHash for cross-storage equality.
        var comparer = ElementComparer;
        var builder = ValueEquality.StartOrderedHash(count, comparer);
        for (var node = this; !node.IsEmpty; node = node.tail!)
            builder.Add(node.item is null ? 0 : comparer.GetHashCode(node.item));
        // Concurrent computations produce the same hash for stable elements.
        // Publish only after all comparer calls have succeeded.
        int hash = builder.ToHashCode();
        cachedHash = hash;
        Volatile.Write(ref countAndHashReady, count | int.MinValue);
        return hash;
    }

    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueStack<T>? left, ValueStack<T>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueStack<T>? left, ValueStack<T>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public Enumerator GetEnumerator() => new(this);
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Independent value-type enumerator over a persistent stack.</summary>
    public struct Enumerator : IEnumerator<T>
    {
        private readonly ValueStack<T>? first;
        private ValueStack<T>? next;
        private ValueStack<T>? current;
        internal Enumerator(ValueStack<T> stack) { first = stack; next = stack; current = null; }
        /// <summary>Gets the element at the current enumerator position.</summary>
        public T Current => current is not null ? current.item : throw new InvalidOperationException("Enumerator is not positioned.");
        object? IEnumerator.Current => Current;
        /// <summary>Advances to the next element and returns false at the end.</summary>
        public bool MoveNext()
        {
            if (next is null || next.IsEmpty) { current = null; return false; }
            current = next;
            next = next.tail;
            return true;
        }
        /// <summary>Resets the enumerator to its initial position.</summary>
        public void Reset() { next = first; current = null; }
        /// <summary>Releases enumerator resources.</summary>
        public void Dispose() { }
    }
}
