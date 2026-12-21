using Xunit;

namespace Immutive.ValueCollections.Tests;
public sealed class ComparerTests
{
    [Fact]
    public void Set_identity_includes_comparer_instance_and_is_symmetric()
    {
        IValueSet<string> a=new ValueHashSet<string>(["A"],StringComparer.OrdinalIgnoreCase);
        IValueSet<string> b=new ValueHashSet<string>(["a"],StringComparer.OrdinalIgnoreCase);
        IValueSet<string> c=new ValueHashSet<string>(["A","a"],StringComparer.OrdinalIgnoreCase);
        IValueSet<string> d=new ValueSet<string>(["A"]);
        Assert.True(a.Equals(b));Assert.True(b.Equals(c));Assert.True(a.Equals(c));Assert.Equal(a.GetHashCode(),b.GetHashCode());
        Assert.False(a.Equals(d));Assert.False(d.Equals(a));Assert.True(a.Contains("a"));
        Assert.Same(StringComparer.OrdinalIgnoreCase,a.Clear().ElementComparer);
        var builder=a.ToBuilder();builder.Add("b");var snapshot=builder.Build();Assert.True(snapshot.Contains("B"));Assert.False(a.Contains("B"));
        Assert.Same(StringComparer.OrdinalIgnoreCase,snapshot.ElementComparer);
    }
    [Fact]
    public void Map_identity_includes_key_and_value_comparers()
    {
        IValueDictionary<string,string> a=new ValueHashDictionary<string,string>([new("A","X")],StringComparer.OrdinalIgnoreCase,StringComparer.OrdinalIgnoreCase);
        IValueDictionary<string,string> b=new ValueHashDictionary<string,string>([new("a","x")],StringComparer.OrdinalIgnoreCase,StringComparer.OrdinalIgnoreCase);
        IValueDictionary<string,string> c=new ValueHashDictionary<string,string>([new("a","X")],StringComparer.OrdinalIgnoreCase);
        IValueDictionary<string,string> d=new ValueDictionary<string,string>([new("A","X")]);
        Assert.True(a.Equals(b));Assert.Equal(a.GetHashCode(),b.GetHashCode());Assert.False(a.Equals(c));Assert.False(c.Equals(a));Assert.False(a.Equals(d));Assert.False(d.Equals(a));
        Assert.Same(a,a.SetItem("a","x"));Assert.Same(a,a.Add("a","x"));
        var next=a.SetItems([new("B","Y")]);Assert.True(next.ContainsKey("b"));Assert.False(a.ContainsKey("b"));
        Assert.Same(a.KeyComparer,next.KeyComparer);Assert.Same(a.ValueComparer,next.ValueComparer);
        Assert.Same(a.KeyComparer,a.Clear().KeyComparer);
        var builder=a.ToBuilder();builder["B"]="Y";var x=builder.Build();builder["B"]="Z";Assert.Equal("Y",x["b"]);
    }
    [Fact]
    public void Distinct_comparer_instances_are_distinct_domains()
    {
        var cmp1=new ModComparer();var cmp2=new ModComparer();
        var a=new ValueHashSet<int>([1],cmp1);var b=new ValueHashSet<int>([11],cmp1);var c=new ValueHashSet<int>([1],cmp2);
        Assert.Equal(a,b);Assert.Equal(a.GetHashCode(),b.GetHashCode());Assert.False(a.Equals(c));Assert.False(c.Equals(a));
    }
    private sealed class ModComparer:IEqualityComparer<int>
    {public bool Equals(int x,int y)=>x%10==y%10; public int GetHashCode(int x)=>x%10;}
}
