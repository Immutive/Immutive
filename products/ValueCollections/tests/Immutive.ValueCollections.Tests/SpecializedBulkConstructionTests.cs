using Xunit;
namespace Immutive.ValueCollections.Tests;

public sealed class SpecializedBulkConstructionTests
{
    [Theory]
    [InlineData(19)]
    [InlineData(100)]
    public void Multimap_bulk_matches_repeated_updates(int seed)
    {
        var random=new Random(seed);
        var policy=StringComparer.OrdinalIgnoreCase;
        var pairs=Enumerable.Range(0,4096).Select(i=>new KeyValuePair<string,string?>(
            (i%2==0?"K":"k")+random.Next(32),
            i%7==0?null:(i%3==0?"V":"v")+random.Next(200))).ToArray();
        var repeated=new ValueMultiMap<string,string?>([],policy,policy);
        foreach(var (key,value) in pairs)repeated=repeated.Add(key,value);
        var bulk=new ValueMultiMap<string,string?>(pairs,policy,policy);
        Assert.Equal(repeated,bulk);Assert.Equal(repeated.GetHashCode(),bulk.GetHashCode());
        Assert.Equal(repeated.PairCount,bulk.PairCount);
        Assert.Same(policy,bulk.KeyComparer);Assert.Same(policy,bulk.ValueComparer);
        Assert.True(bulk.Clear().Add("K0",null).Contains("k0",null));
    }

    [Theory]
    [InlineData(42)]
    [InlineData(199)]
    public void Priority_queue_bulk_matches_repeated_enqueue_and_fifo(int seed)
    {
        var random=new Random(seed);var policy=StringComparer.OrdinalIgnoreCase;
        var values=Enumerable.Range(0,4096).Select(i=>(Element:i,Priority:(i%2==0?"P":"p")+random.Next(32))).ToArray();
        var repeated=new ValuePriorityQueue<int,string>([],policy,policy);
        foreach(var (element,priority) in values)repeated=repeated.Enqueue(element,priority);
        var bulk=new ValuePriorityQueue<int,string>(values,policy,policy);
        Assert.Equal(repeated,bulk);Assert.Equal(repeated.GetHashCode(),bulk.GetHashCode());
        Assert.Equal(repeated.Select(x=>x.Element),bulk.Select(x=>x.Element));
        Assert.Equal(values.OrderBy(x=>x.Priority,policy).Select(x=>x.Element),bulk.Select(x=>x.Element));
        Assert.Equal(bulk,new ValuePriorityQueue<int,string>(bulk));
        var old=bulk;var next=bulk.Enqueue(-1,"P0");Assert.Equal(4096,old.Count);Assert.Equal(4097,next.Count);
        Assert.Throws<ArgumentException>(()=>new ValuePriorityQueue<int,string>([(1,"A"),(2,"a")],policy));
    }
}
