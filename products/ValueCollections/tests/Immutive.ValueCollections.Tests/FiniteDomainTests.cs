using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class FiniteDomainTests
{
    private static int[][] Words() => Enumerable.Range(0,4)
        .SelectMany(n=>Enumerable.Range(0,(int)Math.Pow(3,n)).Select(code=>
            Enumerable.Range(0,n).Select(i=>code/(int)Math.Pow(3,i)%3).ToArray())).ToArray();

    [Fact]
    public void Ordered_and_unordered_domains_match_finite_reference_models()
    {
        var words=Words();
        foreach(var a in words)
        foreach(var b in words)
        {
            IValueList<int> x=new ValueArray<int>(a),y=new ValueList<int>(b);
            Assert.Equal(a.SequenceEqual(b),x.Equals(y));
            Assert.Equal(x.Equals(y),y.Equals(x));
            if(x.Equals(y))Assert.Equal(x.GetHashCode(),y.GetHashCode());
            IValueSet<int> s=new ValueSet<int>(a),t=new ValueFrozenSet<int>(b);
            Assert.Equal(new HashSet<int>(a).SetEquals(b),s.Equals(t));
            Assert.Equal(s.Equals(t),t.Equals(s));
            if(s.Equals(t))Assert.Equal(s.GetHashCode(),t.GetHashCode());
            Assert.Equal(a.Union(b).OrderBy(value => value),s.Union(b).OrderBy(value => value));
            Assert.Equal(a.Intersect(b).OrderBy(value => value),s.Intersect(b).OrderBy(value => value));
            Assert.Equal(a.Except(b).OrderBy(value => value),s.Except(b).OrderBy(value => value));
        }
    }
}
