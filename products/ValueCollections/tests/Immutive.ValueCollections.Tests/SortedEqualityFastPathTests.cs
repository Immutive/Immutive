using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class SortedEqualityFastPathTests
{
    [Fact]
    public void SameAndDifferentOrderingsMatchSharedSetContract()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var reverse = Comparer<string>.Create((a, b) => policy.Compare(b, a));
        var left = new ValueSortedSet<string>(["A", "B"], policy, policy);
        IValueSet<string>[] candidates =
        [
            left,
            new ValueSortedSet<string>(["a", "b"], policy, policy),
            new ValueSortedSet<string>(["a", "b"], reverse, policy),
            new ValueSortedSet<string>(["A", "C"], policy, policy),
            new ValueSortedSet<string>(["A"], policy, policy),
            new ValueSortedSet<string>(["A", "B"], StringComparer.Ordinal, StringComparer.Ordinal),
            new ValueHashSet<string>(["a", "b"], policy)
        ];
        foreach (var candidate in candidates)
        {
            Assert.Equal(ValueEquality.SetEquals(left, candidate), left.Equals(candidate));
            Assert.Equal(left.Equals(candidate), candidate.Equals(left));
            if (left.Equals(candidate)) Assert.Equal(left.GetHashCode(), candidate.GetHashCode());
        }
        Assert.False(left.Equals((IValueSet<string>?)null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameAndDifferentOrderingsMatchSharedDictionaryContract(bool array)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var reverse = Comparer<string>.Create((a, b) => policy.Compare(b, a));
        IValueDictionary<string, string> Create(IEnumerable<KeyValuePair<string, string>> input,
            IComparer<string> order, IEqualityComparer<string> key, IEqualityComparer<string> value) =>
            array ? new ValueSortedArrayDictionary<string, string>(input, order, key, value)
                : new ValueSortedDictionary<string, string>(input, order, key, value);
        KeyValuePair<string, string>[] pairs = [new("A", "X"), new("B", "Y")];
        KeyValuePair<string, string>[] equal = [new("a", "x"), new("b", "y")];
        var left = Create(pairs, policy, policy, policy);
        IValueDictionary<string, string>[] candidates =
        [
            left,
            Create(equal, policy, policy, policy),
            Create(equal, reverse, policy, policy),
            Create([new("A", "X"), new("C", "Y")], policy, policy, policy),
            Create([new("A", "X"), new("B", "Z")], policy, policy, policy),
            Create([pairs[0]], policy, policy, policy),
            Create(pairs, StringComparer.Ordinal, StringComparer.Ordinal, policy),
            Create(pairs, policy, policy, StringComparer.Ordinal),
            new ValueHashDictionary<string, string>(equal, policy, policy),
            new ValueSortedDictionary<string, string>(equal, policy, policy, policy),
            new ValueSortedArrayDictionary<string, string>(equal, policy, policy, policy)
        ];
        foreach (var candidate in candidates)
        {
            Assert.Equal(ValueEquality.DictionaryEquals(left, candidate), left.Equals(candidate));
            Assert.Equal(left.Equals(candidate), candidate.Equals(left));
            if (left.Equals(candidate)) Assert.Equal(left.GetHashCode(), candidate.GetHashCode());
        }
        Assert.False(left.Equals((IValueDictionary<string, string>?)null));
    }
}
