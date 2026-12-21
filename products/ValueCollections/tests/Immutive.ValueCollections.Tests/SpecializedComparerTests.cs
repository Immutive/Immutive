using Xunit;
namespace Immutive.ValueCollections.Tests;

public sealed class SpecializedComparerTests
{
    private static readonly StringComparer Policy=StringComparer.OrdinalIgnoreCase;
    [Fact]
    public void Multimap_equality_and_clear_preserve_both_policies()
    {
        var a=new ValueMultiMap<string,string>([new("A","X"),new("a","x"),new("B","Y")],Policy,Policy);
        var b=new ValueMultiMap<string,string>([new("b","y"),new("a","x")],Policy,Policy);
        Assert.Equal(2,a.Count);Assert.Equal(2,a.PairCount);Assert.Equal(a,b);Assert.Equal(a.GetHashCode(),b.GetHashCode());
        Assert.True(a.Contains("a","x"));Assert.False(a.Equals(new ValueMultiMap<string,string>([new("A","X"),new("B","Y")])));
        var cleared=a.Clear();Assert.Same(Policy,cleared.KeyComparer);Assert.Same(Policy,cleared.ValueComparer);Assert.NotEqual(cleared,ValueMultiMap<string,string>.Empty);
        var builder=a.ToBuilder();var old=builder.Build();builder.Remove("a","X");Assert.False(builder.Build().ContainsKey("a"));Assert.True(old.Contains("a","x"));
    }

    [Theory]
    [InlineData(31)]
    [InlineData(99)]
    public void Randomized_multimap_matches_reference(int seed)
    {
        var r=new Random(seed);
        var model=new Dictionary<string,HashSet<string>>(Policy);
        var map=new ValueMultiMap<string,string>([],Policy,Policy);
        for(int i=0;i<250;i++)
        {
            string key=((char)('a'+r.Next(8))).ToString();
            string value=((char)('A'+r.Next(5))).ToString();
            if(r.Next(2)==0){if(!model.TryGetValue(key,out var set))model[key]=set=new(Policy);set.Add(value);map=map.Add(key.ToUpperInvariant(),value.ToLowerInvariant());}
            else{if(model.TryGetValue(key,out var set)){set.Remove(value);if(set.Count==0)model.Remove(key);}map=map.Remove(key,value);}
            Assert.Equal(model.Count,map.Count);Assert.Equal(model.Values.Sum(x=>x.Count),map.PairCount);
            foreach(var (k,v) in model)Assert.True(map[k].SetEquals(v));
            var copy=new ValueMultiMap<string,string>(model.SelectMany(x=>x.Value.Select(v=>new KeyValuePair<string,string>(x.Key,v))),Policy,Policy);
            Assert.Equal(map,copy);Assert.Equal(map.GetHashCode(),copy.GetHashCode());
        }
    }

    [Fact]
    public void Priority_queue_uses_semantic_policy_and_fifo_ties()
    {
        var q=new ValuePriorityQueue<string,string>([("first","a"),("SECOND","A"),("later","b")],Policy,Policy,Policy);
        var other=new ValuePriorityQueue<string,string>([("FIRST","A"),("second","a"),("LATER","B")],Policy,Policy,Policy);
        Assert.Equal(q,other);Assert.Equal(q.GetHashCode(),other.GetHashCode());
        Assert.Equal("first",q.Peek().Element);Assert.Equal("SECOND",q.Dequeue().Peek().Element);
        Assert.Same(Policy,q.Clear().OrderingComparer);Assert.Same(Policy,q.Clear().PriorityComparer);Assert.Same(Policy,q.Clear().ElementComparer);
        Assert.NotEqual(q.Clear(),ValuePriorityQueue<string,string>.Empty);
        var reverse=Comparer<string>.Create((a,b)=>Policy.Compare(b,a));
        var reverseQueue=new ValuePriorityQueue<string,string>(q,reverse,Policy,Policy);
        Assert.Equal("later",reverseQueue.Peek().Element);Assert.NotEqual(q,reverseQueue);
        Assert.NotEqual(q.Clear(),reverseQueue.Clear());
        var builder=q.ToBuilder();var before=builder.Build();builder.Dequeue();Assert.Equal("first",before.Peek().Element);Assert.Equal("SECOND",builder.Build().Peek().Element);
    }

    [Fact]
    public void Interface_collection_expressions_are_supported()
    {
        IValueDeque<int> deque=[1,2];
        IValuePriorityQueue<string,int> queue=[("a",2),("b",1)];
        Assert.Equal(1,deque.PeekFirst());Assert.Equal("b",queue.Peek().Element);
    }
}
