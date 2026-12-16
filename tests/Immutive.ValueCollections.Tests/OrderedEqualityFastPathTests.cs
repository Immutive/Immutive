using Xunit;

namespace Immutive.ValueCollections.Tests;

public class OrderedEqualityFastPathTests
{
    [Fact]
    public void NativeEqualityMatchesSharedContract()
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var input = new[] { new KeyValuePair<string, string>("A", "X"), new KeyValuePair<string, string>("B", "Y") };
        var left = new ValueOrderedDictionary<string, string>(input, comparer, comparer);
        var equal = new ValueOrderedDictionary<string, string>(
            new[] { new KeyValuePair<string, string>("a", "x"), new KeyValuePair<string, string>("b", "y") }, comparer, comparer);
        var reversed = new ValueOrderedDictionary<string, string>(System.Linq.Enumerable.Reverse(input), comparer, comparer);
        var different = new ValueOrderedDictionary<string, string>(
            new[] { new KeyValuePair<string, string>("A", "Z"), input[1] }, comparer, comparer);
        var differentKey = new ValueOrderedDictionary<string, string>(
            new[] { new KeyValuePair<string, string>("C", "X"), input[1] }, comparer, comparer);
        var policy = new ValueOrderedDictionary<string, string>(input, comparer, StringComparer.Ordinal);
        Assert.True(left.Equals(equal));
        Assert.True(equal.Equals(left));
        Assert.Equal(left.GetHashCode(), equal.GetHashCode());
        Assert.False(left.Equals(reversed));
        Assert.False(left.Equals(different));
        Assert.False(left.Equals(policy));
        Assert.False(left.Equals(differentKey));
        Assert.False(ValueEquality.OrderedDictionaryEquals(left, differentKey));
        foreach (var right in new[] { left, equal, reversed, different, differentKey, policy })
            Assert.Equal(ValueEquality.OrderedDictionaryEquals(left, right), left.Equals(right));
    }
}
