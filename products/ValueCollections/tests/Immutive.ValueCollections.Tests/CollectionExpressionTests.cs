using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class CollectionExpressionTests
{
    [Fact]
    public void Concrete_and_interface_targets_have_correct_values()
    {
        ValueArray<int> a = [1, 2];
        ValueList<int> b = [.. a, 3];
        IValueList<int> list = [1, 2];
        Assert.Equal(new[] {1,2,3}, b.ToArray());
        Assert.True(a.Equals(list));
        Assert.IsType<ValueArray<int>>(list);
        ValueStack<int> stack = [1,2];
        IValueStack<int> s = [1,2];
        ValueQueue<int> queue = [1,2];
        IValueQueue<int> q = [1,2];
        Assert.Equal(1, stack.Peek()); Assert.Equal(1, queue.Peek());
        Assert.True(stack.Equals(s)); Assert.True(queue.Equals(q));
        ValueSet<int> set = [1,2,1];
        ValueHashSet<int> hash = [2,1];
        ValueSortedSet<int> sorted = [2,1];
        ValueFrozenSet<int> frozen = [2,1];
        IValueSet<int> i = [2,1];
        foreach (var x in new IValueSet<int>[] {hash,sorted,frozen,i}) Assert.True(set.Equals(x));
        ValueArray<int> empty = [];
        Assert.Same(ValueArray<int>.Empty,empty);
    }

    [Fact]
    public void Map_targets_support_pairs_and_spreads()
    {
        KeyValuePair<string,int> a = new("a",1), b = new("b",2);
        ValueDictionary<string,int> p = [a,b];
        ValueHashDictionary<string,int> h = [b,a];
        ValueSortedDictionary<string,int> s = [b,a];
        ValueSortedArrayDictionary<string,int> sa = [b,a];
        ValueFrozenDictionary<string,int> f = [.. p];
        IValueDictionary<string,int> i = [a,b];
        foreach(var x in new IValueDictionary<string,int>[] {h,s,sa,f,i}) Assert.True(p.Equals(x));
        ValueOrderedDictionary<string,int> o = [b,a];
        IValueOrderedDictionary<string,int> io = [b,a];
        Assert.True(o.Equals(io)); Assert.Equal("b",o.GetAt(0).Key);
    }
}
