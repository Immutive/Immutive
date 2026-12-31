using System.Collections.Immutable;
using System.Collections;

namespace Immutive.ValueCollections;

/// <summary>Storage choices for immutable snapshots.</summary>
public enum ValueListStorage
{
    /// <summary>Persistent tree list.</summary>
    Persistent,
    /// <summary>Contiguous immutable array.</summary>
    Array,
}
/// <summary>Storage choices for immutable snapshots.</summary>
public enum ValueSetStorage
{
    /// <summary>Persistent immutable hash tree.</summary>
    PersistentHash,
    /// <summary>Privately owned hash table.</summary>
    Hash,
    /// <summary>Persistent sorted tree.</summary>
    Sorted,
    /// <summary>Read-heavy frozen hash table.</summary>
    Frozen,
}
/// <summary>Storage choices for immutable snapshots.</summary>
public enum ValueDictionaryStorage
{
    /// <summary>Persistent immutable hash tree.</summary>
    PersistentHash,
    /// <summary>Privately owned hash table.</summary>
    Hash,
    /// <summary>Persistent sorted tree.</summary>
    Sorted,
    /// <summary>Compact sorted arrays.</summary>
    SortedArray,
    /// <summary>Read-heavy frozen hash table.</summary>
    Frozen,
}

/// <summary>Mutable, thread-confined bulk construction buffer. Build returns an immutable snapshot unaffected by later edits.</summary>
public sealed class ValueListBuilder<T> : IList<T>, IReadOnlyList<T>
{
    private readonly IList<T> items;
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValueListBuilder(ValueListStorage storage = ValueListStorage.Persistent, IEqualityComparer<T>? comparer = null) : this(Array.Empty<T>(), storage, comparer) { }
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    /// <remarks>An omitted or null comparer inherits an IValueSequence source's comparer, otherwise uses EqualityComparer&lt;T&gt;.Default.</remarks>
    public ValueListBuilder(IEnumerable<T> items, ValueListStorage storage = ValueListStorage.Persistent, IEqualityComparer<T>? comparer = null)
    {
        Guard.NotNull(items, nameof(items));
        Storage = storage;
        ElementComparer = comparer ?? (items as IValueSequence<T>)?.ElementComparer ?? EqualityComparer<T>.Default;
        this.items = storage switch
        {
            ValueListStorage.Persistent => items is ValueList<T> list ? list.CreateNativeBuilder() : items.ToImmutableList().ToBuilder(),
            ValueListStorage.Array => CreateArrayBuilder(items),
            _ => throw new ArgumentOutOfRangeException(nameof(storage))
        };
    }
    private static ImmutableArray<T>.Builder CreateArrayBuilder(IEnumerable<T> source)
    {
        if (source is ValueArray<T> array) return array.CreateNativeBuilder();
        var builder = ImmutableArray.CreateBuilder<T>(CollectionCompatibility.TryGetCount(source, out var count) ? count : 0);
        builder.AddRange(source);
        return builder;
    }
    /// <summary>Gets the snapshot storage representation.</summary>
    public ValueListStorage Storage { get; }
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Gets whether the buffer is read-only.</summary>
    public bool IsReadOnly => false;
    /// <summary>Gets or sets the indexed element or associated value.</summary>
    public T this[int index]
    {
        get { ValidateIndex(index); return items[index]; }
        set { ValidateIndex(index); items[index] = value; }
    }
    private void ValidateIndex(int index)
    {
        if ((uint)index >= (uint)items.Count) throw new ArgumentOutOfRangeException(nameof(index));
    }
    /// <summary>Adds the item to the mutable buffer.</summary>
    public void Add(T item) => items.Add(item);
    /// <summary>Adds the supplied elements or associations to the buffer.</summary>
    /// <remarks>Buffers the finite input before editing, allowing this builder and its lazy projections as input. Uses O(m) temporary storage for m input elements.</remarks>
    public void AddRange(IEnumerable<T> values)
    {
        Guard.NotNull(values, nameof(values));
        var buffered = values.ToArray();
        if (items is ImmutableArray<T>.Builder array) array.AddRange(buffered);
        else if (items is ImmutableList<T>.Builder builder) builder.AddRange(buffered);
    }
    /// <summary>Inserts the item at the specified zero-based index.</summary>
    public void Insert(int index, T item) => items.Insert(index, item);
    /// <summary>Inserts supplied elements at the specified index.</summary>
    /// <remarks>Buffers the finite input before editing, allowing this builder and its lazy projections as input. Uses O(m) temporary storage for m input elements.</remarks>
    public void InsertRange(int index, IEnumerable<T> values)
    {
        Guard.NotNull(values, nameof(values));
        Guard.NotNegative(index, nameof(index));
        Guard.NotGreaterThan(index, Count, nameof(index));
        var buffered = values.ToArray();
        if (items is ImmutableArray<T>.Builder array) array.InsertRange(index, buffered);
        else if (items is ImmutableList<T>.Builder builder) builder.InsertRange(index, buffered);
    }
    /// <summary>Removes the specified item, key or pair if present.</summary>
    public bool Remove(T item) { int index = IndexOf(item); if (index < 0) return false; items.RemoveAt(index); return true; }
    /// <summary>Removes the entry at the specified index.</summary>
    public void RemoveAt(int index) => items.RemoveAt(index);
    /// <summary>Removes the specified index range or keys.</summary>
    public void RemoveRange(int index, int count)
    {
        if (items is ImmutableArray<T>.Builder array)
        {
            Guard.NotNegative(index, nameof(index));
            Guard.NotNegative(count, nameof(count));
            if (index > Count - count) throw new ArgumentException("The range exceeds the collection.");
            int before = array.Count;
            array.RemoveRange(index, count);
            ClearRemovedArrayItems(array, before);
        }
        else if (items is ImmutableList<T>.Builder builder) builder.RemoveRange(index, count);
    }
    /// <summary>Removes elements matching the predicate and returns the number removed.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="predicate"/> is null.</exception>
    public int RemoveAll(Predicate<T> predicate)
    {
        Guard.NotNull(predicate, nameof(predicate));
        if (items is ImmutableArray<T>.Builder array)
        {
            int before = array.Count;
            int write = 0;
            for (int read = 0; read < before; read++)
            {
                T value = array[read];
                if (!predicate(value))
                {
                    if (write != read) array[write] = value;
                    write++;
                }
            }
            array.Count = write;
            return before - write;
        }
        if (items is ImmutableList<T>.Builder builder) return builder.RemoveAll(predicate);
        throw new InvalidOperationException();
    }
    private static void ClearRemovedArrayItems(ImmutableArray<T>.Builder array, int previousCount)
    {
        int count = array.Count;
        // The native range-removal path can leave references in unused slots.
        // Restore the old count and shrink through Count, which clears that tail.
        array.Count = previousCount;
        array.Count = count;
    }
    /// <summary>Returns the index of the first equivalent item, or -1 if absent.</summary>
    public int IndexOf(T item)
    {
        int index = 0;
        foreach (var value in items) { if (ElementComparer.Equals(value, item)) return index; index++; }
        return -1;
    }
    /// <summary>Tests membership under the applicable equality policy.</summary>
    public bool Contains(T item) => IndexOf(item) >= 0;
    /// <summary>Copies contents into the destination array at the specified index.</summary>
    public void CopyTo(T[] array, int index)
    {
        Guard.NotNull(array, nameof(array));
        Guard.NotNegative(index, nameof(index));
        if (index > array.Length || Count > array.Length - index)
            throw new ArgumentException("The destination array is too small.", nameof(array));
        items.CopyTo(array, index);
    }
    /// <summary>Removes all contents without changing comparison policies.</summary>
    public void Clear() => items.Clear();
    /// <summary>Creates an immutable snapshot; later edits do not affect prior snapshots.</summary>
    public IValueList<T> Build() => Storage switch
    {
        ValueListStorage.Persistent => ValueList<T>.FromImmutable(((ImmutableList<T>.Builder)items).ToImmutable(), ElementComparer),
        ValueListStorage.Array => ValueArray<T>.FromImmutable(((ImmutableArray<T>.Builder)items).ToImmutable(), ElementComparer),
        _ => throw new ArgumentOutOfRangeException(nameof(Storage))
    };
    /// <summary>Returns an immutable snapshot and resets this builder to empty while retaining its storage and element comparer.</summary>
    /// <remarks>
    /// Array storage transfers its private buffer without copying when count equals capacity; otherwise it copies the live elements.
    /// Persistent storage uses Build followed by Clear. The builder can be reused immediately and later edits preserve all snapshots.
    /// Discard views and enumerators obtained before the move and obtain new ones from the reset builder.
    /// </remarks>
    public IValueList<T> MoveToImmutable()
    {
        if (items is ImmutableArray<T>.Builder array)
            return ValueArray<T>.FromImmutable(array.DrainToImmutable(), ElementComparer);
        var snapshot = Build();
        Clear();
        return snapshot;
    }
    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public ValueList<T> ToValueList() => items is ImmutableList<T>.Builder builder
        ? ValueList<T>.FromImmutable(builder.ToImmutable(), ElementComparer) : new(items, ElementComparer);
    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public ValueArray<T> ToValueArray() => items is ImmutableArray<T>.Builder array
        ? ValueArray<T>.FromImmutable(array.ToImmutable(), ElementComparer) : new(items, ElementComparer);
    /// <summary>Returns an enumerator over the current contents in representation order.</summary>
    public IEnumerator<T> GetEnumerator() => items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
}

/// <summary>Mutable thread-confined set builder with selectable storage and equality policy.</summary>
public sealed class ValueSetBuilder<T> : ISet<T>, IReadOnlyCollection<T>
#if NET5_0_OR_GREATER
    , IReadOnlySet<T>
#endif
{
    private ISet<T> items;
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValueSetBuilder(ValueSetStorage storage = ValueSetStorage.PersistentHash, IEqualityComparer<T>? comparer = null, IComparer<T>? orderingComparer = null) : this(Array.Empty<T>(), storage, comparer, orderingComparer) { }
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    /// <remarks>An omitted or null equality comparer inherits an IValueSet source's policy, otherwise uses the default. Sorted storage also inherits an IValueSortedSet source's ordering when omitted or null.</remarks>
    public ValueSetBuilder(IEnumerable<T> items, ValueSetStorage storage = ValueSetStorage.PersistentHash, IEqualityComparer<T>? comparer = null, IComparer<T>? orderingComparer = null)
    {
        Guard.NotNull(items, nameof(items));
        ElementComparer = comparer ?? (items as IValueSet<T>)?.ElementComparer ?? EqualityComparer<T>.Default;
        OrderingComparer = storage == ValueSetStorage.Sorted
            ? Sorting<T>.Resolve(orderingComparer ?? (items as IValueSortedSet<T>)?.OrderingComparer, ElementComparer)
            : orderingComparer is null ? null : throw new ArgumentException("Ordering requires sorted storage.", nameof(orderingComparer));
        Storage = storage;
        this.items = storage switch
        {
            ValueSetStorage.PersistentHash => items is ValueSet<T> set && ReferenceEquals(set.ElementComparer, ElementComparer) ? set.CreateNativeBuilder() : ImmutableHashSet.Create<T>(ElementComparer).Union(items).ToBuilder(),
            ValueSetStorage.Sorted => items is ValueSortedSet<T> sorted && ReferenceEquals(sorted.ElementComparer, ElementComparer) && ReferenceEquals(sorted.OrderingComparer, OrderingComparer) ? sorted.CreateNativeBuilder() : new ValueSortedSet<T>(items, OrderingComparer!, ElementComparer).CreateNativeBuilder(),
            ValueSetStorage.Hash or ValueSetStorage.Frozen => items is ValueHashSet<T> hash && ReferenceEquals(hash.ElementComparer, ElementComparer) ? hash.CreateNativeBuilder() : new HashSet<T>(items, ElementComparer),
            _ => throw new ArgumentOutOfRangeException(nameof(storage))
        };
    }
    /// <summary>Gets the snapshot storage representation.</summary>
    public ValueSetStorage Storage { get; }
    /// <summary>Gets the ordering policy, or null for a nonsorted builder; zero comparison must agree with equality.</summary>
    public IComparer<T>? OrderingComparer { get; }
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Gets whether the buffer is read-only.</summary>
    public bool IsReadOnly => false;
    /// <summary>Adds the item to the mutable buffer.</summary>
    public bool Add(T item)
    {
        if (items is ImmutableSortedSet<T>.Builder sorted
            && !Sorting<T>.HasKnownSemantics(sorted.KeyComparer, ElementComparer)
            && sorted.TryGetValue(item, out var actual))
            Sorting<T>.RequireSame(item, actual, ElementComparer);
        return items.Add(item);
    }
    void ICollection<T>.Add(T item) => Add(item);
    /// <summary>Removes the specified item, key or pair if present.</summary>
    public bool Remove(T item) => Contains(item) && items.Remove(item);
    /// <summary>Removes elements matching the predicate and returns the number removed.</summary>
    public int RemoveWhere(Predicate<T> predicate)
    {
        Guard.NotNull(predicate, nameof(predicate));
        if (items is HashSet<T> set) return set.RemoveWhere(predicate);
        var removed = items.Where(item => predicate(item)).ToArray();
        foreach (var item in removed) items.Remove(item);
        return removed.Length;
    }
    /// <summary>Removes all contents without changing comparison policies.</summary>
    public void Clear() => items.Clear();
    /// <summary>Tests membership under the applicable equality policy.</summary>
    public bool Contains(T item) => items is ImmutableSortedSet<T>.Builder sorted
        ? sorted.TryGetValue(item, out var actual) && ElementComparer.Equals(item, actual)
        : items.Contains(item);
    /// <summary>Copies contents into the destination array at the specified index.</summary>
    public void CopyTo(T[] array, int index) => items.CopyTo(array, index);
    private ISet<T> EqualitySet() => items is ImmutableSortedSet<T>.Builder ? new HashSet<T>(items, ElementComparer) : items;
    /// <summary>Tests strict subset membership under this set's equality policy.</summary>
    public bool IsProperSubsetOf(IEnumerable<T> other) => EqualitySet().IsProperSubsetOf(other);
    /// <summary>Tests strict superset membership under this set's equality policy.</summary>
    /// <remarks>Equivalent input values count once. PersistentHash storage uses O(r) temporary storage for r distinct input elements consumed.</remarks>
    public bool IsProperSupersetOf(IEnumerable<T> other)
    {
        Guard.NotNull(other, nameof(other));
        return items is ImmutableHashSet<T>.Builder hash
            ? hash.IsProperSupersetOf(other.Distinct(ElementComparer))
            : EqualitySet().IsProperSupersetOf(other);
    }
    /// <summary>Tests whether every element of this set occurs in the supplied set.</summary>
    public bool IsSubsetOf(IEnumerable<T> other) => EqualitySet().IsSubsetOf(other);
    /// <summary>Tests whether every supplied element occurs in this set.</summary>
    public bool IsSupersetOf(IEnumerable<T> other) => EqualitySet().IsSupersetOf(other);
    /// <summary>Tests whether the sets share an equivalent element.</summary>
    public bool Overlaps(IEnumerable<T> other) => EqualitySet().Overlaps(other);
    /// <summary>Tests whether the sets contain equivalent elements under the applicable equality policy.</summary>
    public bool SetEquals(IEnumerable<T> other) => EqualitySet().SetEquals(other);
    /// <summary>Adds all supplied elements to this mutable set.</summary>
    /// <remarks>Buffers the finite input before editing, allowing self-input and lazy projections with O(m) temporary storage.</remarks>
    public void UnionWith(IEnumerable<T> other)
    {
        Guard.NotNull(other, nameof(other));
        var buffered = other.ToArray();
        if (items is ImmutableSortedSet<T>.Builder) { foreach (var item in buffered) Add(item); }
        else items.UnionWith(buffered);
    }
    /// <summary>Keeps only common elements in this mutable set.</summary>
    /// <remarks>Buffers the finite input before editing, allowing self-input and lazy projections with O(m) temporary storage in addition to the intersection's working storage.</remarks>
    public void IntersectWith(IEnumerable<T> other)
    {
        Guard.NotNull(other, nameof(other));
        var buffered = other.ToArray();
        if (items is ImmutableSortedSet<T>.Builder)
        {
            var keep = new HashSet<T>(buffered, ElementComparer);
            foreach (var item in items.ToArray()) if (!keep.Contains(item)) Remove(item);
        }
        else items.IntersectWith(buffered);
    }
    /// <summary>Removes supplied elements from this mutable set.</summary>
    /// <remarks>Buffers the finite input before editing, allowing self-input and lazy projections with O(m) temporary storage.</remarks>
    public void ExceptWith(IEnumerable<T> other)
    {
        Guard.NotNull(other, nameof(other));
        var buffered = other.ToArray();
        if (items is ImmutableSortedSet<T>.Builder) { foreach (var item in buffered) Remove(item); }
        else items.ExceptWith(buffered);
    }
    /// <summary>Updates this mutable set to contain elements in exactly one of the two sets.</summary>
    /// <remarks>Buffers the finite input before editing, allowing self-input and lazy projections with O(m) temporary storage in addition to the difference's working storage.</remarks>
    public void SymmetricExceptWith(IEnumerable<T> other)
    {
        Guard.NotNull(other, nameof(other));
        var buffered = other.ToArray();
        if (items is ImmutableSortedSet<T>.Builder)
        {
            foreach (var item in new HashSet<T>(buffered, ElementComparer)) if (!Remove(item)) Add(item);
        }
        else items.SymmetricExceptWith(buffered);
    }
    /// <summary>Creates an immutable snapshot; later edits do not affect prior snapshots.</summary>
    public IValueSet<T> Build() => Storage switch
    {
        ValueSetStorage.PersistentHash => ValueSet<T>.FromImmutable(((ImmutableHashSet<T>.Builder)items).ToImmutable()),
        ValueSetStorage.Hash => new ValueHashSet<T>(items, ElementComparer),
        ValueSetStorage.Sorted => ValueSortedSet<T>.FromImmutable(((ImmutableSortedSet<T>.Builder)items).ToImmutable(), ElementComparer),
        ValueSetStorage.Frozen => new ValueFrozenSet<T>(items, ElementComparer),
        _ => throw new ArgumentOutOfRangeException(nameof(Storage))
    };
    /// <summary>Returns an immutable snapshot and resets this builder to empty while retaining its storage and comparison policies.</summary>
    /// <remarks>
    /// Hash storage transfers its private table in O(1) time without copying entries. Other storage uses Build followed by Clear.
    /// This builder can be reused immediately; later edits do not affect returned or previously built snapshots.
    /// Discard views and enumerators obtained before the move and obtain new ones from the reset builder.
    /// </remarks>
    public IValueSet<T> MoveToImmutable()
    {
        if (Storage == ValueSetStorage.Hash)
        {
            var source = (HashSet<T>)items;
            var snapshot = ValueHashSet<T>.UnsafeMoveFrom(ref source);
            items = source;
            return snapshot;
        }
        var result = Build();
        Clear();
        return result;
    }
    /// <summary>Returns an enumerator over the current contents in representation order.</summary>
    public IEnumerator<T> GetEnumerator() => items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
}

/// <summary>Mutable thread-confined dictionary builder with selectable storage and key/value policies.</summary>
public sealed class ValueDictionaryBuilder<TKey, TValue> : IReadOnlyDictionary<TKey, TValue> where TKey : notnull
{
    private IDictionary<TKey, TValue> items;
    private readonly bool knownKeys;
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValueDictionaryBuilder(ValueDictionaryStorage storage = ValueDictionaryStorage.PersistentHash, IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null, IComparer<TKey>? orderingComparer = null)
        : this(Array.Empty<KeyValuePair<TKey, TValue>>(), storage, keyComparer, valueComparer, orderingComparer) { }
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    /// <remarks>Omitted or null equality comparers inherit an IValueDictionary source's policies, otherwise use their defaults. Sorted storage also inherits an IValueSortedDictionary source's ordering when omitted or null.</remarks>
    public ValueDictionaryBuilder(IEnumerable<KeyValuePair<TKey, TValue>> items, ValueDictionaryStorage storage = ValueDictionaryStorage.PersistentHash, IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null, IComparer<TKey>? orderingComparer = null)
    {
        Guard.NotNull(items, nameof(items));
        KeyComparer = keyComparer ?? (items as IValueDictionary<TKey,TValue>)?.KeyComparer ?? EqualityComparer<TKey>.Default;
        ValueComparer = valueComparer ?? (items as IValueDictionary<TKey,TValue>)?.ValueComparer ?? EqualityComparer<TValue>.Default;
        OrderingComparer = storage is ValueDictionaryStorage.Sorted or ValueDictionaryStorage.SortedArray
            ? Sorting<TKey>.Resolve(orderingComparer ?? (items as IValueSortedDictionary<TKey,TValue>)?.OrderingComparer, KeyComparer)
            : orderingComparer is null ? null : throw new ArgumentException("Ordering requires sorted storage.", nameof(orderingComparer));
        Storage = storage;
        knownKeys = OrderingComparer is null
            ? Sorting<TKey>.HasKnownEquality(KeyComparer)
            : Sorting<TKey>.HasKnownSemantics(OrderingComparer, KeyComparer);
        if (storage == ValueDictionaryStorage.PersistentHash)
        {
            if (items is ValueDictionary<TKey, TValue> map && ReferenceEquals(map.KeyComparer, KeyComparer) && ReferenceEquals(map.ValueComparer, ValueComparer))
                this.items = map.CreateNativeBuilder();
            else
            {
                this.items = ImmutableDictionary.CreateBuilder<TKey, TValue>(KeyComparer, ValueComparer);
                AddRange(items);
            }
        }
        else if (storage is ValueDictionaryStorage.Sorted or ValueDictionaryStorage.SortedArray)
        {
            if (items is ValueSortedDictionary<TKey, TValue> sorted && ReferenceEquals(sorted.KeyComparer, KeyComparer) && ReferenceEquals(sorted.ValueComparer, ValueComparer) && ReferenceEquals(sorted.OrderingComparer, OrderingComparer))
                this.items = sorted.CreateNativeBuilder();
            else
            {
                this.items = ImmutableSortedDictionary.CreateBuilder<TKey, TValue>(OrderingComparer!, ValueComparer);
                AddRange(items);
            }
        }
        else
        {
            if (!Enum.IsDefined(typeof(ValueDictionaryStorage), storage)) throw new ArgumentOutOfRangeException(nameof(storage));
            if (items is ValueHashDictionary<TKey, TValue> hash && ReferenceEquals(hash.KeyComparer, KeyComparer) && ReferenceEquals(hash.ValueComparer, ValueComparer)) this.items = hash.CreateNativeBuilder();
            else
            {
                this.items = new Dictionary<TKey, TValue>(CollectionCompatibility.TryGetCount(items, out var count) ? count : 0, KeyComparer);
                AddRange(items);
            }
        }
    }
    /// <summary>Gets the snapshot storage representation.</summary>
    public ValueDictionaryStorage Storage { get; }
    /// <summary>Gets the ordering policy, or null for a nonsorted builder; zero comparison must agree with equality.</summary>
    public IComparer<TKey>? OrderingComparer { get; }
    /// <summary>Gets the key equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<TKey> KeyComparer { get; }
    /// <summary>Gets the value equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<TValue> ValueComparer { get; }
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Enumerates keys in representation order.</summary>
    public IEnumerable<TKey> Keys => items.Keys;
    /// <summary>Enumerates associated values in representation order.</summary>
    public IEnumerable<TValue> Values => items.Values;
    private void ValidateKey(TKey key)
    {
        if (!Sorting<TKey>.CanSkipKeyCheck(knownKeys, key) && items is ImmutableSortedDictionary<TKey, TValue>.Builder sorted
            && sorted.TryGetKey(key, out var actual))
            Sorting<TKey>.RequireSame(key, actual, KeyComparer);
    }
    /// <summary>Gets or sets the indexed element or associated value.</summary>
    public TValue this[TKey key]
    {
        get => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();
        set { ValidateKey(key); items[key] = value; }
    }
    /// <summary>Tests whether the key is present under the key equality policy.</summary>
    public bool ContainsKey(TKey key) => items is ImmutableSortedDictionary<TKey, TValue>.Builder sorted
        ? sorted.TryGetKey(key, out var actual) && KeyComparer.Equals(key, actual)
        : items.ContainsKey(key);
    /// <summary>Attempts to retrieve the associated value; returns false if the key is absent.</summary>
    public bool TryGetValue(TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value)
    {
        if (Sorting<TKey>.CanSkipKeyCheck(knownKeys, key) || ContainsKey(key)) return items.TryGetValue(key, out value);
        value = default; return false;
    }

#if NETSTANDARD2_0
    bool IReadOnlyDictionary<TKey, TValue>.TryGetValue(TKey key, out TValue value)
        => TryGetValue(key, out value!);
#endif

    /// <summary>Adds an association; a conflicting value for an existing key throws.</summary>
    public void Add(TKey key, TValue value)
    {
        ValidateKey(key);
        if (items.TryGetValue(key, out var existing))
        {
            if (!ValueComparer.Equals(existing, value))
                throw new ArgumentException("Conflicting values for the same key.", nameof(key));
        }
        else items.Add(key, value);
    }
    /// <summary>Adds the association if the key is absent; returns whether inserted.</summary>
    public bool TryAdd(TKey key, TValue value)
    {
        ValidateKey(key);
        if (items.ContainsKey(key)) return false;
        items.Add(key, value);
        return true;
    }
    /// <summary>Adds the supplied elements or associations to the buffer.</summary>
    /// <remarks>Buffers the finite input before editing, allowing this builder and its lazy projections as input. Uses O(m) temporary storage for m input pairs.</remarks>
    public void AddRange(IEnumerable<KeyValuePair<TKey, TValue>> values)
    { Guard.NotNull(values, nameof(values)); foreach (var (key, value) in values.ToArray()) Add(key, value); }
    /// <summary>Adds or replaces the supplied associations.</summary>
    /// <remarks>Buffers the finite input before editing, allowing this builder and its lazy projections as input. Uses O(m) temporary storage for m input pairs.</remarks>
    public void SetItems(IEnumerable<KeyValuePair<TKey, TValue>> values)
    { Guard.NotNull(values, nameof(values)); foreach (var (key, value) in values.ToArray()) this[key] = value; }
    /// <summary>Removes the specified item, key or pair if present.</summary>
    public bool Remove(TKey key) => ContainsKey(key) && items.Remove(key);
    /// <summary>Removes the specified index range or keys.</summary>
    public void RemoveRange(IEnumerable<TKey> keys)
    { Guard.NotNull(keys, nameof(keys)); foreach (var key in keys.ToArray()) Remove(key); }
    /// <summary>Removes all contents without changing comparison policies.</summary>
    public void Clear() => items.Clear();
    /// <summary>Creates an immutable snapshot; later edits do not affect prior snapshots.</summary>
    public IValueDictionary<TKey, TValue> Build() => Storage switch
    {
        ValueDictionaryStorage.PersistentHash => ValueDictionary<TKey, TValue>.FromImmutable(((ImmutableDictionary<TKey, TValue>.Builder)items).ToImmutable()),
        ValueDictionaryStorage.Hash => ValueHashDictionary<TKey, TValue>.Snapshot((Dictionary<TKey, TValue>)items, KeyComparer, ValueComparer),
        ValueDictionaryStorage.Sorted => ValueSortedDictionary<TKey, TValue>.FromImmutable(((ImmutableSortedDictionary<TKey, TValue>.Builder)items).ToImmutable(), KeyComparer),
        ValueDictionaryStorage.SortedArray => ValueSortedArrayDictionary<TKey, TValue>.Snapshot(
            (ImmutableSortedDictionary<TKey, TValue>.Builder)items, KeyComparer),
        ValueDictionaryStorage.Frozen => ValueFrozenDictionary<TKey, TValue>.Snapshot((Dictionary<TKey, TValue>)items, KeyComparer, ValueComparer),
        _ => throw new ArgumentOutOfRangeException(nameof(Storage))
    };
    // Only for a private builder cloned for AddRange/SetItems. With no growth
    // the copy is already compact. Keep Build when rehashing can call user code.
    internal IValueDictionary<TKey, TValue> FinishBatch(int originalCount)
        => Storage == ValueDictionaryStorage.Hash && knownKeys && originalCount > 0
            && Count == originalCount && ReferenceEquals(((Dictionary<TKey, TValue>)items).Comparer, KeyComparer)
            ? MoveToImmutable() : Build();

    /// <summary>Returns an immutable snapshot and resets this builder to empty while retaining its storage and comparison policies.</summary>
    /// <remarks>
    /// Hash storage transfers its private table in O(1) time without copying entries. Other storage uses Build followed by Clear.
    /// This builder can be reused immediately; later edits do not affect returned or previously built snapshots.
    /// Discard views and enumerators obtained before the move and obtain new ones from the reset builder.
    /// </remarks>
    public IValueDictionary<TKey, TValue> MoveToImmutable()
    {
        if (Storage == ValueDictionaryStorage.Hash)
        {
            var source = (Dictionary<TKey, TValue>)items;
            var snapshot = ValueHashDictionary<TKey, TValue>.UnsafeMoveFrom(ref source, ValueComparer);
            items = source;
            return snapshot;
        }
        var result = Build();
        Clear();
        return result;
    }
    /// <summary>Returns an enumerator over the current contents in representation order.</summary>
    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => items.GetEnumerator();
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
}

/// <summary>Mutable thread-confined insertion-ordered dictionary builder.</summary>
public sealed class ValueOrderedDictionaryBuilder<TKey, TValue> : IReadOnlyDictionary<TKey, TValue> where TKey : notnull
{
    private readonly OrderedMap<TKey, TValue> items;
    /// <summary>Gets the key equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<TKey> KeyComparer { get; }
    /// <summary>Gets the value equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<TValue> ValueComparer { get; }
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValueOrderedDictionaryBuilder(IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null)
        : this(Array.Empty<KeyValuePair<TKey, TValue>>(), keyComparer, valueComparer) { }
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    /// <remarks>Each omitted or null comparer inherits an IValueOrderedDictionary source's corresponding policy, otherwise uses the default equality comparer.</remarks>
    public ValueOrderedDictionaryBuilder(IEnumerable<KeyValuePair<TKey, TValue>> items, IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null)
    {
        Guard.NotNull(items, nameof(items));
        KeyComparer = keyComparer ?? (items as IValueOrderedDictionary<TKey,TValue>)?.KeyComparer ?? EqualityComparer<TKey>.Default;
        ValueComparer = valueComparer ?? (items as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer ?? EqualityComparer<TValue>.Default;
        if (items is ValueOrderedDictionary<TKey, TValue> source && ReferenceEquals(KeyComparer, source.KeyComparer))
        {
            this.items = source.Clone();
            return;
        }
        this.items = new(KeyComparer, OrderedMap<TKey, TValue>.GetInitialCapacity(items));
        foreach (var (key, value) in items) Add(key, value);
    }
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Enumerates keys in representation order.</summary>
    public IEnumerable<TKey> Keys => items.Keys;
    /// <summary>Enumerates associated values in representation order.</summary>
    public IEnumerable<TValue> Values => items.Values;
    /// <summary>Gets or sets the indexed element or associated value.</summary>
    public TValue this[TKey key] { get => items[key]; set => items[key] = value; }
    /// <summary>Gets the key/value pair at the specified zero-based position.</summary>
    public KeyValuePair<TKey, TValue> GetAt(int index) => items.GetAt(index);
    /// <summary>Tests whether the key is present under the key equality policy.</summary>
    public bool ContainsKey(TKey key) => items.ContainsKey(key);
    /// <summary>Attempts to retrieve the associated value; returns false if the key is absent.</summary>
    public bool TryGetValue(TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value) => items.TryGetValue(key, out value);

#if NETSTANDARD2_0
    bool IReadOnlyDictionary<TKey, TValue>.TryGetValue(TKey key, out TValue value)
        => TryGetValue(key, out value!);
#endif

    /// <summary>Adds an association; a conflicting value for an existing key throws.</summary>
    public void Add(TKey key, TValue value)
    {
        if (items.TryGetValue(key, out var existing))
        {
            if (!ValueComparer.Equals(existing, value))
                throw new ArgumentException("Conflicting values for the same key.", nameof(key));
        }
        else items.Add(key, value);
    }
    /// <summary>Inserts the item at the specified zero-based index.</summary>
    public void Insert(int index, TKey key, TValue value) => items.Insert(index, key, value);
    /// <summary>Removes the specified item, key or pair if present.</summary>
    public bool Remove(TKey key) => items.Remove(key);
    /// <summary>Removes the entry at the specified index.</summary>
    public void RemoveAt(int index) => items.RemoveAt(index);
    /// <summary>Removes all contents without changing comparison policies.</summary>
    public void Clear() => items.Clear();
    /// <summary>Creates an immutable snapshot; later edits do not affect prior snapshots.</summary>
    public ValueOrderedDictionary<TKey, TValue> Build() => ValueOrderedDictionary<TKey, TValue>.Snapshot(items, KeyComparer, ValueComparer);
    /// <summary>Returns an enumerator over the current contents in representation order.</summary>
    public Enumerator GetEnumerator() => new(items);

    /// <summary>Enumerates entries in insertion order without exposing the backing storage type.</summary>
    public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private OrderedMap<TKey, TValue>.Enumerator inner;
        internal Enumerator(OrderedMap<TKey, TValue> items) => inner = items.GetEnumerator();
        /// <summary>Gets the current entry.</summary>
        public KeyValuePair<TKey, TValue> Current => inner.Current;
        object IEnumerator.Current => inner.CurrentObject;
        /// <summary>Advances to the next entry; builder edits invalidate the enumerator.</summary>
        public bool MoveNext() => inner.MoveNext();
        /// <summary>Releases the enumerator; no collection storage is owned by it.</summary>
        public void Dispose() => inner.Dispose();
        void IEnumerator.Reset() => inner.Reset();
    }

    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Mutable thread-confined LIFO buffer whose snapshots enumerate top first.</summary>
public sealed class ValueStackBuilder<T> : IReadOnlyCollection<T>
{
    private readonly Stack<T> items;
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValueStackBuilder(IEqualityComparer<T>? comparer = null) : this(Array.Empty<T>(), comparer) { }
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    /// <remarks>An omitted or null comparer inherits an IValueSequence source's comparer, otherwise uses EqualityComparer&lt;T&gt;.Default.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="topFirst"/> is null.</exception>
    public ValueStackBuilder(IEnumerable<T> topFirst, IEqualityComparer<T>? comparer = null)
    {
        Guard.NotNull(topFirst, nameof(topFirst));
        ElementComparer = comparer ?? (topFirst as IValueSequence<T>)?.ElementComparer ?? EqualityComparer<T>.Default;
        items = new(topFirst.Reverse());
    }
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Pushes the element onto the stack.</summary>
    public void Push(T item) => items.Push(item);
    /// <summary>Returns the next element without removing it; throws when empty.</summary>
    public T Peek() => items.Peek();
    /// <summary>Removes and returns the top element; throws if empty.</summary>
    public T Pop() => items.Pop();
    /// <summary>Attempts to obtain and remove the top element; returns false if empty.</summary>
    public bool TryPop([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value) { if (items.Count == 0) { value = default; return false; } value = items.Pop(); return true; }
    /// <summary>Removes all contents without changing comparison policies.</summary>
    public void Clear() => items.Clear();
    /// <summary>Creates an immutable snapshot; later edits do not affect prior snapshots.</summary>
    public ValueStack<T> Build() => new(items, ElementComparer);
    /// <summary>Returns an enumerator over the current contents in representation order.</summary>
    public Stack<T>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
}

/// <summary>Mutable thread-confined FIFO buffer whose snapshots enumerate in dequeue order.</summary>
public sealed class ValueQueueBuilder<T> : IReadOnlyCollection<T>
{
    private readonly Queue<T> items;
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValueQueueBuilder(IEqualityComparer<T>? comparer = null) : this(Array.Empty<T>(), comparer) { }
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    /// <remarks>An omitted or null comparer inherits an IValueSequence source's comparer, otherwise uses EqualityComparer&lt;T&gt;.Default.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="dequeueOrder"/> is null.</exception>
    public ValueQueueBuilder(IEnumerable<T> dequeueOrder, IEqualityComparer<T>? comparer = null)
    {
        Guard.NotNull(dequeueOrder, nameof(dequeueOrder));
        ElementComparer = comparer ?? (dequeueOrder as IValueSequence<T>)?.ElementComparer ?? EqualityComparer<T>.Default;
        items = new(dequeueOrder);
    }
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Appends the element to the end of this FIFO queue builder.</summary>
    public void Enqueue(T item) => items.Enqueue(item);
    /// <summary>Returns the next element without removing it; throws when empty.</summary>
    public T Peek() => items.Peek();
    /// <summary>Removes and returns the next entry; throws if empty.</summary>
    public T Dequeue() => items.Dequeue();
    /// <summary>Attempts to obtain and remove the next element; returns false if empty.</summary>
    public bool TryDequeue([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value) { if (items.Count == 0) { value = default; return false; } value = items.Dequeue(); return true; }
    /// <summary>Removes all contents without changing comparison policies.</summary>
    public void Clear() => items.Clear();
    /// <summary>Creates an immutable snapshot; later edits do not affect prior snapshots.</summary>
    public ValueQueue<T> Build() => new(items, ElementComparer);
    /// <summary>Returns an enumerator over the current contents in representation order.</summary>
    public Queue<T>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
}
