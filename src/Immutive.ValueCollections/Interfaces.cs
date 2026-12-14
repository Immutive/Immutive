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
    IEqualityComparer<T> ElementComparer => EqualityComparer<T>.Default;
}

/// <summary>An immutable list with ordered value equality across list and array implementations.</summary>
/// <remarks>
/// Standard list operations accepting an equality comparer use <see cref="EqualityComparer{T}.Default"/>
/// when that argument is null. The snapshot's <see cref="IValueSequence{T}.ElementComparer"/> is retained by updates.
/// </remarks>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueList))]
public interface IValueList<T> : IValueSequence<T>, IImmutableList<T>, IEquatable<IValueList<T>>
{
    /// <summary>Returns a snapshot with the element appended.</summary>
    new IValueList<T> Add(T item);
    /// <summary>Returns a snapshot with the supplied elements appended in enumeration order.</summary>
    new IValueList<T> AddRange(IEnumerable<T> items) => ValueCollectionExtensions.AddRange(this, items);
    /// <summary>Returns a snapshot with the element inserted at the specified index.</summary>
    new IValueList<T> Insert(int index, T item);
    /// <summary>Returns a snapshot with the supplied elements inserted at the specified index.</summary>
    new IValueList<T> InsertRange(int index, IEnumerable<T> items) => ValueCollectionExtensions.InsertRange(this, index, items);
    /// <summary>Returns a snapshot with the first matching element removed; null uses the default equality comparer.</summary>
    new IValueList<T> Remove(T value, IEqualityComparer<T>? equalityComparer)
        => ImmutableListOperations.Remove(this, value, equalityComparer);
    /// <summary>Returns a snapshot with every element matching the predicate removed.</summary>
    new IValueList<T> RemoveAll(Predicate<T> match) => ImmutableListOperations.RemoveAll(this, match);
    /// <summary>Removes the first matching occurrence for each supplied element; null uses the default equality comparer.</summary>
    new IValueList<T> RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer)
        => ImmutableListOperations.RemoveRange(this, items, equalityComparer);
    /// <summary>Returns a snapshot with the specified contiguous range removed.</summary>
    new IValueList<T> RemoveRange(int index, int count) => ValueCollectionExtensions.RemoveRange(this, index, count);
    /// <summary>Returns a snapshot without the element at the specified index.</summary>
    new IValueList<T> RemoveAt(int index);
    /// <summary>Returns a snapshot with the element at the specified index replaced.</summary>
    new IValueList<T> SetItem(int index, T item);
    /// <summary>Replaces the first matching element or throws if absent; null uses the default equality comparer.</summary>
    new IValueList<T> Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer)
        => ImmutableListOperations.Replace(this, oldValue, newValue, equalityComparer);
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    new IValueList<T> Clear();

    int IImmutableList<T>.IndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer)
        => ImmutableListOperations.IndexOf(this, item, index, count, equalityComparer);
    int IImmutableList<T>.LastIndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer)
        => ImmutableListOperations.LastIndexOf(this, item, index, count, equalityComparer);
    IImmutableList<T> IImmutableList<T>.Add(T value) => Add(value);
    IImmutableList<T> IImmutableList<T>.AddRange(IEnumerable<T> items) => AddRange(items);
    IImmutableList<T> IImmutableList<T>.Insert(int index, T element) => Insert(index, element);
    IImmutableList<T> IImmutableList<T>.InsertRange(int index, IEnumerable<T> items) => InsertRange(index, items);
    IImmutableList<T> IImmutableList<T>.Remove(T value, IEqualityComparer<T>? equalityComparer) => Remove(value, equalityComparer);
    IImmutableList<T> IImmutableList<T>.RemoveAll(Predicate<T> match) => RemoveAll(match);
    IImmutableList<T> IImmutableList<T>.RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer) => RemoveRange(items, equalityComparer);
    IImmutableList<T> IImmutableList<T>.RemoveRange(int index, int count) => RemoveRange(index, count);
    IImmutableList<T> IImmutableList<T>.RemoveAt(int index) => RemoveAt(index);
    IImmutableList<T> IImmutableList<T>.SetItem(int index, T value) => SetItem(index, value);
    IImmutableList<T> IImmutableList<T>.Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer) => Replace(oldValue, newValue, equalityComparer);
    IImmutableList<T> IImmutableList<T>.Clear() => Clear();
}

/// <summary>An immutable stack with value equality in top-to-bottom order.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueStack))]
public interface IValueStack<T> : IValueSequence<T>, IImmutableStack<T>, IEquatable<IValueStack<T>>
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

    bool IImmutableStack<T>.IsEmpty => IsEmpty;
    T IImmutableStack<T>.Peek() => Peek();
    IImmutableStack<T> IImmutableStack<T>.Push(T value) => Push(value);
    IImmutableStack<T> IImmutableStack<T>.Pop() => Pop();
    IImmutableStack<T> IImmutableStack<T>.Clear() => Clear();
}

/// <summary>An immutable queue with value equality in dequeue order.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueQueue))]
public interface IValueQueue<T> : IValueSequence<T>, IImmutableQueue<T>, IEquatable<IValueQueue<T>>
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

    bool IImmutableQueue<T>.IsEmpty => IsEmpty;
    T IImmutableQueue<T>.Peek() => Peek();
    IImmutableQueue<T> IImmutableQueue<T>.Enqueue(T value) => Enqueue(value);
    IImmutableQueue<T> IImmutableQueue<T>.Dequeue() => Dequeue();
    IImmutableQueue<T> IImmutableQueue<T>.Clear() => Clear();
}

/// <summary>An immutable set with unordered value equality within the same element comparer identity.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueSet))]
public interface IValueSet<T> : IValueCollection<T>, IReadOnlySet<T>, IImmutableSet<T>, IEquatable<IValueSet<T>>
{
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<T> ElementComparer => EqualityComparer<T>.Default;
    /// <summary>Tests membership using the set's element equality policy.</summary>
    new bool Contains(T item) => ((IReadOnlySet<T>)this).Contains(item);
    /// <summary>Tests whether all elements belong to the supplied collection.</summary>
    new bool IsSubsetOf(IEnumerable<T> other) => ((IReadOnlySet<T>)this).IsSubsetOf(other);
    /// <summary>Tests whether every supplied element belongs to this set.</summary>
    new bool IsSupersetOf(IEnumerable<T> other) => ((IReadOnlySet<T>)this).IsSupersetOf(other);
    /// <summary>Tests whether this set is a strict subset of the supplied elements.</summary>
    new bool IsProperSubsetOf(IEnumerable<T> other) => ((IReadOnlySet<T>)this).IsProperSubsetOf(other);
    /// <summary>Tests whether this set is a strict superset of the supplied elements.</summary>
    new bool IsProperSupersetOf(IEnumerable<T> other) => ((IReadOnlySet<T>)this).IsProperSupersetOf(other);
    /// <summary>Tests whether this set shares any element with the supplied collection.</summary>
    new bool Overlaps(IEnumerable<T> other) => ((IReadOnlySet<T>)this).Overlaps(other);
    /// <summary>Tests equality of set contents under this set's element comparer.</summary>
    new bool SetEquals(IEnumerable<T> other) => ((IReadOnlySet<T>)this).SetEquals(other);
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

    bool IImmutableSet<T>.TryGetValue(T equalValue, out T actualValue)
        => ImmutableLookupOperations.TryGetValue(this, equalValue, out actualValue);
    bool IImmutableSet<T>.Contains(T value) => Contains(value);
    bool IImmutableSet<T>.IsSubsetOf(IEnumerable<T> other) => IsSubsetOf(other);
    bool IImmutableSet<T>.IsSupersetOf(IEnumerable<T> other) => IsSupersetOf(other);
    bool IImmutableSet<T>.IsProperSubsetOf(IEnumerable<T> other) => IsProperSubsetOf(other);
    bool IImmutableSet<T>.IsProperSupersetOf(IEnumerable<T> other) => IsProperSupersetOf(other);
    bool IImmutableSet<T>.Overlaps(IEnumerable<T> other) => Overlaps(other);
    bool IImmutableSet<T>.SetEquals(IEnumerable<T> other) => SetEquals(other);
    IImmutableSet<T> IImmutableSet<T>.Add(T value) => Add(value);
    IImmutableSet<T> IImmutableSet<T>.Remove(T value) => Remove(value);
    IImmutableSet<T> IImmutableSet<T>.Union(IEnumerable<T> other) => Union(other);
    IImmutableSet<T> IImmutableSet<T>.Intersect(IEnumerable<T> other) => Intersect(other);
    IImmutableSet<T> IImmutableSet<T>.Except(IEnumerable<T> other) => Except(other);
    IImmutableSet<T> IImmutableSet<T>.SymmetricExcept(IEnumerable<T> other) => SymmetricExcept(other);
    IImmutableSet<T> IImmutableSet<T>.Clear() => Clear();
}

/// <summary>An immutable dictionary with unordered value equality within the same key and value comparer identities.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueDictionary))]
public interface IValueDictionary<TKey, TValue> : IValueCollection<KeyValuePair<TKey, TValue>>,
    IImmutableDictionary<TKey, TValue>, IEquatable<IValueDictionary<TKey, TValue>> where TKey : notnull
{
    /// <summary>Gets the key equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<TKey> KeyComparer => EqualityComparer<TKey>.Default;
    /// <summary>Gets the value equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<TValue> ValueComparer => EqualityComparer<TValue>.Default;
    /// <summary>Returns a map with the association added; conflicting values throw.</summary>
    new IValueDictionary<TKey, TValue> Add(TKey key, TValue value);
    /// <summary>Returns a map with the supplied associations added; conflicting values throw.</summary>
    new IValueDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs)
        => ValueCollectionExtensions.AddRange(this, pairs);
    /// <summary>Returns a map with the specified association added or replaced.</summary>
    new IValueDictionary<TKey, TValue> SetItem(TKey key, TValue value);
    /// <summary>Returns a map with the supplied associations added or replaced.</summary>
    new IValueDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items)
        => ValueCollectionExtensions.SetItems(this, items);
    /// <summary>Returns a map without the specified key if present.</summary>
    new IValueDictionary<TKey, TValue> Remove(TKey key);
    /// <summary>Returns a map without the supplied keys.</summary>
    new IValueDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys)
        => ValueCollectionExtensions.RemoveRange(this, keys);
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    new IValueDictionary<TKey, TValue> Clear();

    bool IImmutableDictionary<TKey, TValue>.Contains(KeyValuePair<TKey, TValue> pair)
        => TryGetValue(pair.Key, out var value) && ValueComparer.Equals(value, pair.Value);
    bool IImmutableDictionary<TKey, TValue>.TryGetKey(TKey equalKey, out TKey actualKey)
        => ImmutableLookupOperations.TryGetKey(this, equalKey, out actualKey);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => AddRange(pairs);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) => SetItems(items);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) => RemoveRange(keys);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Clear() => Clear();
}

/// <summary>Insertion order is part of the value. Distinct from unordered dictionaries.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateIValueOrderedDictionary))]
public interface IValueOrderedDictionary<TKey, TValue> : IValueCollection<KeyValuePair<TKey, TValue>>,
    IImmutableDictionary<TKey, TValue>, IEquatable<IValueOrderedDictionary<TKey, TValue>> where TKey : notnull
{
    /// <summary>Gets the key equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<TKey> KeyComparer => EqualityComparer<TKey>.Default;
    /// <summary>Gets the value equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<TValue> ValueComparer => EqualityComparer<TValue>.Default;
    /// <summary>Gets the key/value pair at the specified zero-based position.</summary>
    KeyValuePair<TKey, TValue> GetAt(int index);
    /// <summary>Returns a map with the association added; conflicting values throw.</summary>
    new IValueOrderedDictionary<TKey, TValue> Add(TKey key, TValue value);
    /// <summary>Adds associations in input order; new keys append and conflicting values throw.</summary>
    new IValueOrderedDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs)
        => ImmutableOrderedDictionaryOperations.AddRange(this, pairs);
    /// <summary>Returns a snapshot with the entry inserted at the specified index.</summary>
    IValueOrderedDictionary<TKey, TValue> Insert(int index, TKey key, TValue value);
    /// <summary>Replaces an association at its existing position, or appends a new key.</summary>
    new IValueOrderedDictionary<TKey, TValue> SetItem(TKey key, TValue value);
    /// <summary>Applies associations in input order, retaining existing positions and appending new keys.</summary>
    new IValueOrderedDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items)
        => ImmutableOrderedDictionaryOperations.SetItems(this, items);
    /// <summary>Removes a key if present without reordering remaining entries.</summary>
    new IValueOrderedDictionary<TKey, TValue> Remove(TKey key);
    /// <summary>Removes supplied keys without reordering remaining entries; missing keys are ignored.</summary>
    new IValueOrderedDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys)
        => ImmutableOrderedDictionaryOperations.RemoveRange(this, keys);
    /// <summary>Returns a snapshot without the entry at the specified index.</summary>
    IValueOrderedDictionary<TKey, TValue> RemoveAt(int index);
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    new IValueOrderedDictionary<TKey, TValue> Clear();

    bool IImmutableDictionary<TKey, TValue>.Contains(KeyValuePair<TKey, TValue> pair)
        => TryGetValue(pair.Key, out var value) && ValueComparer.Equals(value, pair.Value);
    bool IImmutableDictionary<TKey, TValue>.TryGetKey(TKey equalKey, out TKey actualKey)
        => ImmutableLookupOperations.TryGetKey(this, equalKey, out actualKey);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => AddRange(pairs);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) => SetItems(items);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) => RemoveRange(keys);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Clear() => Clear();
}
