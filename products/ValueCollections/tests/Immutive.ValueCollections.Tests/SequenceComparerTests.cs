using Xunit;
namespace Immutive.ValueCollections.Tests;

public sealed class SequenceComparerTests
{
    static readonly StringComparer Policy=StringComparer.OrdinalIgnoreCase;

    private sealed class RejectNullHashComparer : IEqualityComparer<string?>
    {
        public bool Equals(string? left, string? right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);
        public int GetHashCode(string? value) => value is null
            ? throw new ArgumentNullException(nameof(value))
            : StringComparer.OrdinalIgnoreCase.GetHashCode(value);
    }

    [Fact]
    public void Nullable_contents_hash_without_passing_null_to_the_comparer()
    {
        var comparer = new RejectNullHashComparer();
        string?[] upper = [null, "A"];
        string?[] lower = [null, "a"];
        (IReadOnlyCollection<string?> Left, IReadOnlyCollection<string?> Right)[] sequences =
        [
            (new ValueArray<string?>(upper, comparer), new ValueList<string?>(lower, comparer)),
            (new ValueStack<string?>(upper, comparer), new ValueStack<string?>(lower, comparer)),
            (new ValueQueue<string?>(upper, comparer), new ValueQueue<string?>(lower, comparer)),
            (new ValueDeque<string?>(upper, comparer), new ValueDeque<string?>(lower, comparer))
        ];
        foreach (var pair in sequences)
        {
            Assert.True(pair.Left.Equals(pair.Right));
            Assert.True(pair.Right.Equals(pair.Left));
            Assert.Equal(pair.Left.GetHashCode(), pair.Right.GetHashCode());
            Assert.Equal(ValueEquality.OrderedHash(pair.Left), pair.Left.GetHashCode());
        }

        var ordered = new ValueOrderedDictionary<int, string?>([new(1, null), new(2, "A")], EqualityComparer<int>.Default, comparer);
        var equalOrdered = new ValueOrderedDictionary<int, string?>([new(1, null), new(2, "a")], EqualityComparer<int>.Default, comparer);
        Assert.True(ordered.Equals(equalOrdered));
        Assert.Equal(ordered.GetHashCode(), equalOrdered.GetHashCode());
        var priority = new ValuePriorityQueue<string?, int>([(null, 0), ("A", 1)], elementComparer: comparer);
        var equalPriority = new ValuePriorityQueue<string?, int>([(null, 0), ("a", 1)], elementComparer: comparer);
        Assert.True(priority.Equals(equalPriority));
        Assert.Equal(priority.GetHashCode(), equalPriority.GetHashCode());
    }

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
