using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Immutive.ValueCollections;

/// <summary>Ordered deque, separate equality domain from lists, stacks and queues.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(SpecializedFactories), nameof(SpecializedFactories.CreateIDeque))]
public interface IValueDeque<T> : IValueSequence<T>, IEquatable<IValueDeque<T>?>
{
    /// <summary>Gets whether the collection is empty.</summary>
    bool IsEmpty { get; }
    /// <summary>Returns the first element without removing it; throws when empty.</summary>
    T PeekFirst();
    /// <summary>Returns the last element without removing it; throws when empty.</summary>
    T PeekLast();
    /// <summary>Returns a deque with the element added at the front.</summary>
    IValueDeque<T> AddFirst(T item);
    /// <summary>Returns a deque with the element added at the back.</summary>
    IValueDeque<T> AddLast(T item);
    /// <summary>Returns a deque without its first element; throws if empty.</summary>
    IValueDeque<T> RemoveFirst();
    /// <summary>Returns a deque without its last element; throws if empty.</summary>
    IValueDeque<T> RemoveLast();
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    IValueDeque<T> Clear();
}

/// <summary>Persistent double-ended queue backed by an immutable list.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(SpecializedFactories), nameof(SpecializedFactories.CreateDeque))]
public sealed class ValueDeque<T> : IValueDeque<T>, IEquatable<ValueDeque<T>>
{
    private readonly ImmutableList<T> items;
    private HashCache hashCache;
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<T> ElementComparer { get; }
    internal ImmutableList<T>.Builder CreateNativeBuilder()=>items.ToBuilder();
    internal static ValueDeque<T> FromImmutable(ImmutableList<T> items,IEqualityComparer<T> comparer)=>new(items,comparer);
    private ValueDeque(ImmutableList<T> items, IEqualityComparer<T> comparer)
    { this.items=items; ElementComparer=comparer; }
    /// <summary>Creates an immutable snapshot from the supplied entries and comparison policies.</summary>
    /// <remarks>An omitted or null comparer inherits an IValueSequence source's comparer, otherwise uses EqualityComparer&lt;T&gt;.Default. Pass the default comparer explicitly to reset the policy.</remarks>
    public ValueDeque(IEnumerable<T> items, IEqualityComparer<T>? comparer = null)
        : this(items.ToImmutableList(), comparer ?? (items as IValueSequence<T>)?.ElementComparer ?? EqualityComparer<T>.Default) { }
    /// <summary>Gets the default-policy empty snapshot.</summary>
    public static ValueDeque<T> Empty {get;}=new(ImmutableList<T>.Empty, EqualityComparer<T>.Default);
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count=>items.Count;
    /// <summary>Gets whether the collection is empty.</summary>
    public bool IsEmpty=>Count==0;
    /// <summary>Returns the first element without removing it; throws when empty.</summary>
    public T PeekFirst()=>IsEmpty?throw new InvalidOperationException("Empty deque."):items[0];
    /// <summary>Returns the last element without removing it; throws when empty.</summary>
    public T PeekLast()=>IsEmpty?throw new InvalidOperationException("Empty deque."):items[Count-1];
    /// <summary>Returns a deque with the element added at the front.</summary>
    public ValueDeque<T> AddFirst(T item)=>new(items.Insert(0,item),ElementComparer);
    /// <summary>Returns a deque with the element added at the back.</summary>
    public ValueDeque<T> AddLast(T item)=>new(items.Add(item),ElementComparer);
    /// <summary>Returns a deque without its first element; throws if empty.</summary>
    public ValueDeque<T> RemoveFirst()=>IsEmpty?throw new InvalidOperationException("Empty deque."):new(items.RemoveAt(0),ElementComparer);
    /// <summary>Returns a deque without its last element; throws if empty.</summary>
    public ValueDeque<T> RemoveLast()=>IsEmpty?throw new InvalidOperationException("Empty deque."):new(items.RemoveAt(Count-1),ElementComparer);
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    public ValueDeque<T> Clear()=>IsEmpty?this:ReferenceEquals(ElementComparer,EqualityComparer<T>.Default)?Empty:new(ImmutableList<T>.Empty,ElementComparer);
    IValueDeque<T> IValueDeque<T>.AddFirst(T item)=>AddFirst(item);
    IValueDeque<T> IValueDeque<T>.AddLast(T item)=>AddLast(item);
    IValueDeque<T> IValueDeque<T>.RemoveFirst()=>RemoveFirst();
    IValueDeque<T> IValueDeque<T>.RemoveLast()=>RemoveLast();
    IValueDeque<T> IValueDeque<T>.Clear()=>Clear();
    /// <summary>Tests equality within the same semantic collection domain and comparer identities.</summary>
    public bool Equals(ValueDeque<T>? other)=>Equals((IValueDeque<T>?)other);
    /// <summary>Tests equality within the same semantic collection domain and comparer identities.</summary>
    public bool Equals(IValueDeque<T>? other)=>other is ValueDeque<T> x && ReferenceEquals(ElementComparer,x.ElementComparer) && ReferenceEquals(items,x.items)||ValueEquality.OrderedEquals(this,other);
    /// <summary>Tests equality within the same semantic collection domain and comparer identities.</summary>
    public override bool Equals(object? obj)=>obj is IValueDeque<T> other&&Equals(other);
    /// <summary>Returns a process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode()=>hashCache.TryGet(out var h)?h:hashCache.Store(ValueEquality.OrderedHash(this));
    /// <summary>Tests value equality, including null.</summary>
    public static bool operator ==(ValueDeque<T>? a,ValueDeque<T>? b)=>object.Equals(a,b);
    /// <summary>Tests value inequality, including null.</summary>
    public static bool operator !=(ValueDeque<T>? a,ValueDeque<T>? b)=>!object.Equals(a,b);
    /// <summary>Returns an enumerator over the current contents in representation order.</summary>
    public ImmutableList<T>.Enumerator GetEnumerator()=>items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator()=>((IEnumerable<T>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator()=>((IEnumerable<T>)items).GetEnumerator();
}

/// <summary>Unordered set-valued multimap. Count is key count; PairCount counts distinct pairs.</summary>
/// <remarks>Every group is a nonempty immutable set using the multimap's ValueComparer instance. Keys use KeyComparer; empty groups are removed.</remarks>
public interface IValueMultiMap<TKey,TValue> : IValueCollection<KeyValuePair<TKey,IValueSet<TValue>>>,
    IReadOnlyDictionary<TKey,IValueSet<TValue>>, IEquatable<IValueMultiMap<TKey,TValue>?> where TKey:notnull
{
    /// <summary>Attempts to retrieve the value set; returns false and null if the key is absent.</summary>
    new bool TryGetValue(TKey key, [MaybeNullWhen(false)] out IValueSet<TValue> value);
    /// <summary>Gets the key equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<TKey> KeyComparer { get; }
    /// <summary>Gets the value equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<TValue> ValueComparer { get; }
    /// <summary>Gets the number of distinct key/value pairs.</summary>
    int PairCount {get;}
    /// <summary>Tests whether the specified key/value pair is present.</summary>
    bool Contains(TKey key,TValue value);
    /// <summary>Returns a multimap with the pair added; duplicates are ignored.</summary>
    IValueMultiMap<TKey,TValue> Add(TKey key,TValue value);
    /// <summary>Returns a snapshot without the specified item, key or pair if present.</summary>
    IValueMultiMap<TKey,TValue> Remove(TKey key,TValue value);
    /// <summary>Returns a snapshot without the key and all associated values.</summary>
    IValueMultiMap<TKey,TValue> RemoveKey(TKey key);
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    IValueMultiMap<TKey,TValue> Clear();
}

/// <summary>Persistent set-valued multimap with distinct pairs and no empty groups.</summary>
public sealed class ValueMultiMap<TKey,TValue> : IValueMultiMap<TKey,TValue>, IEquatable<ValueMultiMap<TKey,TValue>> where TKey:notnull
{
    private readonly ValueDictionary<TKey,IValueSet<TValue>> map;
    private HashCache hashCache;
    /// <summary>Gets the key equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<TKey> KeyComparer => map.KeyComparer;
    /// <summary>Gets the value equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<TValue> ValueComparer { get; }
    internal ValueDictionary<TKey,IValueSet<TValue>> Map=>map;
    internal static ValueMultiMap<TKey,TValue> FromImmutable(ValueDictionary<TKey,IValueSet<TValue>> map,int count,IEqualityComparer<TValue> comparer)=>new(map,count,comparer);
    private ValueMultiMap(ValueDictionary<TKey,IValueSet<TValue>> map,int pairCount,IEqualityComparer<TValue> valueComparer)
    {this.map=map;PairCount=pairCount;ValueComparer=valueComparer;}
    /// <summary>Creates an immutable snapshot from the supplied entries and comparison policies.</summary>
    /// <remarks>Each omitted or null comparer uses the corresponding default equality comparer. This flat-pair constructor does not inherit comparison policies.</remarks>
    public ValueMultiMap(IEnumerable<KeyValuePair<TKey,TValue>> pairs,
        IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null)
    {
        Guard.NotNull(pairs, nameof(pairs));
        ValueComparer=valueComparer??EqualityComparer<TValue>.Default;
        var keys=keyComparer??EqualityComparer<TKey>.Default;
        var groups=new Dictionary<TKey,ImmutableHashSet<TValue>.Builder>(keys);
        int count=0;
        foreach(var (key,value) in pairs)
        {
            if(!groups.TryGetValue(key,out var set))
                groups.Add(key,set=ImmutableHashSet.CreateBuilder<TValue>(ValueComparer));
            if(set.Add(value))count=checked(count+1);
        }
        var result=ImmutableDictionary.CreateBuilder<TKey,IValueSet<TValue>>(keys);
        foreach(var (key,set) in groups)
            result.Add(key,ValueSet<TValue>.FromImmutable(set.ToImmutable()));
        map=ValueDictionary<TKey,IValueSet<TValue>>.FromImmutable(result.ToImmutable());
        PairCount=count;
    }
    /// <summary>Gets the default-policy empty snapshot.</summary>
    public static ValueMultiMap<TKey,TValue> Empty {get;}=new(ValueDictionary<TKey,IValueSet<TValue>>.Empty,0,EqualityComparer<TValue>.Default);
    /// <summary>Gets the number of keys with at least one value.</summary>
    public int Count=>map.Count;
    /// <summary>Gets the number of distinct key/value pairs.</summary>
    public int PairCount{get;}
    /// <summary>Enumerates keys in representation order.</summary>
    public IEnumerable<TKey> Keys=>map.Keys;
    /// <summary>Enumerates associated values in representation order.</summary>
    public IEnumerable<IValueSet<TValue>> Values=>map.Values;
    /// <summary>Gets the value at the specified index or key.</summary>
    public IValueSet<TValue> this[TKey key]=>map[key];
    /// <summary>Tests whether the key is present under the key equality policy.</summary>
    public bool ContainsKey(TKey key)=>map.ContainsKey(key);
    /// <summary>Attempts to retrieve the associated value; returns false if the key is absent.</summary>
    public bool TryGetValue(TKey key,[MaybeNullWhen(false)]out IValueSet<TValue> value)=>map.TryGetValue(key,out value);

#if NETSTANDARD2_0
    bool IReadOnlyDictionary<TKey, IValueSet<TValue>>.TryGetValue(TKey key, out IValueSet<TValue> value)
        => TryGetValue(key, out value!);
#endif
    /// <summary>Tests whether the specified key/value pair is present.</summary>
    public bool Contains(TKey key,TValue value)=>map.TryGetValue(key,out var set)&&set.Contains(value);
    /// <summary>Returns a multimap with the pair added; duplicates are ignored.</summary>
    public ValueMultiMap<TKey,TValue> Add(TKey key,TValue value)
    {
        var set=map.TryGetValue(key,out var found)?found:new ValueSet<TValue>(Array.Empty<TValue>(),ValueComparer);
        if(set.Contains(value))return this;
        return new(map.SetItem(key,set.Add(value)),checked(PairCount+1),ValueComparer);
    }
    /// <summary>Returns a snapshot without the specified item, key or pair if present.</summary>
    public ValueMultiMap<TKey,TValue> Remove(TKey key,TValue value)
    {
        if(!map.TryGetValue(key,out var set)||!set.Contains(value))return this;
        var next=set.Remove(value);
        return new(next.Count==0?map.Remove(key):map.SetItem(key,next),PairCount-1,ValueComparer);
    }
    /// <summary>Returns a snapshot without the key and all associated values.</summary>
    public ValueMultiMap<TKey,TValue> RemoveKey(TKey key)=>map.TryGetValue(key,out var set)?new(map.Remove(key),PairCount-set.Count,ValueComparer):this;
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    public ValueMultiMap<TKey,TValue> Clear()=>Count==0?this:new(map.Clear(),0,ValueComparer);
    IValueMultiMap<TKey,TValue> IValueMultiMap<TKey,TValue>.Add(TKey key,TValue value)=>Add(key,value);
    IValueMultiMap<TKey,TValue> IValueMultiMap<TKey,TValue>.Remove(TKey key,TValue value)=>Remove(key,value);
    IValueMultiMap<TKey,TValue> IValueMultiMap<TKey,TValue>.RemoveKey(TKey key)=>RemoveKey(key);
    IValueMultiMap<TKey,TValue> IValueMultiMap<TKey,TValue>.Clear()=>Clear();
    /// <summary>Tests equality within the same semantic collection domain and comparer identities.</summary>
    public bool Equals(ValueMultiMap<TKey,TValue>? other)=>Equals((IValueMultiMap<TKey,TValue>?)other);
    /// <summary>Tests equality within the same semantic collection domain and comparer identities.</summary>
    public bool Equals(IValueMultiMap<TKey,TValue>? other)
    {
        if(ReferenceEquals(this,other))return true;
        if(other is null||Count!=other.Count||PairCount!=other.PairCount||!ReferenceEquals(KeyComparer,other.KeyComparer)||!ReferenceEquals(ValueComparer,other.ValueComparer))return false;
        foreach(var (key,values) in map)if(!other.TryGetValue(key,out var v)||!values.Equals(v))return false;
        return true;
    }
    /// <summary>Tests equality within the same semantic collection domain and comparer identities.</summary>
    public override bool Equals(object? obj)=>obj is IValueMultiMap<TKey,TValue> other&&Equals(other);
    /// <summary>Returns a process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode()=>hashCache.TryGet(out var h)?h:hashCache.Store(ReferenceEquals(ValueComparer,EqualityComparer<TValue>.Default)?map.GetHashCode():HashCode.Combine(map.GetHashCode(),System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ValueComparer)));
    /// <summary>Tests value equality, including null.</summary>
    public static bool operator ==(ValueMultiMap<TKey,TValue>? a,ValueMultiMap<TKey,TValue>? b)=>object.Equals(a,b);
    /// <summary>Tests value inequality, including null.</summary>
    public static bool operator !=(ValueMultiMap<TKey,TValue>? a,ValueMultiMap<TKey,TValue>? b)=>!object.Equals(a,b);
    /// <summary>Returns an enumerator over the current contents in representation order.</summary>
    public IEnumerator<KeyValuePair<TKey,IValueSet<TValue>>> GetEnumerator()=>((IEnumerable<KeyValuePair<TKey,IValueSet<TValue>>>)map).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator()=>GetEnumerator();
}

/// <summary>Priority and FIFO tie order are part of value identity; lower priorities dequeue first.</summary>
/// <remarks>Enumeration follows dequeue order. Equivalent priorities retain the first priority as their representative until the bucket becomes empty, preserving enqueue order within the bucket.</remarks>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(SpecializedFactories), nameof(SpecializedFactories.CreateIPriorityQueue))]
public interface IValuePriorityQueue<TElement,TPriority> : IValueCollection<(TElement Element,TPriority Priority)>,
    IEquatable<IValuePriorityQueue<TElement,TPriority>?> where TPriority:notnull
{
    /// <summary>Gets the priority ordering policy; its reference identity participates in value equality.</summary>
    IComparer<TPriority> OrderingComparer { get; }
    /// <summary>Gets the priority equality policy; it must agree with priority ordering.</summary>
    IEqualityComparer<TPriority> PriorityComparer { get; }
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    IEqualityComparer<TElement> ElementComparer { get; }
    /// <summary>Gets whether the collection is empty.</summary>
    bool IsEmpty {get;}
    /// <summary>Returns the next element without removing it; throws when empty.</summary>
    (TElement Element,TPriority Priority) Peek();
    /// <summary>Enqueues the element, preserving FIFO order and the representative priority of any existing equivalent-priority bucket.</summary>
    IValuePriorityQueue<TElement,TPriority> Enqueue(TElement element,TPriority priority);
    /// <summary>Returns a queue with the next entry removed; throws if empty.</summary>
    IValuePriorityQueue<TElement,TPriority> Dequeue();
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    IValuePriorityQueue<TElement,TPriority> Clear();
}

/// <summary>Persistent sorted priority queue with immutable FIFO buckets; duplicates are retained.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(SpecializedFactories), nameof(SpecializedFactories.CreatePriorityQueue))]
public sealed class ValuePriorityQueue<TElement,TPriority> : IValuePriorityQueue<TElement,TPriority>,
    IEquatable<ValuePriorityQueue<TElement,TPriority>> where TPriority:notnull
{
    private readonly ImmutableSortedDictionary<TPriority,ValueQueue<TElement>> buckets;
    private HashCache hashCache;
    /// <summary>Gets the priority ordering policy; its reference identity participates in value equality.</summary>
    public IComparer<TPriority> OrderingComparer => buckets.KeyComparer;
    /// <summary>Gets the priority equality policy; it must agree with priority ordering.</summary>
    public IEqualityComparer<TPriority> PriorityComparer { get; }
    /// <summary>Gets the element equality policy, whose reference identity participates in value equality.</summary>
    public IEqualityComparer<TElement> ElementComparer { get; }
    internal ImmutableSortedDictionary<TPriority,ValueQueue<TElement>>.Builder CreateNativeBuilder()=>buckets.ToBuilder();
    internal static ValuePriorityQueue<TElement,TPriority> FromImmutable(ImmutableSortedDictionary<TPriority,ValueQueue<TElement>> buckets,int count,
        IEqualityComparer<TPriority> priorityComparer,IEqualityComparer<TElement> elementComparer)=>new(buckets,count,priorityComparer,elementComparer);
    private ValuePriorityQueue(ImmutableSortedDictionary<TPriority,ValueQueue<TElement>> buckets,int count,
        IEqualityComparer<TPriority> priorityComparer,IEqualityComparer<TElement> elementComparer)
    {this.buckets=buckets;Count=count;PriorityComparer=priorityComparer;ElementComparer=elementComparer;}
    /// <summary>Creates an immutable snapshot from the supplied entries and comparison policies.</summary>
    /// <remarks>Each omitted or null policy inherits from a matching IValuePriorityQueue source, otherwise uses its default. Custom priority equality requires an explicit or inherited compatible ordering comparer.</remarks>
    public ValuePriorityQueue(IEnumerable<(TElement Element,TPriority Priority)> entries,
        IComparer<TPriority>? orderingComparer = null, IEqualityComparer<TPriority>? priorityComparer = null,
        IEqualityComparer<TElement>? elementComparer = null)
    {
        Guard.NotNull(entries, nameof(entries));
        var source=entries as IValuePriorityQueue<TElement,TPriority>;
        PriorityComparer=priorityComparer??source?.PriorityComparer??EqualityComparer<TPriority>.Default;
        ElementComparer=elementComparer??source?.ElementComparer??EqualityComparer<TElement>.Default;
        var order=Sorting<TPriority>.Resolve(orderingComparer??source?.OrderingComparer,PriorityComparer);
        // Share a compatible immutable source; otherwise buffer each FIFO bucket
        // and freeze it once rather than allocating a snapshot for every entry.
        if(entries is ValuePriorityQueue<TElement,TPriority> existing &&
            ReferenceEquals(order,existing.OrderingComparer) &&
            ReferenceEquals(PriorityComparer,existing.PriorityComparer) &&
            ReferenceEquals(ElementComparer,existing.ElementComparer))
        { buckets=existing.buckets;Count=existing.Count;return; }
        var groups=new SortedDictionary<TPriority,(TPriority Representative,List<TElement> Elements)>(order);
        int count=0;
        foreach(var (element,priority) in entries)
        {
            if(!groups.TryGetValue(priority,out var group))
            {
                group=(priority,new List<TElement>());
                groups.Add(priority,group);
            }
            else Sorting<TPriority>.RequireSame(priority,group.Representative,PriorityComparer);
            group.Elements.Add(element);
            count=checked(count+1);
        }
        var result=ImmutableSortedDictionary.CreateBuilder<TPriority,ValueQueue<TElement>>(order);
        foreach(var (_,group) in groups)
            result.Add(group.Representative,new ValueQueue<TElement>(group.Elements,ElementComparer));
        buckets=result.ToImmutable();Count=count;
    }
    /// <summary>Gets the default-policy empty snapshot.</summary>
    public static ValuePriorityQueue<TElement,TPriority> Empty {get;}=
        new(ImmutableSortedDictionary.Create<TPriority,ValueQueue<TElement>>(Sorting<TPriority>.Default),0,
            EqualityComparer<TPriority>.Default,EqualityComparer<TElement>.Default);
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count{get;}
    /// <summary>Gets whether the collection is empty.</summary>
    public bool IsEmpty=>Count==0;
    private KeyValuePair<TPriority,ValueQueue<TElement>> First()=>IsEmpty?throw new InvalidOperationException("Empty priority queue."):buckets.First();
    /// <summary>Returns the next element without removing it; throws when empty.</summary>
    public (TElement Element,TPriority Priority) Peek(){var pair=First();return(pair.Value.Peek(),pair.Key);}
    /// <summary>Enqueues the element, preserving FIFO order and the representative priority of any existing equivalent-priority bucket.</summary>
    public ValuePriorityQueue<TElement,TPriority> Enqueue(TElement element,TPriority priority)
    {
        if(buckets.TryGetKey(priority,out var actual))
        {
            Sorting<TPriority>.RequireSame(priority,actual,PriorityComparer);
            priority=actual;
        }
        var queue=buckets.TryGetValue(priority,out var q)?q:new ValueQueue<TElement>(Array.Empty<TElement>(),ElementComparer);
        return new(buckets.SetItem(priority,queue.Enqueue(element)),checked(Count+1),PriorityComparer,ElementComparer);
    }
    /// <summary>Returns a queue with the next entry removed; throws if empty.</summary>
    public ValuePriorityQueue<TElement,TPriority> Dequeue()
    {
        var pair=First();var q=pair.Value.Dequeue();
        return new(q.IsEmpty?buckets.Remove(pair.Key):buckets.SetItem(pair.Key,q),Count-1,PriorityComparer,ElementComparer);
    }
    /// <summary>Returns an empty snapshot retaining comparison policies.</summary>
    public ValuePriorityQueue<TElement,TPriority> Clear()=>IsEmpty?this:new(buckets.Clear(),0,PriorityComparer,ElementComparer);
    IValuePriorityQueue<TElement,TPriority> IValuePriorityQueue<TElement,TPriority>.Enqueue(TElement element,TPriority priority)=>Enqueue(element,priority);
    IValuePriorityQueue<TElement,TPriority> IValuePriorityQueue<TElement,TPriority>.Dequeue()=>Dequeue();
    IValuePriorityQueue<TElement,TPriority> IValuePriorityQueue<TElement,TPriority>.Clear()=>Clear();
    /// <summary>Tests equality within the same semantic collection domain and comparer identities.</summary>
    public bool Equals(ValuePriorityQueue<TElement,TPriority>? other)=>Equals((IValuePriorityQueue<TElement,TPriority>?)other);
    /// <summary>Tests equality within the same semantic collection domain and comparer identities.</summary>
    public bool Equals(IValuePriorityQueue<TElement,TPriority>? other)
    {
        if(ReferenceEquals(this,other))return true;
        if(other is null||Count!=other.Count||!ReferenceEquals(OrderingComparer,other.OrderingComparer)||
            !ReferenceEquals(PriorityComparer,other.PriorityComparer)||!ReferenceEquals(ElementComparer,other.ElementComparer))return false;
        using var a=GetEnumerator();using var b=other.GetEnumerator();
        while(a.MoveNext())
            if(!b.MoveNext()||!PriorityComparer.Equals(a.Current.Priority,b.Current.Priority)||
                !ElementComparer.Equals(a.Current.Element,b.Current.Element))return false;
        return !b.MoveNext();
    }
    /// <summary>Tests equality within the same semantic collection domain and comparer identities.</summary>
    public override bool Equals(object? obj)=>obj is IValuePriorityQueue<TElement,TPriority> other&&Equals(other);
    /// <summary>Returns a process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode()
    {
        if(hashCache.TryGet(out var h))return h;
        var hash=new HashCode();hash.Add(Count);
        hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(OrderingComparer));
        hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(PriorityComparer));
        hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ElementComparer));
        foreach(var (element,priority) in this)
        {
            hash.Add(element is null ? 0 : ElementComparer.GetHashCode(element));
            hash.Add(priority is null ? 0 : PriorityComparer.GetHashCode(priority));
        }
        return hashCache.Store(hash.ToHashCode());
    }
    /// <summary>Tests value equality, including null.</summary>
    public static bool operator ==(ValuePriorityQueue<TElement,TPriority>? a,ValuePriorityQueue<TElement,TPriority>? b)=>object.Equals(a,b);
    /// <summary>Tests value inequality, including null.</summary>
    public static bool operator !=(ValuePriorityQueue<TElement,TPriority>? a,ValuePriorityQueue<TElement,TPriority>? b)=>!object.Equals(a,b);
    /// <summary>Returns an enumerator over the current contents in representation order.</summary>
    public IEnumerator<(TElement Element,TPriority Priority)> GetEnumerator()
    {foreach(var (priority,queue) in buckets)foreach(var element in queue)yield return(element,priority);}
    IEnumerator IEnumerable.GetEnumerator()=>GetEnumerator();
}

/// <summary>Collection-expression factories for deque and priority queue domains.</summary>
public static class SpecializedFactories
{
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueDeque<T> CreateDeque<T>(ReadOnlySpan<T> values)=>values.IsEmpty?ValueDeque<T>.Empty:new(values.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static IValueDeque<T> CreateIDeque<T>(ReadOnlySpan<T> values)=>CreateDeque(values);
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static IValuePriorityQueue<TElement,TPriority> CreateIPriorityQueue<TElement,TPriority>(ReadOnlySpan<(TElement Element,TPriority Priority)> values) where TPriority:notnull
        =>CreatePriorityQueue(values);
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValuePriorityQueue<TElement,TPriority> CreatePriorityQueue<TElement,TPriority>(ReadOnlySpan<(TElement Element,TPriority Priority)> values) where TPriority:notnull
        =>values.IsEmpty?ValuePriorityQueue<TElement,TPriority>.Empty:new(values.ToArray());
}
