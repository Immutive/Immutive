using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Immutive.ValueCollections;

/// <summary>Thread-confined native deque builder; Build freezes a snapshot without invalidating prior values.</summary>
public sealed class ValueDequeBuilder<T>
{
    private readonly ImmutableList<T>.Builder items;
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<T> ElementComparer {get;}
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValueDequeBuilder():this(ValueDeque<T>.Empty){}
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValueDequeBuilder(IValueDeque<T> value)
    {
        Guard.NotNull(value, nameof(value));
        ElementComparer=value.ElementComparer;
        items=value is ValueDeque<T> deque?deque.CreateNativeBuilder():value.ToImmutableList().ToBuilder();
    }
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count=>items.Count;
    /// <summary>Inserts the element at the front.</summary>
    public void AddFirst(T item)=>items.Insert(0,item);
    /// <summary>Appends the element at the back.</summary>
    public void AddLast(T item)=>items.Add(item);
    /// <summary>Removes and returns the first element; throws if empty.</summary>
    public T RemoveFirst(){if(Count==0)throw new InvalidOperationException("Empty deque.");var item=items[0];items.RemoveAt(0);return item;}
    /// <summary>Removes and returns the last element; throws if empty.</summary>
    public T RemoveLast(){if(Count==0)throw new InvalidOperationException("Empty deque.");int i=Count-1;var item=items[i];items.RemoveAt(i);return item;}
    /// <summary>Removes all contents without changing comparison policies.</summary>
    public void Clear()=>items.Clear();
    /// <summary>Creates an immutable snapshot; later edits do not affect prior snapshots.</summary>
    public ValueDeque<T> Build()=>ValueDeque<T>.FromImmutable(items.ToImmutable(),ElementComparer);
}

/// <summary>Thread-confined multimap builder; only edited key groups are thawed and frozen.</summary>
public sealed class ValueMultiMapBuilder<TKey,TValue> where TKey:notnull
{
    private readonly ImmutableDictionary<TKey,IValueSet<TValue>>.Builder groups;
    private readonly Dictionary<TKey,ImmutableHashSet<TValue>.Builder> edited;
    /// <summary>Gets the key equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<TKey> KeyComparer {get;}
    /// <summary>Gets the value equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<TValue> ValueComparer {get;}
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValueMultiMapBuilder():this(ValueMultiMap<TKey,TValue>.Empty){}
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    /// <remarks>The key comparer must not be null. An omitted or null value comparer uses EqualityComparer&lt;TValue&gt;.Default.</remarks>
    public ValueMultiMapBuilder(IEqualityComparer<TKey> keyComparer,IEqualityComparer<TValue>? valueComparer=null)
        :this(new ValueMultiMap<TKey,TValue>([],keyComparer??throw new ArgumentNullException(nameof(keyComparer)),valueComparer)){}
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValueMultiMapBuilder(IValueMultiMap<TKey,TValue> value)
    {
        Guard.NotNull(value, nameof(value));
        KeyComparer=value.KeyComparer;ValueComparer=value.ValueComparer;PairCount=value.PairCount;
        groups=value is ValueMultiMap<TKey,TValue> concrete?concrete.Map.CreateNativeBuilder():
            ImmutableDictionary.Create<TKey,IValueSet<TValue>>(KeyComparer).AddRange(value).ToBuilder();
        edited=new(KeyComparer);
    }
    // Dirty groups stay in the edit table until Build. New groups need no
    // placeholder in the outer immutable map. Count is tracked independently.
    private int? count;
    /// <summary>Gets the number of keys with at least one value.</summary>
    public int Count=>count??groups.Count;
    /// <summary>Gets the number of distinct key/value pairs.</summary>
    public int PairCount {get;private set;}
    private ImmutableHashSet<TValue>.Builder GetGroup(TKey key)
    {
        if(edited.TryGetValue(key,out var group))return group;
        if(groups.TryGetValue(key,out var old))
            group=old is ValueSet<TValue> set?set.CreateNativeBuilder():ImmutableHashSet.Create<TValue>(ValueComparer).Union(old).ToBuilder();
        else group=ImmutableHashSet.CreateBuilder<TValue>(ValueComparer);
        edited.Add(key,group);return group;
    }
    /// <summary>Adds a distinct key/value pair; duplicates are ignored.</summary>
    /// <exception cref="OverflowException">A new pair would exceed Int32.MaxValue. The contents remain unchanged.</exception>
    public void Add(TKey key,TValue item)
    {
        var group=GetGroup(key);
        if(PairCount==int.MaxValue)
        {
            if(group.Contains(item))return;
            throw new OverflowException("PairCount would exceed Int32.MaxValue.");
        }
        bool empty=group.Count==0;
        if(group.Add(item)){PairCount=checked(PairCount+1);if(empty)count=checked(Count+1);}
    }
    /// <summary>Removes the specified item, key or pair if present.</summary>
    public void Remove(TKey key,TValue item)
    {
        var group=GetGroup(key);
        if(group.Remove(item)){PairCount--;if(group.Count==0)count=Count-1;}
    }
    /// <summary>Removes the key and all associated values.</summary>
    public void RemoveKey(TKey key)
    {
        var group=GetGroup(key);
        if(group.Count==0)return;
        PairCount-=group.Count;group.Clear();count=Count-1;
    }
    /// <summary>Removes all contents without changing comparison policies.</summary>
    public void Clear(){groups.Clear();edited.Clear();count=0;PairCount=0;}
    /// <summary>Creates an immutable snapshot; later edits do not affect prior snapshots.</summary>
    public ValueMultiMap<TKey,TValue> Build()
    {
        foreach(var (key,group) in edited)
        {
            if(group.Count==0)groups.Remove(key);
            else groups[key]=ValueSet<TValue>.FromImmutable(group.ToImmutable());
        }
        edited.Clear();count=null;
        return ValueMultiMap<TKey,TValue>.FromImmutable(ValueDictionary<TKey,IValueSet<TValue>>.FromImmutable(groups.ToImmutable()),PairCount,ValueComparer);
    }
}

/// <summary>Thread-confined priority queue builder; edits the outer tree in place and preserves immutable FIFO buckets.</summary>
public sealed class ValuePriorityQueueBuilder<TElement,TPriority> where TPriority:notnull
{
    private readonly ImmutableSortedDictionary<TPriority,ValueQueue<TElement>>.Builder buckets;
    /// <summary>Gets the priority ordering policy; its reference identity participates in value equality.</summary>
    public IComparer<TPriority> OrderingComparer=>buckets.KeyComparer;
    /// <summary>Gets the priority equality policy; it must agree with priority ordering.</summary>
    public IEqualityComparer<TPriority> PriorityComparer {get;}
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<TElement> ElementComparer {get;}
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValuePriorityQueueBuilder():this(ValuePriorityQueue<TElement,TPriority>.Empty){}
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    /// <remarks>The ordering comparer must not be null. Omitted or null equality comparers use their defaults.</remarks>
    public ValuePriorityQueueBuilder(IComparer<TPriority> orderingComparer,IEqualityComparer<TPriority>? priorityComparer=null,IEqualityComparer<TElement>? elementComparer=null)
        :this(new ValuePriorityQueue<TElement,TPriority>([],orderingComparer??throw new ArgumentNullException(nameof(orderingComparer)),priorityComparer,elementComparer)){}
    /// <summary>Creates a thread-confined builder using the selected policy or immutable source snapshot.</summary>
    public ValuePriorityQueueBuilder(IValuePriorityQueue<TElement,TPriority> value)
    {
        Guard.NotNull(value, nameof(value));
        PriorityComparer=value.PriorityComparer;ElementComparer=value.ElementComparer;Count=value.Count;
        var queue=value as ValuePriorityQueue<TElement,TPriority>??new ValuePriorityQueue<TElement,TPriority>(value);
        buckets=queue.CreateNativeBuilder();
    }
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count{get;private set;}
    /// <summary>Enqueues the element, preserving FIFO order and the representative priority of any existing equivalent-priority bucket.</summary>
    /// <exception cref="OverflowException">The entry count would exceed Int32.MaxValue. The contents remain unchanged.</exception>
    public void Enqueue(TElement element,TPriority priority)
    {
        if(buckets.TryGetKey(priority,out var actual))
        {
            Sorting<TPriority>.RequireSame(priority,actual,PriorityComparer);
            priority=actual;
        }
        var queue=buckets.TryGetValue(priority,out var q)?q:new ValueQueue<TElement>(Array.Empty<TElement>(),ElementComparer);
        int nextCount=checked(Count+1);
        buckets[priority]=queue.Enqueue(element);Count=nextCount;
    }
    /// <summary>Removes and returns the next entry; throws if empty.</summary>
    public (TElement Element,TPriority Priority) Dequeue()
    {
        if(Count==0)throw new InvalidOperationException("Empty priority queue.");
        var pair=buckets.First();var item=(pair.Value.Peek(),pair.Key);var next=pair.Value.Dequeue();
        if(next.IsEmpty)buckets.Remove(pair.Key);else buckets[pair.Key]=next;
        Count--;return item;
    }
    /// <summary>Removes all contents without changing comparison policies.</summary>
    public void Clear(){buckets.Clear();Count=0;}
    /// <summary>Creates an immutable snapshot; later edits do not affect prior snapshots.</summary>
    public ValuePriorityQueue<TElement,TPriority> Build()=>ValuePriorityQueue<TElement,TPriority>.FromImmutable(buckets.ToImmutable(),Count,PriorityComparer,ElementComparer);
}

/// <summary>Construction, bulk updates and nonthrowing end operations for specialized value collections.</summary>
/// <remarks>Omitted or null optional comparison policies inherit supported source policies; required comparer arguments must not be null.</remarks>
public static class SpecializedExtensions
{
    /// <summary>Returns the first element and remaining deque without mutation; returns false if empty.</summary>
    public static bool TryRemoveFirst<T>(this IValueDeque<T> value,[MaybeNullWhen(false)] out T item,out IValueDeque<T> rest)
    { Guard.NotNull(value, nameof(value));if(value.IsEmpty){item=default;rest=value;return false;}item=value.PeekFirst();rest=value.RemoveFirst();return true; }
    /// <summary>Returns the last element and remaining deque without mutation; returns false if empty.</summary>
    public static bool TryRemoveLast<T>(this IValueDeque<T> value,[MaybeNullWhen(false)] out T item,out IValueDeque<T> rest)
    { Guard.NotNull(value, nameof(value));if(value.IsEmpty){item=default;rest=value;return false;}item=value.PeekLast();rest=value.RemoveLast();return true; }
    /// <summary>Returns the next element, its priority, and the remaining queue; when empty, returns false with default element and priority and the original queue.</summary>
    public static bool TryDequeue<E,P>(this IValuePriorityQueue<E,P> value,
        [MaybeNullWhen(false)] out E element, [MaybeNullWhen(false)] out P priority,
        out IValuePriorityQueue<E,P> rest) where P:notnull
    {
        Guard.NotNull(value, nameof(value));
        if (value.IsEmpty) { element = default; priority = default; rest = value; return false; }
        (element, priority) = value.Peek();
        rest = value.Dequeue();
        return true;
    }
    /// <summary>Returns a multimap containing the supplied pairs; duplicate pairs are ignored.</summary>
    public static IValueMultiMap<K,V> AddRange<K,V>(this IValueMultiMap<K,V> value,IEnumerable<KeyValuePair<K,V>> pairs) where K:notnull
    { Guard.NotNull(value, nameof(value));Guard.NotNull(pairs, nameof(pairs));var b=value.ToBuilder();foreach(var (k,v) in pairs)b.Add(k,v);return b.Build(); }
    /// <summary>Returns a queue after enqueuing each supplied entry in enumeration order.</summary>
    public static IValuePriorityQueue<E,P> EnqueueRange<E,P>(this IValuePriorityQueue<E,P> value,IEnumerable<(E Element,P Priority)> entries) where P:notnull
    { Guard.NotNull(value, nameof(value));Guard.NotNull(entries, nameof(entries));var b=value.ToBuilder();foreach(var (e,p) in entries)b.Enqueue(e,p);return b.Build(); }
    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueDeque<T> ToValueDeque<T>(this IEnumerable<T> source)=>source as ValueDeque<T>??new(source);
    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValueDeque<T> ToValueDeque<T>(this IEnumerable<T> source,IEqualityComparer<T> comparer)
    {
        Guard.NotNull(comparer, nameof(comparer));
        return source is ValueDeque<T> same && ReferenceEquals(same.ElementComparer,comparer)?same:new(source,comparer);
    }
    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    /// <remarks>Omitted or null comparers use their defaults; this flat-pair overload does not inherit source policies.</remarks>
    public static ValueMultiMap<TKey,TValue> ToValueMultiMap<TKey,TValue>(this IEnumerable<KeyValuePair<TKey,TValue>> pairs,IEqualityComparer<TKey>? keyComparer=null,IEqualityComparer<TValue>? valueComparer=null) where TKey:notnull=>new(pairs,keyComparer,valueComparer);
    /// <summary>Converts a multimap without nesting its value sets, preserving each omitted or null comparison policy.</summary>
    public static ValueMultiMap<TKey,TValue> ToValueMultiMap<TKey,TValue>(this IValueMultiMap<TKey,TValue> source,
        IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null) where TKey:notnull
    {
        Guard.NotNull(source, nameof(source));
        keyComparer ??= source.KeyComparer;
        valueComparer ??= source.ValueComparer;
        if (source is ValueMultiMap<TKey,TValue> same && ReferenceEquals(keyComparer, same.KeyComparer) &&
            ReferenceEquals(valueComparer, same.ValueComparer)) return same;
        return new(Flatten(), keyComparer, valueComparer);

        IEnumerable<KeyValuePair<TKey,TValue>> Flatten()
        {
            foreach (var (key, values) in source)
                foreach (var value in values)
                    yield return new(key, value);
        }
    }

    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValuePriorityQueue<TElement,TPriority> ToValuePriorityQueue<TElement,TPriority>(this IEnumerable<(TElement Element,TPriority Priority)> source) where TPriority:notnull=>source as ValuePriorityQueue<TElement,TPriority>??new(source);
    /// <summary>Creates or reuses an immutable snapshot in the requested representation with applicable comparison policies.</summary>
    public static ValuePriorityQueue<TElement,TPriority> ToValuePriorityQueue<TElement,TPriority>(this IEnumerable<(TElement Element,TPriority Priority)> source,IComparer<TPriority> orderingComparer,IEqualityComparer<TPriority>? priorityComparer=null,IEqualityComparer<TElement>? elementComparer=null) where TPriority:notnull
    {
        Guard.NotNull(orderingComparer, nameof(orderingComparer));
        return new(source,orderingComparer,priorityComparer,elementComparer);
    }
    /// <summary>Creates a thread-confined builder preserving source policies and supported storage.</summary>
    public static ValueDequeBuilder<T> ToBuilder<T>(this IValueDeque<T> value)=>new(value);
    /// <summary>Creates a thread-confined builder preserving source policies and supported storage.</summary>
    public static ValueMultiMapBuilder<TKey,TValue> ToBuilder<TKey,TValue>(this IValueMultiMap<TKey,TValue> value) where TKey:notnull=>new(value);
    /// <summary>Creates a thread-confined builder preserving source policies and supported storage.</summary>
    public static ValuePriorityQueueBuilder<TElement,TPriority> ToBuilder<TElement,TPriority>(this IValuePriorityQueue<TElement,TPriority> value) where TPriority:notnull=>new(value);
}
