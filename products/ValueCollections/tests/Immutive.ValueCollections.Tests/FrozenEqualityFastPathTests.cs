using Xunit;

namespace Immutive.ValueCollections.Tests;

public class FrozenEqualityFastPathTests
{
    [Fact]
    public void SetEqualityPreservesComparerAndCrossStorage()
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var left = new ValueFrozenSet<string>(new[] { "A", "b" }, comparer);
        var right = new ValueFrozenSet<string>(new[] { "B", "a" }, comparer);
        var different = new ValueFrozenSet<string>(new[] { "A", "c" }, comparer);
        var policy = new ValueFrozenSet<string>(new[] { "A", "b" }, StringComparer.Ordinal);
        var hash = new ValueHashSet<string>(new[] { "B", "a" }, comparer);
        Assert.True(left.Equals(right));
        Assert.True(right.Equals(left));
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
        Assert.False(left.Equals(different));
        Assert.False(left.Equals(policy));
        Assert.True(left.Equals(hash));
        Assert.True(hash.Equals(left));
        Assert.Equal(ValueEquality.SetEquals(left, right), left.Equals(right));
    }

    [Fact]
    public void DictionaryEqualityPreservesComparerAndCrossStorage()
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var input = new[] { new KeyValuePair<string, string>("A", "X"), new KeyValuePair<string, string>("B", "Y") };
        var other = new[] { new KeyValuePair<string, string>("b", "y"), new KeyValuePair<string, string>("a", "x") };
        var left = new ValueFrozenDictionary<string, string>(input, comparer, comparer);
        var right = new ValueFrozenDictionary<string, string>(other, comparer, comparer);
        var policy = new ValueFrozenDictionary<string, string>(input, comparer, StringComparer.Ordinal);
        var different = right.SetItem("a", "z");
        var hash = new ValueHashDictionary<string, string>(other, comparer, comparer);
        Assert.True(left.Equals(right));
        Assert.True(right.Equals(left));
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
        Assert.False(left.Equals(policy));
        Assert.False(left.Equals(different));
        Assert.True(left.Equals(hash));
        Assert.True(hash.Equals(left));
        Assert.Equal(ValueEquality.DictionaryEquals(left, right), left.Equals(right));
    }
}
