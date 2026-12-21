using Xunit;
namespace Immutive.ValueCollections.Tests;

public sealed class SpecializedTests
{
    [Fact]public void Deque_matches_reference()
    {
        ValueDeque<int> a=[1,2];var b=a.AddFirst(0).AddLast(3);
        Assert.Equal(new[]{0,1,2,3},b.ToArray());Assert.Equal(a,b.RemoveFirst().RemoveLast());
        Assert.False(object.Equals(a,new ValueList<int>(a)));
        var builder=b.ToBuilder();var old=builder.Build();builder.RemoveFirst();Assert.Equal(4,old.Count);Assert.Equal(3,builder.Count);
        var rng=new Random(22);var model=new List<int>();var d=ValueDeque<int>.Empty;
        for(int i=0;i<300;i++){
            switch(rng.Next(4)){
                case 0:model.Insert(0,i);d=d.AddFirst(i);break;
                case 1:model.Add(i);d=d.AddLast(i);break;
                case 2:if(model.Count>0){model.RemoveAt(0);d=d.RemoveFirst();}break;
                case 3:if(model.Count>0){model.RemoveAt(model.Count-1);d=d.RemoveLast();}break;
            }
            Assert.Equal(model,d.ToArray());
            var independently=new ValueDeque<int>(model);Assert.Equal(d,independently);Assert.Equal(d.GetHashCode(),independently.GetHashCode());
        }
    }
    [Fact]public void MultiMap_is_unordered_and_eliminates_empty_groups()
    {
        var a=ValueMultiMap<string,int>.Empty.Add("a",1).Add("a",2).Add("b",1);
        var b=ValueMultiMap<string,int>.Empty.Add("b",1).Add("a",2).Add("a",1).Add("a",1);
        Assert.Equal(a,b);Assert.Equal(a.GetHashCode(),b.GetHashCode());Assert.Equal(2,a.Count);Assert.Equal(3,a.PairCount);
        Assert.Single(a.Remove("b",1));Assert.Equal(2,a.Count);Assert.Same(a,a.Add("a",1));
        var builder=a.ToBuilder();var old=builder.Build();builder.RemoveKey("a");Assert.Equal(3,old.PairCount);Assert.Equal(1,builder.PairCount);
    }
    [Fact]public void Priority_queue_retains_fifo_ties_and_multiplicity()
    {
        ValuePriorityQueue<string,int> a=[("first",2),("urgent",1),("second",2),("second",2)];
        Assert.Equal(("urgent",1),a.Peek());var next=a.Dequeue();Assert.Equal(("first",2),next.Peek());
        Assert.Equal(4,a.Count);Assert.Equal(3,next.Count);
        var b=new ValuePriorityQueue<string,int>(new[]{("urgent",1),("first",2),("second",2),("second",2)});
        Assert.Equal(a,b);Assert.Equal(a.GetHashCode(),b.GetHashCode());
        Assert.NotEqual(a,new ValuePriorityQueue<string,int>(new[]{("urgent",1),("second",2),("first",2),("second",2)}));
        var builder=a.ToBuilder();var old=builder.Build();builder.Dequeue();Assert.Equal(4,old.Count);Assert.Equal(3,builder.Count);
    }
    [Fact]public void Priority_queue_matches_stable_sort_reference()
    {
        var rng=new Random(42);var model=new List<(int Element,int Priority)>();var q=ValuePriorityQueue<int,int>.Empty;
        for(int i=0;i<300;i++){
            if(model.Count>0&&rng.Next(3)==0){var first=model.OrderBy(x=>x.Priority).First();Assert.Equal(first,q.Peek());model.Remove(first);q=q.Dequeue();}
            else{var item=(i,rng.Next(6));model.Add(item);q=q.Enqueue(item.Item1,item.Item2);}
            Assert.Equal(model.OrderBy(x=>x.Priority).ToArray(),q.ToArray());
        }
    }
}
