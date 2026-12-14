using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class SortedBuilderValidationTests
{
    [Theory]
    [InlineData(ValueDictionaryStorage.Sorted)]
    [InlineData(ValueDictionaryStorage.SortedArray)]
    public void Detected_ordering_collision_is_rejected_before_mutation(ValueDictionaryStorage storage)
    {
        var b=new ValueDictionaryBuilder<string,int>(storage,StringComparer.Ordinal,EqualityComparer<int>.Default,StringComparer.OrdinalIgnoreCase);
        b.Add("A",1);
        var old=b.Build();
        Assert.Throws<ArgumentException>(()=>b.Add("a",2));
        Assert.Throws<ArgumentException>(()=>b.TryAdd("a",2));
        Assert.Throws<ArgumentException>(()=>b["a"]=2);
        Assert.False(b.ContainsKey("a"));
        Assert.False(b.Remove("a"));
        Assert.Equal(1,b["A"]);
        Assert.Single(b.Build());
        Assert.True(b.Remove("A"));
        b.Add("a",3);
        Assert.Equal(3,b.Build()["a"]);
        Assert.Equal(1,old["A"]);
    }

    [Theory]
    [InlineData(ValueDictionaryStorage.Sorted)]
    [InlineData(ValueDictionaryStorage.SortedArray)]
    public void Compatible_policies_preserve_equivalent_keys_and_snapshots(ValueDictionaryStorage storage)
    {
        var p=StringComparer.OrdinalIgnoreCase;
        var b=new ValueDictionaryBuilder<string,string>(storage,p,p,p);
        b.Add("A","X");b.Add("a","x");
        Assert.False(b.TryAdd("a","other"));
        var old=b.Build();
        b["a"]="Y";var next=b.Build();
        Assert.Single(next);Assert.Equal("X",old["a"]);Assert.Equal("Y",next["A"]);
        Assert.Same(p,next.KeyComparer);Assert.Same(p,next.ValueComparer);
        Assert.Equal(storage,next.ToBuilder().Storage);
    }

}
