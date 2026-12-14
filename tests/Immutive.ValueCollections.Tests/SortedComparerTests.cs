using Xunit;
namespace Immutive.ValueCollections.Tests;

public sealed class SortedComparerTests
{
    private static readonly StringComparer Policy = StringComparer.OrdinalIgnoreCase;

    [Fact]
    public void Sorted_sets_share_equality_with_hash_storage_and_keep_ordering()
    {
        var sorted = new ValueSortedSet<string>(["b","A","a"], Policy, Policy);
        var hash = new ValueHashSet<string>(["a","B"], Policy);
        Assert.Equal(2, sorted.Count);
        Assert.True(sorted.Equals(hash) && hash.Equals(sorted));
        Assert.Equal(hash.GetHashCode(), sorted.GetHashCode());
        Assert.Equal(new[]{"A","b"}, sorted.ToArray());
        Assert.Same(Policy, sorted.Clear().OrderingComparer);
        Assert.Same(Policy, sorted.Clear().ElementComparer);
        Assert.True(sorted.Intersect(["a"]).SetEquals(["A"]));
        Assert.True(sorted.SymmetricExcept(["B","c"]).SetEquals(["a","C"]));
        var builder = sorted.ToBuilder();
        var old = builder.Build(); builder.Add("c");
        Assert.Same(Policy, ((ValueSortedSet<string>)builder.Build()).OrderingComparer);
        Assert.Equal(2, old.Count);
        Assert.Throws<NotSupportedException>(() => hash.ToValueSortedSet());
        Assert.True(hash.Equals(hash.ToValueSortedSet(Policy)));
    }

    [Fact]
    public void Different_sort_orders_do_not_change_value_identity()
    {
        var reverse = Comparer<int>.Create((a,b) => b.CompareTo(a));
        var a = new ValueSortedSet<int>([1,2,3]);
        var b = new ValueSortedSet<int>([1,2,3], reverse);
        Assert.Equal(a,b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(new[]{3,2,1}, b.ToArray());
        Assert.Equal(new[]{4,3,2,1}, b.Union([4]).ToArray());
        Assert.Same(reverse, b.Clear().OrderingComparer);
    }

    [Fact]
    public void Sorted_maps_preserve_key_value_and_ordering_policies()
    {
        var tree = new ValueSortedDictionary<string,string>([new("A","X"),new("b","Y")], Policy, Policy, Policy);
        var array = tree.ToValueSortedArrayDictionary();
        var hash = array.ToValueHashDictionary();
        Assert.True(tree.Equals(array) && array.Equals(hash) && hash.Equals(tree));
        Assert.Equal(tree.GetHashCode(), array.GetHashCode());
        Assert.Equal(hash.GetHashCode(), tree.GetHashCode());
        Assert.Same(Policy,array.OrderingComparer);
        Assert.Same(Policy,array.KeyComparer);
        Assert.Same(Policy,array.ValueComparer);
        Assert.Same(Policy,array.Clear().OrderingComparer);
        Assert.Same(Policy,tree.Clear().OrderingComparer);
        Assert.Same(Policy,array.ToValueSortedDictionary().OrderingComparer);
        Assert.Equal("X",array["a"]);
        Assert.Equal(tree, tree.Add("a","x"));
        Assert.Equal(array, array.SetItem("a","x"));
        foreach (IValueDictionary<string,string> map in new IValueDictionary<string,string>[] { tree,array })
        {
            var builder = map.ToBuilder();
            var old = builder.Build();
            builder["C"]="z";
            Assert.False(old.ContainsKey("c"));
            var next=builder.Build();
            Assert.True(next.ContainsKey("c"));
            Assert.Same(Policy,next.KeyComparer);
            Assert.Same(Policy,next.ValueComparer);
            Assert.Equal(new[]{"A","b","C"},next.Keys.ToArray());
        }
    }

    [Fact]
    public void Detect_ordering_equality_collisions()
    {
        Assert.Throws<ArgumentException>(()=>new ValueSortedSet<string>(["A","a"],Policy));
        Assert.Throws<ArgumentException>(()=>new ValueSortedDictionary<string,int>([new("A",1),new("a",1)],Policy));
        Assert.Throws<ArgumentException>(()=>new ValueSortedArrayDictionary<string,int>([new("A",1),new("a",1)],Policy));
        Assert.Throws<ArgumentException>(()=>new ValueSortedArrayDictionary<string,int>([new("A",1),new("a",1)],StringComparer.Ordinal,Policy));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(42)]
    public void Reverse_and_random_order_array_matches_tree_and_reference(int seed)
    {
        var r=new Random(seed);
        var pairs=Enumerable.Range(0,1000).OrderBy(_=>r.Next()).Select(x=>new KeyValuePair<int,int>(x,x*2)).ToArray();
        var reverse=Comparer<int>.Create((a,b)=>b.CompareTo(a));
        var array=new ValueSortedArrayDictionary<int,int>(pairs,reverse);
        var tree=new ValueSortedDictionary<int,int>(pairs,reverse);
        Assert.True(tree.Equals(array));
        Assert.Equal(Enumerable.Range(0,1000).Reverse(),array.Keys);
        Assert.Equal(tree.GetHashCode(),array.GetHashCode());
        for(int i=0;i<200;i++)
        {
            int key=r.Next(1200);
            if(r.Next(2)==0){array=array.SetItem(key,i);tree=tree.SetItem(key,i);}
            else{array=array.Remove(key);tree=tree.Remove(key);}
            Assert.True(tree.Equals(array));
            Assert.Equal(tree.Keys,array.Keys);
            Assert.Equal(tree.GetHashCode(),array.GetHashCode());
        }
    }
}
