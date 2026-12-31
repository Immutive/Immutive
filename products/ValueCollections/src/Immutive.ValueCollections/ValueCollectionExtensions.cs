using System.Diagnostics.CodeAnalysis;

namespace Immutive.ValueCollections;

/// <summary>Conversions and nonmutating operations for value collections, including bulk operations on concrete types.</summary>
/// <remarks>Omitted or null optional comparison policies inherit supported source policies; required comparer arguments must not be null.</remarks>
public static class ValueCollectionExtensions
{
    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    /// <exception cref="InvalidOperationException">The input is an uninitialized <see cref="System.Collections.Immutable.ImmutableArray{T}"/>.</exception>
    public static ValueArray<T> ToValueArray<T>(this IEnumerable<T> source)
        => source as ValueArray<T> ?? new(source);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    /// <exception cref="InvalidOperationException">The input is an uninitialized <see cref="System.Collections.Immutable.ImmutableArray{T}"/>.</exception>
    public static ValueArray<T> ToValueArray<T>(this IEnumerable<T> source, IEqualityComparer<T> comparer)
    {
        Guard.NotNull(comparer, nameof(comparer));
        return source is ValueArray<T> same && ReferenceEquals(same.ElementComparer, comparer) ? same : new(source, comparer);
    }

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueList<T> ToValueList<T>(this IEnumerable<T> source)
        => source as ValueList<T> ?? new(source);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueList<T> ToValueList<T>(this IEnumerable<T> source, IEqualityComparer<T> comparer)
    {
        Guard.NotNull(comparer, nameof(comparer));
        return source is ValueList<T> same && ReferenceEquals(same.ElementComparer, comparer) ? same : new(source, comparer);
    }

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueStack<T> ToValueStack<T>(this IEnumerable<T> source)
        => source as ValueStack<T> ?? new(source);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueStack<T> ToValueStack<T>(this IEnumerable<T> source, IEqualityComparer<T> comparer)
    {
        Guard.NotNull(comparer, nameof(comparer));
        return source is ValueStack<T> same && ReferenceEquals(same.ElementComparer, comparer) ? same : new(source, comparer);
    }

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueQueue<T> ToValueQueue<T>(this IEnumerable<T> source)
        => source as ValueQueue<T> ?? new(source);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueQueue<T> ToValueQueue<T>(this IEnumerable<T> source, IEqualityComparer<T> comparer)
    {
        Guard.NotNull(comparer, nameof(comparer));
        return source is ValueQueue<T> same && ReferenceEquals(same.ElementComparer, comparer) ? same : new(source, comparer);
    }

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueSet<T> ToValueSet<T>(this IEnumerable<T> source)
        => source as ValueSet<T> ?? new(source, (source as IValueSet<T>)?.ElementComparer ?? EqualityComparer<T>.Default);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueSet<T> ToValueSet<T>(this IEnumerable<T> source, IEqualityComparer<T> comparer)
        => source is ValueSet<T> same && ReferenceEquals(same.ElementComparer, comparer) ? same : new(source, comparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueHashSet<T> ToValueHashSet<T>(this IEnumerable<T> source)
        => source as ValueHashSet<T> ?? new(source, (source as IValueSet<T>)?.ElementComparer ?? EqualityComparer<T>.Default);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueHashSet<T> ToValueHashSet<T>(this IEnumerable<T> source, IEqualityComparer<T> comparer)
        => source is ValueHashSet<T> same && ReferenceEquals(same.ElementComparer, comparer) ? same : new(source, comparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueSortedSet<T> ToValueSortedSet<T>(this IEnumerable<T> source)
        => source as ValueSortedSet<T> ?? new(source,
            Sorting<T>.Resolve((source as IValueSortedSet<T>)?.OrderingComparer, (source as IValueSet<T>)?.ElementComparer ?? EqualityComparer<T>.Default),
            (source as IValueSet<T>)?.ElementComparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueSortedSet<T> ToValueSortedSet<T>(this IEnumerable<T> source, IComparer<T> orderingComparer, IEqualityComparer<T>? equalityComparer = null)
        => new(source, orderingComparer, equalityComparer ?? (source as IValueSet<T>)?.ElementComparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueFrozenSet<T> ToValueFrozenSet<T>(this IEnumerable<T> source)
        => source as ValueFrozenSet<T> ?? new(source, (source as IValueSet<T>)?.ElementComparer ?? EqualityComparer<T>.Default);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueFrozenSet<T> ToValueFrozenSet<T>(this IEnumerable<T> source, IEqualityComparer<T> comparer)
        => source is ValueFrozenSet<T> same && ReferenceEquals(same.ElementComparer, comparer) ? same : new(source, comparer);
    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueDictionary<TKey, TValue> ToValueDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source) where TKey : notnull
        => source as ValueDictionary<TKey, TValue> ?? new(source,
            (source as IValueDictionary<TKey,TValue>)?.KeyComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.KeyComparer ?? EqualityComparer<TKey>.Default,
            (source as IValueDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Converts using the required key comparer and optional value comparer.</summary>
    /// <remarks>An omitted or null value comparer inherits the source's policy when supported, otherwise uses EqualityComparer&lt;TValue&gt;.Default.</remarks>
    public static ValueDictionary<TKey,TValue> ToValueDictionary<TKey,TValue>(this IEnumerable<KeyValuePair<TKey,TValue>> source,
        IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue>? valueComparer = null) where TKey : notnull
        => new(source, keyComparer,
            valueComparer ?? (source as IValueDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueDictionary<TKey, TValue> ToValueDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source,
        Func<TSource, TKey> keySelector, Func<TSource, TValue> valueSelector) where TKey : notnull
        => new(SelectPairs(source, keySelector, valueSelector));

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueHashDictionary<TKey, TValue> ToValueHashDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source) where TKey : notnull
        => source as ValueHashDictionary<TKey, TValue> ?? new(source,
            (source as IValueDictionary<TKey,TValue>)?.KeyComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.KeyComparer ?? EqualityComparer<TKey>.Default,
            (source as IValueDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Converts using the required key comparer and optional value comparer.</summary>
    /// <remarks>An omitted or null value comparer inherits the source's policy when supported, otherwise uses EqualityComparer&lt;TValue&gt;.Default.</remarks>
    public static ValueHashDictionary<TKey,TValue> ToValueHashDictionary<TKey,TValue>(this IEnumerable<KeyValuePair<TKey,TValue>> source,
        IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue>? valueComparer = null) where TKey : notnull
        => new(source, keyComparer,
            valueComparer ?? (source as IValueDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueHashDictionary<TKey, TValue> ToValueHashDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source,
        Func<TSource, TKey> keySelector, Func<TSource, TValue> valueSelector) where TKey : notnull
        => new(SelectPairs(source, keySelector, valueSelector));

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueSortedDictionary<TKey, TValue> ToValueSortedDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source) where TKey : notnull
        => source as ValueSortedDictionary<TKey, TValue> ?? new(source,
            (source as IValueSortedDictionary<TKey,TValue>)?.OrderingComparer ??
                Sorting<TKey>.Resolve(null, (source as IValueDictionary<TKey,TValue>)?.KeyComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.KeyComparer ?? EqualityComparer<TKey>.Default),
            (source as IValueDictionary<TKey,TValue>)?.KeyComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.KeyComparer,
            (source as IValueDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueSortedDictionary<TKey,TValue> ToValueSortedDictionary<TKey,TValue>(this IEnumerable<KeyValuePair<TKey,TValue>> source,
        IComparer<TKey> orderingComparer, IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null) where TKey : notnull
        => new(source, orderingComparer,
            keyComparer ?? (source as IValueDictionary<TKey,TValue>)?.KeyComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.KeyComparer,
            valueComparer ?? (source as IValueDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueSortedDictionary<TKey, TValue> ToValueSortedDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source,
        Func<TSource, TKey> keySelector, Func<TSource, TValue> valueSelector) where TKey : notnull
        => new(SelectPairs(source, keySelector, valueSelector));

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueSortedArrayDictionary<TKey, TValue> ToValueSortedArrayDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source) where TKey : notnull
        => source as ValueSortedArrayDictionary<TKey, TValue> ?? new(source,
            (source as IValueSortedDictionary<TKey,TValue>)?.OrderingComparer ??
                Sorting<TKey>.Resolve(null, (source as IValueDictionary<TKey,TValue>)?.KeyComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.KeyComparer ?? EqualityComparer<TKey>.Default),
            (source as IValueDictionary<TKey,TValue>)?.KeyComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.KeyComparer,
            (source as IValueDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueSortedArrayDictionary<TKey,TValue> ToValueSortedArrayDictionary<TKey,TValue>(this IEnumerable<KeyValuePair<TKey,TValue>> source,
        IComparer<TKey> orderingComparer, IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null) where TKey : notnull
        => new(source, orderingComparer,
            keyComparer ?? (source as IValueDictionary<TKey,TValue>)?.KeyComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.KeyComparer,
            valueComparer ?? (source as IValueDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueSortedArrayDictionary<TKey, TValue> ToValueSortedArrayDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source,
        Func<TSource, TKey> keySelector, Func<TSource, TValue> valueSelector) where TKey : notnull
        => new(SelectPairs(source, keySelector, valueSelector));

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueFrozenDictionary<TKey, TValue> ToValueFrozenDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source) where TKey : notnull
        => source as ValueFrozenDictionary<TKey, TValue> ?? new(source,
            (source as IValueDictionary<TKey,TValue>)?.KeyComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.KeyComparer ?? EqualityComparer<TKey>.Default,
            (source as IValueDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Converts using the required key comparer and optional value comparer.</summary>
    /// <remarks>An omitted or null value comparer inherits the source's policy when supported, otherwise uses EqualityComparer&lt;TValue&gt;.Default.</remarks>
    public static ValueFrozenDictionary<TKey,TValue> ToValueFrozenDictionary<TKey,TValue>(this IEnumerable<KeyValuePair<TKey,TValue>> source,
        IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue>? valueComparer = null) where TKey : notnull
        => new(source, keyComparer,
            valueComparer ?? (source as IValueDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueFrozenDictionary<TKey, TValue> ToValueFrozenDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source,
        Func<TSource, TKey> keySelector, Func<TSource, TValue> valueSelector) where TKey : notnull
        => new(SelectPairs(source, keySelector, valueSelector));

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueOrderedDictionary<TKey, TValue> ToValueOrderedDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source) where TKey : notnull
        => source as ValueOrderedDictionary<TKey, TValue> ?? new(source,
            (source as IValueOrderedDictionary<TKey,TValue>)?.KeyComparer ?? (source as IValueDictionary<TKey,TValue>)?.KeyComparer ?? EqualityComparer<TKey>.Default,
            (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Converts using the required key comparer and optional value comparer.</summary>
    /// <remarks>An omitted or null value comparer inherits the source's policy when supported, otherwise uses EqualityComparer&lt;TValue&gt;.Default.</remarks>
    public static ValueOrderedDictionary<TKey,TValue> ToValueOrderedDictionary<TKey,TValue>(this IEnumerable<KeyValuePair<TKey,TValue>> source,
        IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue>? valueComparer = null) where TKey : notnull
        => new(source, keyComparer,
            valueComparer ?? (source as IValueDictionary<TKey,TValue>)?.ValueComparer ?? (source as IValueOrderedDictionary<TKey,TValue>)?.ValueComparer);

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueOrderedDictionary<TKey, TValue> ToValueOrderedDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source,
        Func<TSource, TKey> keySelector, Func<TSource, TValue> valueSelector) where TKey : notnull
        => new(SelectPairs(source, keySelector, valueSelector));

    private static IEnumerable<KeyValuePair<TKey, TValue>> SelectPairs<TSource, TKey, TValue>(
        IEnumerable<TSource> source, Func<TSource, TKey> key, Func<TSource, TValue> value) where TKey : notnull
    {
        Guard.NotNull(source, nameof(source));
        Guard.NotNull(key, nameof(key));
        Guard.NotNull(value, nameof(value));
        return source.Select(x => new KeyValuePair<TKey, TValue>(key(x), value(x)));
    }

    /// <summary>Creates a thread-confined builder preserving source policies and supported storage.</summary>
    public static ValueListBuilder<T> ToBuilder<T>(this IValueList<T> source)
        => new(source, source is ValueArray<T> ? ValueListStorage.Array : ValueListStorage.Persistent);
    /// <summary>Creates a thread-confined builder preserving source policies and supported storage.</summary>
    public static ValueSetBuilder<T> ToBuilder<T>(this IValueSet<T> source)
        => new(source, source switch
        {
            ValueHashSet<T> => ValueSetStorage.Hash,
            IValueSortedSet<T> => ValueSetStorage.Sorted,
            ValueFrozenSet<T> => ValueSetStorage.Frozen,
            _ => ValueSetStorage.PersistentHash
        });
    /// <summary>Creates a thread-confined builder preserving source policies and supported storage.</summary>
    public static ValueDictionaryBuilder<TKey, TValue> ToBuilder<TKey, TValue>(this IValueDictionary<TKey, TValue> source) where TKey : notnull
        => new(source, source switch
        {
            ValueHashDictionary<TKey, TValue> => ValueDictionaryStorage.Hash,
            ValueSortedArrayDictionary<TKey, TValue> => ValueDictionaryStorage.SortedArray,
            IValueSortedDictionary<TKey, TValue> => ValueDictionaryStorage.Sorted,
            ValueFrozenDictionary<TKey, TValue> => ValueDictionaryStorage.Frozen,
            _ => ValueDictionaryStorage.PersistentHash
        });
    /// <summary>Creates a thread-confined builder preserving source policies and supported storage.</summary>
    public static ValueOrderedDictionaryBuilder<TKey, TValue> ToBuilder<TKey, TValue>(this IValueOrderedDictionary<TKey, TValue> source) where TKey : notnull => new(source);
    /// <summary>Creates a thread-confined builder preserving source policies and supported storage.</summary>
    public static ValueStackBuilder<T> ToBuilder<T>(this IValueStack<T> source) => new(source);
    /// <summary>Creates a thread-confined builder preserving source policies and supported storage.</summary>
    public static ValueQueueBuilder<T> ToBuilder<T>(this IValueQueue<T> source) => new(source);

    /// <summary>Tests membership using the sequence's element equality policy.</summary>
    /// <remarks>This policy applies through value-sequence views; LINQ operations on an IEnumerable view use their own comparer contract.</remarks>
    public static bool Contains<T>(this IValueSequence<T> source, T item)
    {
        Guard.NotNull(source, nameof(source));
        var comparer = source.ElementComparer;
        foreach (var value in source)
            if (comparer.Equals(value, item)) return true;
        return false;
    }

    /// <summary>Tests membership using the list's element equality policy.</summary>
    /// <remarks>Standard IImmutableList search overloads retain their explicit or default comparer semantics.</remarks>
    public static bool Contains<T>(this IValueList<T> source, T item)
        => Contains((IValueSequence<T>)source, item);

    /// <summary>Returns the first matching index using the list's element equality policy, or -1 when absent.</summary>
    public static int IndexOf<T>(this IValueList<T> source, T item)
    {
        Guard.NotNull(source, nameof(source));
        var comparer = source.ElementComparer;
        int index = 0;
        foreach (var value in source)
        {
            if (comparer.Equals(value, item)) return index;
            index++;
        }
        return -1;
    }

    /// <summary>Returns a snapshot with the supplied elements appended in enumeration order.</summary>
    public static IValueList<T> AddRange<T>(this IValueList<T> source, IEnumerable<T> items)
    {
        Guard.NotNull(source, nameof(source));
        Guard.NotNull(items, nameof(items));
        return source switch
        {
            ValueArray<T> a => a.AddRange(items),
            ValueList<T> l => l.AddRange(items),
            _ => items.Aggregate(source, (result, item) => result.Add(item))
        };
    }

    /// <summary>Returns a snapshot with supplied elements inserted at the specified index.</summary>
    public static IValueList<T> InsertRange<T>(this IValueList<T> source, int index, IEnumerable<T> items)
    {
        Guard.NotNull(source, nameof(source));
        Guard.NotNull(items, nameof(items));
        Guard.NotNegative(index, nameof(index));
        Guard.NotGreaterThan(index, source.Count, nameof(index));
        if (source is ValueArray<T> a) return a.InsertRange(index, items);
        if (source is ValueList<T> l) return l.InsertRange(index, items);
        foreach (var item in items) source = source.Insert(index++, item);
        return source;
    }

    /// <summary>Returns a snapshot excluding the specified index range.</summary>
    public static IValueList<T> RemoveRange<T>(this IValueList<T> source, int index, int count)
    {
        Guard.NotNull(source, nameof(source));
        Guard.NotNegative(index, nameof(index));
        Guard.NotNegative(count, nameof(count));
        if (index > source.Count - count) throw new ArgumentOutOfRangeException(nameof(count));
        if (source is ValueArray<T> a) return a.RemoveRange(index, count);
        if (source is ValueList<T> l) return l.RemoveRange(index, count);
        for (int i = 0; i < count; i++) source = source.RemoveAt(index);
        return source;
    }

    /// <summary>Removes the first matching item using the list's element equality policy; returns the original snapshot when absent.</summary>
    public static IValueList<T> Remove<T>(this IValueList<T> source, T item)
    {
        Guard.NotNull(source, nameof(source));
        var comparer = source.ElementComparer;
        int index = 0;
        foreach (var value in source)
        { if (comparer.Equals(value, item)) return source.RemoveAt(index); index++; }
        return source;
    }

    /// <summary>Returns a snapshot with supplied associations added; an existing key with an unequal value throws.</summary>
    public static IValueDictionary<TKey, TValue> AddRange<TKey, TValue>(this IValueDictionary<TKey, TValue> source,
        IEnumerable<KeyValuePair<TKey, TValue>> items) where TKey : notnull
    {
        Guard.NotNull(source, nameof(source));
        Guard.NotNull(items, nameof(items));
        if (source is ValueDictionary<TKey, TValue> persistent) return persistent.AddRange(items);
        if (IsBuiltIn(source)) { var b = source.ToBuilder(); b.AddRange(items); return b.FinishBatch(source.Count); }
        return items.Aggregate(source, (result, item) => result.Add(item.Key, item.Value));
    }

    /// <summary>Returns a snapshot with supplied associations added or replaced.</summary>
    public static IValueDictionary<TKey, TValue> SetItems<TKey, TValue>(this IValueDictionary<TKey, TValue> source,
        IEnumerable<KeyValuePair<TKey, TValue>> items) where TKey : notnull
    {
        Guard.NotNull(source, nameof(source));
        Guard.NotNull(items, nameof(items));
        if (source is ValueDictionary<TKey, TValue> persistent) return persistent.SetItems(items);
        if (IsBuiltIn(source)) { var b = source.ToBuilder(); b.SetItems(items); return b.FinishBatch(source.Count); }
        return items.Aggregate(source, (result, item) => result.SetItem(item.Key, item.Value));
    }

    /// <summary>Returns a snapshot without the supplied keys; missing keys are ignored.</summary>
    public static IValueDictionary<TKey, TValue> RemoveRange<TKey, TValue>(this IValueDictionary<TKey, TValue> source,
        IEnumerable<TKey> keys) where TKey : notnull
    {
        Guard.NotNull(source, nameof(source));
        Guard.NotNull(keys, nameof(keys));
        if (source is ValueDictionary<TKey, TValue> persistent) return persistent.RemoveRange(keys);
        if (IsBuiltIn(source)) { var b = source.ToBuilder(); b.RemoveRange(keys); return b.Build(); }
        return keys.Aggregate(source, (result, key) => result.Remove(key));
    }

    private static bool IsBuiltIn<TKey, TValue>(IValueDictionary<TKey, TValue> source) where TKey : notnull
        => source is ValueHashDictionary<TKey, TValue> or ValueSortedDictionary<TKey, TValue> or
            ValueSortedArrayDictionary<TKey, TValue> or ValueFrozenDictionary<TKey, TValue>;

    /// <summary>Returns the original map and existing value, or a map containing the factory-created association.</summary>
    public static IValueDictionary<TKey, TValue> GetOrAdd<TKey, TValue>(this IValueDictionary<TKey, TValue> source,
        TKey key, Func<TKey, TValue> factory, out TValue value) where TKey : notnull
    {
        Guard.NotNull(source, nameof(source));
        Guard.NotNull(factory, nameof(factory));
        if (source.TryGetValue(key, out value!)) return source;
        value = factory(key);
        return source.Add(key, value);
    }

    /// <summary>Returns a map with the existing value transformed by the supplied function; missing keys throw.</summary>
    public static IValueDictionary<TKey, TValue> Update<TKey, TValue>(this IValueDictionary<TKey, TValue> source,
        TKey key, Func<TValue, TValue> update) where TKey : notnull
    {
        Guard.NotNull(source, nameof(source));
        Guard.NotNull(update, nameof(update));
        return source.SetItem(key, update(source[key]));
    }

    /// <summary>Returns a stack after pushing each supplied element in enumeration order.</summary>
    public static IValueStack<T> PushRange<T>(this IValueStack<T> source, IEnumerable<T> items)
    {
        Guard.NotNull(source, nameof(source));
        Guard.NotNull(items, nameof(items));
        return items.Aggregate(source, (result, item) => result.Push(item));
    }
    /// <summary>Returns a queue after enqueuing each supplied entry in enumeration order.</summary>
    public static IValueQueue<T> EnqueueRange<T>(this IValueQueue<T> source, IEnumerable<T> items)
    {
        Guard.NotNull(source, nameof(source));
        Guard.NotNull(items, nameof(items));
        return items.Aggregate(source, (result, item) => result.Enqueue(item));
    }

    /// <summary>Attempts to obtain the next element without removal; returns false if empty.</summary>
    public static bool TryPeek<T>(this IValueStack<T> source, [MaybeNullWhen(false)] out T value)
    { Guard.NotNull(source, nameof(source)); if (source.IsEmpty) { value = default; return false; } value = source.Peek(); return true; }
    /// <summary>Attempts to obtain the next element without removal; returns false if empty.</summary>
    public static bool TryPeek<T>(this IValueQueue<T> source, [MaybeNullWhen(false)] out T value)
    { Guard.NotNull(source, nameof(source)); if (source.IsEmpty) { value = default; return false; } value = source.Peek(); return true; }
    /// <summary>Attempts to obtain and remove the top element; returns false if empty.</summary>
    public static bool TryPop<T>(this IValueStack<T> source, [MaybeNullWhen(false)] out T value, out IValueStack<T> remainder)
    { Guard.NotNull(source, nameof(source)); remainder = source; if (!source.TryPeek(out value)) return false; remainder = source.Pop(); return true; }
    /// <summary>Attempts to obtain and remove the next element; returns false if empty.</summary>
    public static bool TryDequeue<T>(this IValueQueue<T> source, [MaybeNullWhen(false)] out T value, out IValueQueue<T> remainder)
    { Guard.NotNull(source, nameof(source)); remainder = source; if (!source.TryPeek(out value)) return false; remainder = source.Dequeue(); return true; }
}
