using System.Collections;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Immutive.ValueCollections;

/// <summary>Contiguous immutable array with ordered list equality; indexed reads are O(1), updates copy storage.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueArray))]
public sealed class ValueArray<T> : IValueList<T>, IEquatable<ValueArray<T>>
{
    private readonly ImmutableArray<T> items;
    /// <summary>Views this snapshot without copying. The elements themselves are not deep-frozen.</summary>
    public ReadOnlySpan<T> AsSpan() => items.AsSpan();

    /// <summary>Returns a zero-copy view that may be retained across awaits by trusted read-only consumers.</summary>
    /// <remarks>Never mutate the storage through MemoryMarshal, aliases or native calls. Doing so can
    /// invalidate snapshots, cached hashes and dictionary keys. Copy before passing to untrusted code.</remarks>
    public ReadOnlyMemory<T> UnsafeAsMemory() => items.AsMemory();

    private HashCache hashCache;
    /// <summary>Gets the element equality comparer; its reference identity is part of the value domain.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    private ValueArray(ImmutableArray<T> items, IEqualityComparer<T> comparer)
    { this.items = items; ElementComparer = comparer; }
    internal ImmutableArray<T>.Builder CreateNativeBuilder() => items.ToBuilder();
    internal static ValueArray<T> FromImmutable(ImmutableArray<T> items, IEqualityComparer<T> comparer) => new(items, comparer);
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    /// <remarks>An omitted or null comparer inherits an IValueSequence source's comparer, otherwise uses EqualityComparer&lt;T&gt;.Default. Pass the default comparer explicitly to reset the policy.</remarks>
    /// <exception cref="InvalidOperationException">The input is an uninitialized <see cref="ImmutableArray{T}"/>.</exception>
    public ValueArray(IEnumerable<T> items, IEqualityComparer<T>? comparer = null)
        : this(ImmutableArray.CreateRange(items), comparer ?? (items as IValueSequence<T>)?.ElementComparer ?? EqualityComparer<T>.Default) { }
    /// <summary>Takes ownership of an array without copying its elements and replaces the source variable with an empty array.</summary>
    /// <param name="source">The exclusively owned array to transfer. The variable is empty after a successful transfer.</param>
    /// <param name="comparer">The element equality policy, or null to use the default policy.</param>
    /// <returns>A value array that owns the transferred storage.</returns>
    /// <remarks>
    /// This operation takes O(1) time and additional storage. The caller must stop using every other alias,
    /// span, or memory view that can modify the transferred array, and must not return it to a pool.
    /// Changing it after transfer violates snapshot immutability and can invalidate cached hash codes.
    /// Resetting one source variable does not establish exclusive ownership; the compiler and analyzer do not verify it.
    /// Element objects are not deep-cloned.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    public static ValueArray<T> UnsafeMoveFrom(ref T[] source, IEqualityComparer<T>? comparer = null)
    {
        Guard.NotNull(source, nameof(source));
        var snapshot = new ValueArray<T>(ImmutableCollectionsMarshal.AsImmutableArray(source), comparer ?? EqualityComparer<T>.Default);
        source = Array.Empty<T>();
        return snapshot;
    }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueArray<T> Empty { get; } = new(ImmutableArray<T>.Empty, EqualityComparer<T>.Default);
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Length;
    /// <summary>Gets the element at the specified zero-based index.</summary>
    public T this[int index] => items[index];

    /// <summary>Returns a snapshot with the element appended.</summary>
    public ValueArray<T> Add(T item) => With(this.items.Add(item));
    IValueList<T> IValueList<T>.Add(T item) => Add(item);
    /// <summary>Returns a snapshot with the element inserted at the specified index.</summary>
    public ValueArray<T> Insert(int index, T item) => With(this.items.Insert(index, item));
    IValueList<T> IValueList<T>.Insert(int index, T item) => Insert(index, item);
    /// <summary>Returns a snapshot with the specified element replaced.</summary>
    public ValueArray<T> SetItem(int index, T item) => With(this.items.SetItem(index, item));
    IValueList<T> IValueList<T>.SetItem(int index, T item) => SetItem(index, item);
    /// <summary>Returns a snapshot with the entry at the specified zero-based index removed.</summary>
    public ValueArray<T> RemoveAt(int index) => With(this.items.RemoveAt(index));
    IValueList<T> IValueList<T>.RemoveAt(int index) => RemoveAt(index);
    private ValueArray<T> With(ImmutableArray<T> next) => items == next ? this : new(next, ElementComparer);
    /// <summary>Returns a snapshot with the supplied elements appended in enumeration order.</summary>
    public ValueArray<T> AddRange(IEnumerable<T> values) => With(items.AddRange(values));
    /// <summary>Returns a snapshot with the supplied elements inserted at the specified index in enumeration order.</summary>
    public ValueArray<T> InsertRange(int index, IEnumerable<T> values) => With(items.InsertRange(index, values));
    /// <summary>Returns a snapshot with the specified contiguous range removed.</summary>
    public ValueArray<T> RemoveRange(int index, int count) => With(items.RemoveRange(index, count));
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueArray<T> Clear() => ReferenceEquals(ElementComparer, EqualityComparer<T>.Default) ? Empty : With(ImmutableArray<T>.Empty);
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
    public bool Equals(ValueArray<T>? other) => Equals((IValueList<T>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueList<T>? other)
    {
        if (other is not ValueArray<T> array) return ValueEquality.OrderedEquals(this, other);
        if (!ReferenceEquals(ElementComparer, array.ElementComparer)) return false;
        if (items == array.items) return true;
#if NET10_0_OR_GREATER
        // The comparer overload preserves arbitrary T/custom equality while
        // allowing the runtime's default-comparer vectorized span comparison.
        return items.AsSpan().SequenceEqual(array.items.AsSpan(), ElementComparer);
#else
        if (Count != array.Count) return false;
        var comparer = ElementComparer;
        // Expose the default value-type comparison to the JIT on the portable target,
        // where the comparer overload of span SequenceEqual is unavailable.
        if (typeof(T).IsValueType && ReferenceEquals(comparer, EqualityComparer<T>.Default))
        {
            for (int i = 0; i < Count; i++)
                if (!EqualityComparer<T>.Default.Equals(items[i], array.items[i])) return false;
            return true;
        }
        for (int i = 0; i < Count; i++) if (!comparer.Equals(items[i], array.items[i])) return false;
        return true;
#endif
    }
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueList<T> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ComputeHash());

    private int ComputeHash()
    {
        // Keep ValueEquality.OrderedHash semantics without boxing the enumerator.
        var comparer = ElementComparer;
        var builder = ValueEquality.StartOrderedHash(Count, comparer);
        foreach (var item in items)
            builder.Add(item is null ? 0 : comparer.GetHashCode(item));
        return builder.ToHashCode();
    }
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueArray<T>? left, ValueArray<T>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueArray<T>? left, ValueArray<T>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public ImmutableArray<T>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
}
