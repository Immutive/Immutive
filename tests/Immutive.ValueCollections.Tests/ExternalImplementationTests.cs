using System.Collections;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class ExternalImplementationTests
{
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
