using Xunit;
namespace Immutive.ValueCollections.Tests;

public sealed class SpecializedBuilderPropertyTests
{
    [Theory]
    [InlineData(7)]
    [InlineData(81)]
    public void Specialized_builders_match_persistent_operations_and_preserve_snapshots(int seed)
    {
        var r=new Random(seed);var p=StringComparer.OrdinalIgnoreCase;
        IValueMultiMap<string,string> map=new ValueMultiMap<string,string>([],p,p);
        IValuePriorityQueue<string,string> queue=new ValuePriorityQueue<string,string>([],p,p,p);
        IValueDeque<string> deque=new ValueDeque<string>([],p);
        var mb=map.ToBuilder();var qb=queue.ToBuilder();var db=deque.ToBuilder();
        var history=new List<(IValueMultiMap<string,string>,IValuePriorityQueue<string,string>,IValueDeque<string>,int,int,int)>();
        for(int i=0;i<800;i++)
        {
            string k=(i%2==0?"K":"k")+r.Next(16),v=(i%2==0?"V":"v")+r.Next(30);
            switch(r.Next(5))
            {
                case 0:mb.RemoveKey(k);map=map.RemoveKey(k);break;
                case 1:mb.Remove(k,v);map=map.Remove(k,v);break;
                case 2 when i%31==0:mb.Clear();map=map.Clear();break;
                default:mb.Add(k,v);map=map.Add(k,v);break;
            }
            if(queue.Count>0&&r.Next(3)==0){Assert.Equal(queue.Peek(),qb.Dequeue());queue=queue.Dequeue();}
            else{qb.Enqueue(v,k);queue=queue.Enqueue(v,k);}
            if(deque.Count>0&&r.Next(3)==0){Assert.Equal(deque.PeekLast(),db.RemoveLast());deque=deque.RemoveLast();}
            else{db.AddFirst(v);deque=deque.AddFirst(v);}
            Assert.Equal(map.Count,mb.Count);Assert.Equal(map.PairCount,mb.PairCount);Assert.Equal(queue.Count,qb.Count);Assert.Equal(deque.Count,db.Count);
            if(i%17==0)
            {
                var a=mb.Build();var b=qb.Build();var c=db.Build();
                Assert.Equal(map,a);Assert.Equal(queue,b);Assert.Equal(deque,c);
                Assert.Equal(map.GetHashCode(),a.GetHashCode());Assert.Equal(queue.GetHashCode(),b.GetHashCode());Assert.Equal(deque.GetHashCode(),c.GetHashCode());
                history.Add((a,b,c,a.GetHashCode(),b.GetHashCode(),c.GetHashCode()));
            }
        }
        Assert.Equal(map,mb.Build());Assert.Equal(queue,qb.Build());Assert.Equal(deque,db.Build());
        foreach(var (a,b,c,ha,hb,hc) in history)
        {Assert.Equal(ha,a.GetHashCode());Assert.Equal(hb,b.GetHashCode());Assert.Equal(hc,c.GetHashCode());}
        Assert.Same(p,mb.Build().ValueComparer);Assert.Same(p,qb.Build().PriorityComparer);Assert.Same(p,db.Build().ElementComparer);
    }

    [Fact]
    public void Specialized_bulk_and_nonthrowing_operations()
    {
        IValueDeque<int> d=ValueDeque<int>.Empty;
        Assert.False(d.TryRemoveFirst(out _,out var same));Assert.Same(d,same);
        d=d.AddLast(1).AddLast(2);Assert.True(d.TryRemoveLast(out var last,out var rest));Assert.Equal(2,last);Assert.Single(rest);
        IValuePriorityQueue<string,int> q=ValuePriorityQueue<string,int>.Empty;
        Assert.False(q.TryDequeue(out _,out _,out _));
        q=q.EnqueueRange([("later",2),("first",1),("tie",1)]);
        Assert.True(q.TryDequeue(out var first,out var priority,out var remaining));Assert.Equal("first",first);Assert.Equal(1,priority);Assert.Equal("tie",remaining.Peek().Element);
        IValueMultiMap<string,int> m=ValueMultiMap<string,int>.Empty;
        var n=m.AddRange([new("a",1),new("a",1),new("a",2)]);
        Assert.Equal(2,n.PairCount);Assert.Empty(m);
    }
}
