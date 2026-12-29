using System.Collections;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Immutive.ValueCollections;

/// <summary>Unordered keys mapped to ordered, nonempty lists. Missing keys return an empty list.</summary>
public interface IValueLookup<TKey, T> : ILookup<TKey, T>, IValueCollection<IGrouping<TKey, T>>, IEquatable<IValueLookup<TKey, T>>
{
    /// <summary>Gets the number of distinct keys.</summary>
    new int Count { get; }
    /// <summary>Gets the key comparison policy.</summary>
    IEqualityComparer<TKey> KeyComparer { get; }
    /// <summary>Gets the within-group comparison policy.</summary>
    IEqualityComparer<T> ElementComparer { get; }
    /// <summary>Gets an immutable group or an empty list.</summary>
    new IValueList<T> this[TKey key] { get; }
    /// <summary>Appends one element.</summary>
    IValueLookup<TKey, T> Add(TKey key, T item);
    /// <summary>Appends elements in source order.</summary>
    IValueLookup<TKey, T> AddRange(TKey key, IEnumerable<T> items);
    /// <summary>Removes the first matching occurrence and drops empty groups.</summary>
    IValueLookup<TKey, T> Remove(TKey key, T item);
    /// <summary>Drops an entire group if present.</summary>
    IValueLookup<TKey, T> RemoveKey(TKey key);
}

/// <summary>One-pass construction of grouped immutable snapshots.</summary>
public static class ValueLookup
{
    /// <summary>Groups source items by key, retaining duplicates and order within each group.</summary>
    public static ValueLookup<TKey, T> ToValueLookup<T, TKey>(this IEnumerable<T> source,
        Func<T, TKey> keySelector, IEqualityComparer<TKey>? keyComparer = null,
        IEqualityComparer<T>? elementComparer = null)
        => source.ToValueLookup(keySelector, static x => x, keyComparer,
            elementComparer ?? (source as IValueSequence<T>)?.ElementComparer
                ?? (source as IValueSet<T>)?.ElementComparer
                ?? (source as IValueMultiSet<T>)?.ElementComparer);

    /// <summary>Groups projected elements. Projection starts a new element policy by default.</summary>
    public static ValueLookup<TKey, T> ToValueLookup<TSource, TKey, T>(this IEnumerable<TSource> source,
        Func<TSource, TKey> keySelector, Func<TSource, T> elementSelector,
        IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<T>? elementComparer = null)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));
        if (keySelector is null) throw new ArgumentNullException(nameof(keySelector));
        if (elementSelector is null) throw new ArgumentNullException(nameof(elementSelector));
        var builder = new ValueLookupBuilder<TKey, T>(keyComparer, elementComparer);
        foreach (var item in source) builder.Add(keySelector(item), elementSelector(item));
        return builder.Build();
    }
}

/// <summary>Reusable accumulator with one mutable list per key.</summary>
public sealed class ValueLookupBuilder<TKey, T>
{
    private readonly Dictionary<GroupKey<TKey>, List<T>> groups;
    private readonly IEqualityComparer<TKey> keys;
    private readonly IEqualityComparer<T> elements;

    private readonly HashSet<GroupKey<TKey>> dirty;
    private ImmutableDictionary<GroupKey<TKey>, ValueArray<T>> frozen;
    private ValueLookup<TKey, T>? snapshot;

    /// <summary>Starts an empty lookup. Both policies participate in snapshot equality.</summary>
    public ValueLookupBuilder(IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<T>? elementComparer = null)
    {
        keys = keyComparer ?? EqualityComparer<TKey>.Default;
        elements = elementComparer ?? EqualityComparer<T>.Default;
        groups = new(new GroupKeyComparer<TKey>(keys));
        dirty = new(groups.Comparer);
        frozen = ImmutableDictionary.Create<GroupKey<TKey>, ValueArray<T>>(groups.Comparer);
    }

    internal bool ContainsKey(TKey key) => groups.ContainsKey(new(key));

    /// <summary>Appends an item, retaining the first key representative.</summary>
    public void Add(TKey key, T item)
    {
        var wrapped = new GroupKey<TKey>(key);
        if (!groups.TryGetValue(wrapped, out var list)) groups.Add(wrapped, list = new());
        // Until the first snapshot every group must be frozen, so there is no delta to track.
        if (snapshot is not null) dirty.Add(wrapped);
        list.Add(item);
    }

    /// <summary>Appends in one pass. A failing source leaves its successfully appended prefix.</summary>
    public void AddRange(TKey key, IEnumerable<T> items)
    {
        if (items is null) throw new ArgumentNullException(nameof(items));
        foreach (var item in items) Add(key, item);
    }

    /// <summary>Freezes only changed groups and shares all untouched groups with earlier snapshots.</summary>
    public ValueLookup<TKey, T> Build()
    {
        if (snapshot is not null && dirty.Count == 0) return snapshot;
        var next = frozen.ToBuilder();
        if (snapshot is null)
        {
            foreach (var pair in groups)
                next.Add(pair.Key, new ValueArray<T>(pair.Value, elements));
        }
        else
        {
            foreach (var key in dirty)
            {
                var representative = frozen.TryGetKey(key, out var stored) ? stored : key;
                next[representative] = new ValueArray<T>(groups[key], elements);
            }
        }
        frozen = next.ToImmutable();
        dirty.Clear();
        return snapshot = new(frozen, keys, elements);
    }
}

/// <summary>Immutable groups with contiguous storage. Key traversal order is unspecified.</summary>
public sealed class ValueLookup<TKey, T> : IValueLookup<TKey, T>
{
    private readonly ImmutableDictionary<GroupKey<TKey>, ValueArray<T>> groups;
    private readonly ValueArray<T> empty;

    private HashCache hashCache;

    /// <summary>Gets an empty snapshot using default comparison policies.</summary>
    public static ValueLookup<TKey, T> Empty { get; } = new ValueLookupBuilder<TKey, T>().Build();

    internal ValueLookup(ImmutableDictionary<GroupKey<TKey>, ValueArray<T>> groups,
        IEqualityComparer<TKey> keys, IEqualityComparer<T> elements)
    {
        this.groups = groups;
        KeyComparer = keys;
        ElementComparer = elements;
        empty = ValueArray<T>.FromImmutable(ImmutableArray<T>.Empty, elements);
    }

    /// <inheritdoc/>
    public IEqualityComparer<TKey> KeyComparer { get; }
    /// <inheritdoc/>
    public IEqualityComparer<T> ElementComparer { get; }
    /// <summary>Gets the number of keys.</summary>
    public int Count => groups.Count;
    /// <inheritdoc/>
    public bool Contains(TKey key) => groups.ContainsKey(new(key));
    /// <summary>Gets contiguous values, or an empty snapshot with the same element policy.</summary>
    public ValueArray<T> this[TKey key] => groups.TryGetValue(new(key), out var values) ? values : empty;
    IValueList<T> IValueLookup<TKey, T>.this[TKey key] => this[key];
    IEnumerable<T> ILookup<TKey, T>.this[TKey key] => this[key];

    private ValueLookup<TKey, T> Replace(TKey key, ValueArray<T> values)
    {
        var wrapped = new GroupKey<TKey>(key);
        if (groups.TryGetKey(wrapped, out var stored)) wrapped = stored;
        var next = values.Count == 0 ? groups.Remove(wrapped) : groups.SetItem(wrapped, values);
        return ReferenceEquals(groups, next) ? this : new(next, KeyComparer, ElementComparer);
    }

    /// <inheritdoc/>
    public ValueLookup<TKey, T> Add(TKey key, T item) => Replace(key, this[key].Add(item));
    /// <inheritdoc/>
    public ValueLookup<TKey, T> AddRange(TKey key, IEnumerable<T> items)
        => Replace(key, this[key].AddRange(items ?? throw new ArgumentNullException(nameof(items))));
    /// <inheritdoc/>
    public ValueLookup<TKey, T> Remove(TKey key, T item)
    {
        var values = this[key];
        for (int i = 0; i < values.Count; i++)
            if (ElementComparer.Equals(values[i], item)) return Replace(key, values.RemoveAt(i));
        return this;
    }

    /// <inheritdoc/>
    public ValueLookup<TKey, T> RemoveKey(TKey key) => Replace(key, empty);
    IValueLookup<TKey, T> IValueLookup<TKey, T>.Add(TKey key, T item) => Add(key, item);
    IValueLookup<TKey, T> IValueLookup<TKey, T>.AddRange(TKey key, IEnumerable<T> items) => AddRange(key, items);
    IValueLookup<TKey, T> IValueLookup<TKey, T>.Remove(TKey key, T item) => Remove(key, item);
    IValueLookup<TKey, T> IValueLookup<TKey, T>.RemoveKey(TKey key) => RemoveKey(key);

    /// <inheritdoc/>
    public bool Equals(IValueLookup<TKey, T>? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || Count != other.Count || !ReferenceEquals(KeyComparer, other.KeyComparer) ||
            !ReferenceEquals(ElementComparer, other.ElementComparer)) return false;
        foreach (var pair in groups)
            if (!pair.Value.Equals(other[pair.Key.Value])) return false;
        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is IValueLookup<TKey, T> other && Equals(other);
    /// <inheritdoc/>
    public override int GetHashCode()
    {
        if (hashCache.TryGet(out int cached)) return cached;
        int hash = RuntimeHelpers.GetHashCode(KeyComparer) ^ RuntimeHelpers.GetHashCode(ElementComparer);
        foreach (var pair in groups)
            hash = unchecked(hash + (groups.KeyComparer.GetHashCode(pair.Key) * 397 ^ pair.Value.GetHashCode()));
        return hashCache.Store(hash);
    }

    /// <summary>Tests equality across groups and comparison policies.</summary>
    public static bool operator ==(ValueLookup<TKey, T>? x, ValueLookup<TKey, T>? y) => object.Equals(x, y);
    /// <summary>Tests inequality.</summary>
    public static bool operator !=(ValueLookup<TKey, T>? x, ValueLookup<TKey, T>? y) => !object.Equals(x, y);

    private sealed class Group(TKey key, ValueArray<T> values) : IGrouping<TKey, T>
    {
        public TKey Key => key;
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)values).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <inheritdoc/>
    public IEnumerator<IGrouping<TKey, T>> GetEnumerator()
    {
        foreach (var pair in groups) yield return new Group(pair.Key.Value, pair.Value);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
