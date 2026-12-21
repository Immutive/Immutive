using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class BuilderComparisonPolicyContractTests
{
    [Fact]
    public void Sorted_set_builder_rebuilds_when_only_the_ordering_policy_changes()
    {
        var equality = StringComparer.Ordinal;
        var source = new ValueSortedSet<string>(["A", "a", "B"], equality, equality);
        var original = source.ToArray();
        int sourceHash = source.GetHashCode();
        var descending = Comparer<string>.Create((left, right) => equality.Compare(right, left));

        var builder = new ValueSetBuilder<string>(source, ValueSetStorage.Sorted,
            comparer: equality, orderingComparer: descending);
        var snapshot = Assert.IsType<ValueSortedSet<string>>(builder.Build());

        Assert.Same(equality, builder.ElementComparer);
        Assert.Same(descending, builder.OrderingComparer);
        Assert.Same(equality, snapshot.ElementComparer);
        Assert.Same(descending, snapshot.OrderingComparer);
        Assert.Equal(new[] { "a", "B", "A" }, builder.ToArray());
        Assert.Equal(new[] { "a", "B", "A" }, snapshot.ToArray());
        Assert.True(source.Equals(snapshot));
        Assert.Equal(sourceHash, snapshot.GetHashCode());

        Assert.True(builder.Add("C"));
        Assert.Equal(new[] { "a", "C", "B", "A" }, builder.ToArray());
        Assert.Equal(original, source.ToArray());
        Assert.Equal(new[] { "a", "B", "A" }, snapshot.ToArray());
        Assert.Equal(sourceHash, source.GetHashCode());
    }

    [Fact]
    public void Sorted_set_builder_rebuilds_and_collapses_keys_when_both_policies_change()
    {
        var source = new ValueSortedSet<string>(["A", "a", "B"], StringComparer.Ordinal, StringComparer.Ordinal);
        var original = source.ToArray();
        int sourceHash = source.GetHashCode();
        var insensitive = StringComparer.OrdinalIgnoreCase;

        var builder = new ValueSetBuilder<string>(source, ValueSetStorage.Sorted,
            comparer: insensitive, orderingComparer: insensitive);
        var snapshot = Assert.IsType<ValueSortedSet<string>>(builder.Build());

        Assert.Same(insensitive, builder.ElementComparer);
        Assert.Same(insensitive, builder.OrderingComparer);
        Assert.Same(insensitive, snapshot.ElementComparer);
        Assert.Same(insensitive, snapshot.OrderingComparer);
        Assert.Equal(2, builder.Count);
        Assert.Equal(2, snapshot.Count);
        Assert.True(builder.SequenceEqual(new[] { "a", "b" }, insensitive));
        Assert.True(snapshot.SequenceEqual(new[] { "a", "b" }, insensitive));
        Assert.False(builder.Add("a"));
        Assert.True(builder.Add("C"));
        Assert.Equal(3, builder.Count);

        Assert.Equal(original, source.ToArray());
        Assert.Equal(sourceHash, source.GetHashCode());
        Assert.Equal(2, snapshot.Count);
        Assert.True(snapshot.SequenceEqual(new[] { "a", "b" }, insensitive));
    }
}
