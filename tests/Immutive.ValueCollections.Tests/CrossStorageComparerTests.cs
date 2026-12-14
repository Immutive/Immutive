using Xunit;
namespace Immutive.ValueCollections.Tests;

public sealed class CrossStorageComparerTests
{
    private static readonly StringComparer Policy = StringComparer.OrdinalIgnoreCase;
    [Fact]
    public void Set_policies_survive_storage_changes_and_updates()
    {
        IValueSet<string>[] values =
        [
            new ValueSet<string>(["A","B"],Policy),
            new ValueHashSet<string>(["a","b"],Policy),
            new ValueFrozenSet<string>(["a","B"],Policy)
        ];
        foreach(var a in values)
        {
            Assert.Same(Policy,a.ElementComparer);
            Assert.True(a.Contains("a"));
            foreach(var b in values){Assert.True(a.Equals(b));Assert.True(b.Equals(a));Assert.Equal(a.GetHashCode(),b.GetHashCode());}
            Assert.False(a.Equals(new ValueSet<string>(["A","B"])));
            Assert.Same(Policy,a.Clear().ElementComparer);
            Assert.Same(Policy,a.Union(["c"]).ElementComparer);
            Assert.True(a.Intersect(["b"]).SetEquals(["B"]));
            var builder=a.ToBuilder();var before=builder.Build();builder.Remove("A");Assert.True(before.Contains("a"));Assert.False(builder.Build().Contains("a"));
            Assert.True(a.Equals(a.ToValueSet()) && a.Equals(a.ToValueFrozenSet()) && a.Equals(a.ToValueHashSet()));
        }
        Assert.Throws<NotSupportedException>(()=>new ValueSetBuilder<string>(values[0],ValueSetStorage.Sorted));
    }

    [Fact]
    public void Map_policies_survive_storage_changes_and_updates()
    {
        IValueDictionary<string,string>[] values=
        [
            new ValueDictionary<string,string>([new("A","X")],Policy,Policy),
            new ValueHashDictionary<string,string>([new("a","x")],Policy,Policy),
            new ValueFrozenDictionary<string,string>([new("a","X")],Policy,Policy)
        ];
        foreach(var a in values)
        {
            Assert.Same(Policy,a.KeyComparer);Assert.Same(Policy,a.ValueComparer);
            foreach(var b in values){Assert.True(a.Equals(b));Assert.True(b.Equals(a));Assert.Equal(a.GetHashCode(),b.GetHashCode());}
            Assert.True(a.Equals(a.ToValueDictionary()) && a.Equals(a.ToValueHashDictionary()) && a.Equals(a.ToValueFrozenDictionary()));
            Assert.True(a.Equals(a.Add("a","x")));Assert.True(a.Equals(a.SetItem("a","x")));
            Assert.Same(Policy,a.Clear().ValueComparer);
            var bld=a.ToBuilder();var before=bld.Build();bld["B"]="Y";Assert.False(before.ContainsKey("b"));Assert.True(bld.Build().ContainsKey("b"));
            var updated=a.SetItems([new("b","Y")]);Assert.Same(Policy,updated.KeyComparer);Assert.True(updated.ContainsKey("B"));
        }
        Assert.Throws<NotSupportedException>(()=>new ValueDictionaryBuilder<string,string>(values[0],ValueDictionaryStorage.SortedArray));
    }

    [Fact]
    public void Explicit_policy_changes_do_not_reuse_incompatible_native_builders()
    {
        var source = new ValueSet<string>(["A","a"]);
        var set = new ValueSetBuilder<string>(source,ValueSetStorage.PersistentHash,Policy).Build();
        Assert.Single(set);Assert.Same(Policy,set.ElementComparer);Assert.Equal(2,source.Count);
        var map = new ValueDictionary<string,string>([new("A","X"),new("a","x")]);
        var next = new ValueDictionaryBuilder<string,string>(map,ValueDictionaryStorage.PersistentHash,Policy,Policy).Build();
        Assert.Single(next);Assert.Equal(2,map.Count);
        Assert.Same(Policy,next.KeyComparer);
    }

    [Fact]
    public void Ordered_map_has_independent_comparer_and_order_domains()
    {
        var a=new ValueOrderedDictionary<string,string>([new("A","X"),new("B","Y")],Policy,Policy);
        var b=new ValueOrderedDictionary<string,string>([new("a","x"),new("b","y")],Policy,Policy);
        var c=new ValueOrderedDictionary<string,string>([new("b","y"),new("a","x")],Policy,Policy);
        Assert.Equal(a,b);Assert.Equal(a.GetHashCode(),b.GetHashCode());Assert.NotEqual(a,c);
        Assert.False(a.Equals(new ValueOrderedDictionary<string,string>(a)));
        Assert.False(object.Equals(a,a.ToValueDictionary()));
        Assert.Same(Policy,a.ToValueDictionary().KeyComparer);
        Assert.Same(Policy,a.Clear().KeyComparer);
        var builder=a.ToBuilder();var previous=builder.Build();builder["b"]="Z";
        Assert.Equal("Y",previous["B"]);Assert.Equal("Z",builder.Build()["B"]);Assert.Same(Policy,builder.Build().ValueComparer);
    }

    [Theory]
    [InlineData(42)]
    [InlineData(2718)]
    public void Randomized_case_insensitive_operations_match_reference(int seed)
    {
        var r=new Random(seed);
        var model=new Dictionary<string,string>(Policy);
        IValueDictionary<string,string>[] maps=[new ValueDictionary<string,string>([],Policy,Policy),new ValueHashDictionary<string,string>([],Policy,Policy),new ValueFrozenDictionary<string,string>([],Policy,Policy)];
        for(int i=0;i<200;i++)
        {
            string key=((char)('a'+r.Next(10))).ToString();if(r.Next(2)==0)key=key.ToUpperInvariant();
            string value=r.Next(8).ToString();bool remove=r.Next(3)==0;
            var old=maps.ToArray();var previous=new Dictionary<string,string>(model,Policy);
            if(remove)model.Remove(key);else model[key]=value;
            for(int k=0;k<maps.Length;k++)maps[k]=remove?maps[k].Remove(key):maps[k].SetItem(key,value);
            foreach(var a in maps)
            {
                Assert.Equal(model.Count,a.Count);foreach(var (k,v) in model)Assert.Equal(v,a[k]);
                foreach(var b in maps){Assert.True(a.Equals(b));Assert.Equal(a.GetHashCode(),b.GetHashCode());}
            }
            foreach(var a in old){Assert.Equal(previous.Count,a.Count);foreach(var (k,v) in previous)Assert.Equal(v,a[k]);}
        }
    }
}
