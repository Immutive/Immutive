using Xunit;
namespace Immutive.ValueCollections.Tests;

public sealed class SequenceComparerTests
{
    static readonly StringComparer Policy=StringComparer.OrdinalIgnoreCase;
    [Fact]
    public void Array_list_and_builder_preserve_semantic_comparer()
    {
        IValueList<string> a=new ValueArray<string>(["A","b"],Policy);
        IValueList<string> b=new ValueList<string>(["a","B"],Policy);
        Assert.True(a.Equals(b)&&b.Equals(a));
        Assert.Equal(a.GetHashCode(),b.GetHashCode());
        Assert.False(a.Equals(new ValueArray<string>(["A","b"])));
        Assert.False(a.Equals(new ValueArray<string>(["b","A"],Policy)));
        Assert.Same(Policy,a.Clear().ElementComparer);
        Assert.Same(Policy,a.Add("C").ElementComparer);
        Assert.True(a.Equals(a.ToValueList())&&b.Equals(b.ToValueArray()));
        foreach(var x in new[]{a,b})
        {
            var builder=x.ToBuilder();var old=builder.Build();
            bool containsEquivalent = builder.Contains("a"); Assert.True(containsEquivalent);Assert.Equal(1,builder.IndexOf("B"));
            Assert.True(builder.Remove("A"));Assert.Single(builder.Build());Assert.Equal(2,old.Count);
            Assert.Same(Policy,builder.Build().ElementComparer);
            Assert.Same(Policy,builder.ToValueArray().ElementComparer);
        }
        Assert.Single(a.Remove("a"));
    }

    [Fact]
    public void Stack_queue_deque_keep_policy_and_domain()
    {
        var s=new ValueStack<string>(["A","b"],Policy);
        var t=new ValueStack<string>(["a","B"],Policy);
        Assert.Equal(s,t);Assert.Equal(s.GetHashCode(),t.GetHashCode());
        Assert.Same(Policy,s.Push("z").Pop().ElementComparer);
        Assert.Same(Policy,s.Clear().ElementComparer);
        Assert.Same(Policy,s.ToBuilder().Build().ElementComparer);
        var q=new ValueQueue<string>(["A","b"],Policy);
        Assert.Equal(q,new ValueQueue<string>(["a","B"],Policy));
        Assert.Same(Policy,q.Dequeue().Clear().ElementComparer);
        Assert.Same(Policy,q.ToBuilder().Build().ElementComparer);
        Assert.False(object.Equals(q,s));
        var d=new ValueDeque<string>(["A","b"],Policy);
        Assert.Equal(d,new ValueDeque<string>(["a","B"],Policy));
        Assert.Same(Policy,d.AddLast("C").RemoveFirst().Clear().ElementComparer);
        Assert.Same(Policy,d.ToBuilder().Build().ElementComparer);
        Assert.False(object.Equals(d,q));
    }

    [Theory]
    [InlineData(17)]
    [InlineData(271)]
    public void Randomized_list_equivalence_and_snapshots(int seed)
    {
        var r=new Random(seed);var model=new List<string?>();
        IValueList<string?> a=new ValueArray<string?>([],StringComparer.OrdinalIgnoreCase);
        IValueList<string?> b=new ValueList<string?>([],StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<200;i++)
        {
            var prev=a;var copy=model.ToArray();
            if(model.Count==0||r.Next(2)==0)
            {
                string? x=r.Next(5)==0?null:((char)('a'+r.Next(5))).ToString();
                int index=r.Next(model.Count+1);
                model.Insert(index,x);a=a.Insert(index,x);b=b.Insert(index,x?.ToUpperInvariant());
            }
            else{int index=r.Next(model.Count);model.RemoveAt(index);a=a.RemoveAt(index);b=b.RemoveAt(index);}
            Assert.Equal(copy,prev.ToArray());
            Assert.True(a.Equals(b)&&b.Equals(a));
            Assert.Equal(a.GetHashCode(),b.GetHashCode());
            Assert.Equal(model,a.ToArray());
        }
    }
}
