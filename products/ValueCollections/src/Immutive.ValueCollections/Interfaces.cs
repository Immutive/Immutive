using System.Collections.Immutable;

namespace Immutive.ValueCollections;

/// <summary>
/// Marker for an immutable collection with content-based equality. Structural sharing is optional.
/// Elements and keys must have stable equality and hash codes.
/// </summary>
public interface IValueCollection<T> : IReadOnlyCollection<T>;

/// <summary>Ordered value collections expose their element equality policy. Semantic domains remain distinct.</summary>
public interface IValueSequence<T> : IValueCollection<T>
{
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<T> ElementComparer { get; }
}

/// <summary>An immutable list with ordered value equality across list and array implementations.</summary>
/// <remarks>
/// Standard list operations accepting an equality comparer use <see cref="EqualityComparer{T}.Default"/>
/// when that argument is null. The snapshot's <see cref="IValueSequence{T}.ElementComparer"/> is retained by updates.
/// </remarks>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueList))]
public interface IValueList<T> : IValueSequence<T>, IImmutableList<T>, IEquatable<IValueList<T>?>
{
    /// <summary>Returns a snapshot with the element appended.</summary>
    new IValueList<T> Add(T item);
    /// <summary>Returns a snapshot with the supplied elements appended in enumeration order.</summary>
    new IValueList<T> AddRange(IEnumerable<T> items);
    /// <summary>Returns a snapshot with the element inserted at the specified index.</summary>
    new IValueList<T> Insert(int index, T item);
    /// <summary>Returns a snapshot with the supplied elements inserted at the specified index.</summary>
    new IValueList<T> InsertRange(int index, IEnumerable<T> items);
    /// <summary>Returns a snapshot with the first matching element removed; null uses the default equality comparer.</summary>
    new IValueList<T> Remove(T value, IEqualityComparer<T>? equalityComparer);
    /// <summary>Returns a snapshot with every element matching the predicate removed.</summary>
    new IValueList<T> RemoveAll(Predicate<T> match);
    /// <summary>Removes the first matching occurrence for each supplied element; null uses the default equality comparer.</summary>
    new IValueList<T> RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer);
    /// <summary>Returns a snapshot with the specified contiguous range removed.</summary>
    new IValueList<T> RemoveRange(int index, int count);
    /// <summary>Returns a snapshot without the element at the specified index.</summary>
    new IValueList<T> RemoveAt(int index);
    /// <summary>Returns a snapshot with the element at the specified index replaced.</summary>
    new IValueList<T> SetItem(int index, T item);
    /// <summary>Replaces the first matching element or throws if absent; null uses the default equality comparer.</summary>
    new IValueList<T> Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer);
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    new IValueList<T> Clear();
}

/// <summary>An immutable stack with value equality in top-to-bottom order.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueStack))]
public interface IValueStack<T> : IValueSequence<T>, IImmutableStack<T>, IEquatable<IValueStack<T>?>
{
    /// <summary>Gets whether the collection is empty.</summary>
    new bool IsEmpty { get; }
    /// <summary>Returns the next element without removing it; throws when empty.</summary>
    new T Peek();
    /// <summary>Returns a stack with the element on top.</summary>
    new IValueStack<T> Push(T item);
    /// <summary>Returns the shared tail; throws if empty.</summary>
    new IValueStack<T> Pop();
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    new IValueStack<T> Clear();
}

/// <summary>An immutable queue with value equality in dequeue order.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueQueue))]
public interface IValueQueue<T> : IValueSequence<T>, IImmutableQueue<T>, IEquatable<IValueQueue<T>?>
{
    /// <summary>Gets whether the collection is empty.</summary>
    new bool IsEmpty { get; }
    /// <summary>Returns the next element without removing it; throws when empty.</summary>
    new T Peek();
    /// <summary>Returns a queue with the element appended after existing elements.</summary>
    new IValueQueue<T> Enqueue(T item);
    /// <summary>Returns a queue with the next element removed; throws if empty.</summary>
    new IValueQueue<T> Dequeue();
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    new IValueQueue<T> Clear();
}

/// <summary>An immutable set with unordered value equality within the same element comparer identity.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueSet))]
public interface IValueSet<T> : IValueCollection<T>, IImmutableSet<T>, IEquatable<IValueSet<T>?>
#if NET5_0_OR_GREATER
    , IReadOnlySet<T>
#endif
{
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<T> ElementComparer { get; }
    /// <summary>Tests membership using the set's element equality policy.</summary>
    new bool Contains(T item);
    /// <summary>Tests whether all elements belong to the supplied collection.</summary>
    new bool IsSubsetOf(IEnumerable<T> other);
    /// <summary>Tests whether every supplied element belongs to this set.</summary>
    new bool IsSupersetOf(IEnumerable<T> other);
    /// <summary>Tests whether this set is a strict subset of the supplied elements.</summary>
    new bool IsProperSubsetOf(IEnumerable<T> other);
    /// <summary>Tests whether this set is a strict superset of the supplied elements.</summary>
    /// <remarks>Equivalent input values count once under this set's ElementComparer.</remarks>
    new bool IsProperSupersetOf(IEnumerable<T> other);
    /// <summary>Tests whether this set shares any element with the supplied collection.</summary>
    new bool Overlaps(IEnumerable<T> other);
    /// <summary>Tests equality of set contents under this set's element comparer.</summary>
    new bool SetEquals(IEnumerable<T> other);
    /// <summary>Returns a snapshot containing the added element.</summary>
    new IValueSet<T> Add(T item);
    /// <summary>Returns a snapshot without the specified item if present.</summary>
    new IValueSet<T> Remove(T item);
    /// <summary>Returns the union with the supplied elements.</summary>
    new IValueSet<T> Union(IEnumerable<T> items);
    /// <summary>Returns the intersection with the supplied elements.</summary>
    new IValueSet<T> Intersect(IEnumerable<T> items);
    /// <summary>Returns the set difference excluding supplied elements.</summary>
    new IValueSet<T> Except(IEnumerable<T> items);
    /// <summary>Returns the elements in exactly one of the two sets.</summary>
    new IValueSet<T> SymmetricExcept(IEnumerable<T> items);
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    new IValueSet<T> Clear();
}

/// <summary>An immutable set that enumerates in ascending order under its ordering comparer.</summary>
/// <remarks>
/// Ordering must be total and stable, and comparison must be zero exactly when the element equality policy considers two values equal.
/// Value equality remains the unordered <see cref="IValueSet{T}"/> contract; ordering comparer identity does not participate.
/// Updates retain both comparison policies and return sorted sets.
/// </remarks>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueSortedSet))]
public interface IValueSortedSet<T> : IValueSet<T>
{
    /// <summary>Gets the stable ordering policy used for ascending enumeration; comparison zero must agree with element equality.</summary>
    IComparer<T> OrderingComparer { get; }
    /// <summary>Returns a sorted snapshot containing the added element.</summary>
    new IValueSortedSet<T> Add(T item);
    /// <summary>Returns a sorted snapshot without the specified item if present.</summary>
    new IValueSortedSet<T> Remove(T item);
    /// <summary>Returns the sorted union with the supplied elements.</summary>
    new IValueSortedSet<T> Union(IEnumerable<T> items);
    /// <summary>Returns the sorted intersection with the supplied elements.</summary>
    new IValueSortedSet<T> Intersect(IEnumerable<T> items);
    /// <summary>Returns the sorted set difference excluding supplied elements.</summary>
    new IValueSortedSet<T> Except(IEnumerable<T> items);
    /// <summary>Returns the sorted elements in exactly one of the two sets.</summary>
    new IValueSortedSet<T> SymmetricExcept(IEnumerable<T> items);
    /// <summary>Returns an empty sorted snapshot retaining both comparison policies.</summary>
    new IValueSortedSet<T> Clear();
}

/// <summary>An immutable dictionary with unordered value equality within the same key and value comparer identities.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueDictionary))]
public interface IValueDictionary<TKey, TValue> : IValueCollection<KeyValuePair<TKey, TValue>>,
    IImmutableDictionary<TKey, TValue>, IEquatable<IValueDictionary<TKey, TValue>?> where TKey : notnull
{
    /// <summary>Attempts to retrieve the associated value; returns false and the default value if absent.</summary>
    new bool TryGetValue(TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value);
    /// <summary>Gets the key equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<TKey> KeyComparer { get; }
    /// <summary>Gets the value equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<TValue> ValueComparer { get; }
    /// <summary>Returns a map with the association added; conflicting values throw.</summary>
    new IValueDictionary<TKey, TValue> Add(TKey key, TValue value);
    /// <summary>Returns a map with the supplied associations added; conflicting values throw.</summary>
    new IValueDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs);
    /// <summary>Returns a map with the specified association added or replaced.</summary>
    new IValueDictionary<TKey, TValue> SetItem(TKey key, TValue value);
    /// <summary>Returns a map with the supplied associations added or replaced.</summary>
    new IValueDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items);
    /// <summary>Returns a map without the specified key if present.</summary>
    new IValueDictionary<TKey, TValue> Remove(TKey key);
    /// <summary>Returns a map without the supplied keys.</summary>
    new IValueDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys);
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    new IValueDictionary<TKey, TValue> Clear();
}

/// <summary>An immutable dictionary that enumerates associations in ascending key order under its ordering comparer.</summary>
/// <remarks>
/// Ordering must be total and stable, and comparison must be zero exactly when the key equality policy considers two keys equal.
/// Value equality remains the unordered <see cref="IValueDictionary{TKey, TValue}"/> contract; ordering comparer identity does not participate.
/// Updates retain all comparison policies and return sorted dictionaries. Keys and values follow the same association order.
/// </remarks>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueSortedDictionary))]
public interface IValueSortedDictionary<TKey, TValue> : IValueDictionary<TKey, TValue> where TKey : notnull
{
    /// <summary>Gets the stable ordering policy used for ascending key enumeration; comparison zero must agree with key equality.</summary>
    IComparer<TKey> OrderingComparer { get; }
    /// <summary>Returns a sorted map with the association added; conflicting values throw.</summary>
    new IValueSortedDictionary<TKey, TValue> Add(TKey key, TValue value);
    /// <summary>Returns a sorted map with the supplied associations added; conflicting values throw.</summary>
    new IValueSortedDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs);
    /// <summary>Returns a sorted map with the specified association added or replaced.</summary>
    new IValueSortedDictionary<TKey, TValue> SetItem(TKey key, TValue value);
    /// <summary>Returns a sorted map with the supplied associations added or replaced.</summary>
    new IValueSortedDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items);
    /// <summary>Returns a sorted map without the specified key if present.</summary>
    new IValueSortedDictionary<TKey, TValue> Remove(TKey key);
    /// <summary>Returns a sorted map without the supplied keys.</summary>
    new IValueSortedDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys);
    /// <summary>Returns an empty sorted snapshot retaining all comparison policies.</summary>
    new IValueSortedDictionary<TKey, TValue> Clear();
}

/// <summary>Insertion order is part of the value. Distinct from unordered dictionaries.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueOrderedDictionary))]
public interface IValueOrderedDictionary<TKey, TValue> : IValueCollection<KeyValuePair<TKey, TValue>>,
    IImmutableDictionary<TKey, TValue>, IEquatable<IValueOrderedDictionary<TKey, TValue>?> where TKey : notnull
{
    /// <summary>Attempts to retrieve the associated value; returns false and the default value if absent.</summary>
    new bool TryGetValue(TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value);
    /// <summary>Gets the key equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<TKey> KeyComparer { get; }
    /// <summary>Gets the value equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<TValue> ValueComparer { get; }
    /// <summary>Gets the key/value pair at the specified zero-based position.</summary>
    KeyValuePair<TKey, TValue> GetAt(int index);
    /// <summary>Returns a map with the association added; conflicting values throw.</summary>
    new IValueOrderedDictionary<TKey, TValue> Add(TKey key, TValue value);
    /// <summary>Adds associations in input order; new keys append and conflicting values throw.</summary>
    new IValueOrderedDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs);
    /// <summary>Returns a snapshot with the entry inserted at the specified index.</summary>
    IValueOrderedDictionary<TKey, TValue> Insert(int index, TKey key, TValue value);
    /// <summary>Replaces an association at its existing position, or appends a new key.</summary>
    new IValueOrderedDictionary<TKey, TValue> SetItem(TKey key, TValue value);
    /// <summary>Applies associations in input order, retaining existing positions and appending new keys.</summary>
    new IValueOrderedDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items);
    /// <summary>Removes a key if present without reordering remaining entries.</summary>
    new IValueOrderedDictionary<TKey, TValue> Remove(TKey key);
    /// <summary>Removes supplied keys without reordering remaining entries; missing keys are ignored.</summary>
    new IValueOrderedDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys);
    /// <summary>Returns a snapshot without the entry at the specified index.</summary>
    IValueOrderedDictionary<TKey, TValue> RemoveAt(int index);
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    new IValueOrderedDictionary<TKey, TValue> Clear();
}
