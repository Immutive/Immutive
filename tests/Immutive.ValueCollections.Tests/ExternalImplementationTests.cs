using System.Collections;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class ExternalImplementationTests
{
    private sealed class ExternalOrderedMap<K,V>(IValueOrderedDictionary<K,V> inner) : IValueOrderedDictionary<K,V> where K:notnull
    {
        public IEqualityComparer<K> KeyComparer=>inner.KeyComparer;
        public IEqualityComparer<V> ValueComparer=>inner.ValueComparer;
        public int Count=>inner.Count;
        public IEnumerable<K> Keys=>inner.Keys;
        public IEnumerable<V> Values=>inner.Values;
        public V this[K key]=>inner[key];
        public bool ContainsKey(K key)=>inner.ContainsKey(key);
        public bool TryGetValue(K key,[System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out V value)=>inner.TryGetValue(key,out value);
        public KeyValuePair<K,V> GetAt(int index)=>inner.GetAt(index);
        public IValueOrderedDictionary<K,V> Add(K key,V value)=>new ExternalOrderedMap<K,V>(inner.Add(key,value));
        public IValueOrderedDictionary<K,V> Insert(int index,K key,V value)=>new ExternalOrderedMap<K,V>(inner.Insert(index,key,value));
        public IValueOrderedDictionary<K,V> SetItem(K key,V value)=>new ExternalOrderedMap<K,V>(inner.SetItem(key,value));
        public IValueOrderedDictionary<K,V> Remove(K key)=>new ExternalOrderedMap<K,V>(inner.Remove(key));
        public IValueOrderedDictionary<K,V> RemoveAt(int index)=>new ExternalOrderedMap<K,V>(inner.RemoveAt(index));
        public IValueOrderedDictionary<K,V> Clear()=>new ExternalOrderedMap<K,V>(inner.Clear());
        public bool Equals(IValueOrderedDictionary<K,V>? other)=>ValueEquality.OrderedDictionaryEquals(this,other);
        public override bool Equals(object? other)=>other is IValueOrderedDictionary<K,V> map&&Equals(map);
        public override int GetHashCode()=>ValueEquality.OrderedDictionaryHash(this);
        public IEnumerator<KeyValuePair<K,V>> GetEnumerator()=>inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator()=>GetEnumerator();
    }

    [Fact]
    public void External_ordered_domain_preserves_both_policies_and_order()
    {
        var policy=StringComparer.OrdinalIgnoreCase;
        IValueOrderedDictionary<string,string> original=new ValueOrderedDictionary<string,string>([new("B","X"),new("a","Y")],policy,policy);
        IValueOrderedDictionary<string,string> external=new ExternalOrderedMap<string,string>(original);
        var converted=external.ToValueOrderedDictionary();
        Assert.Same(policy,converted.KeyComparer);
        Assert.Same(policy,converted.ValueComparer);
        Assert.Equal(original.GetAt(0),converted.GetAt(0));
        Assert.True(original.Equals(external));
        Assert.True(external.Equals(original));
        Assert.True(external.Equals(converted));
        Assert.Equal(original.GetHashCode(),external.GetHashCode());
        Assert.Equal(external.GetHashCode(),converted.GetHashCode());
        Assert.Equal("X",converted["b"]);
        Assert.Equal(external,external.ToBuilder().Build());
        Assert.False(object.Equals(external,external.ToValueDictionary()));
        Assert.Same(policy,external.Clear().ToValueOrderedDictionary().KeyComparer);
    }

    [Fact]
    public void Distinct_domains_do_not_compare_equal_even_when_empty()
    {
        object[] collections=[ValueArray<int>.Empty,ValueList<int>.Empty,ValueStack<int>.Empty,
            ValueQueue<int>.Empty,ValueDeque<int>.Empty,ValueSet<int>.Empty,ValueHashSet<int>.Empty,
            ValueSortedSet<int>.Empty,ValueFrozenSet<int>.Empty,ValueDictionary<int,int>.Empty,
            ValueHashDictionary<int,int>.Empty,ValueSortedDictionary<int,int>.Empty,
            ValueSortedArrayDictionary<int,int>.Empty,ValueFrozenDictionary<int,int>.Empty,
            ValueOrderedDictionary<int,int>.Empty,ValueMultiMap<int,int>.Empty,ValuePriorityQueue<int,int>.Empty];
        int[] domains=[0,0,1,2,3,4,4,4,4,5,5,5,5,5,6,7,8];
        for(int i=0;i<collections.Length;i++)
        for(int j=0;j<collections.Length;j++)
        {
            bool equal=domains[i]==domains[j];
            Assert.Equal(equal,object.Equals(collections[i],collections[j]));
            if(equal)Assert.Equal(collections[i].GetHashCode(),collections[j].GetHashCode());
        }
    }
}
