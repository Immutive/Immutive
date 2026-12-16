using Immutive.ValueCollections;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class DictionarySnapshotTests
{
    [Fact]
    public void Sorted_array_build_checks_equality_across_nonadjacent_positions()
    {
        var builder = new ValueDictionaryBuilder<string, int>(ValueDictionaryStorage.SortedArray,
            StringComparer.OrdinalIgnoreCase, orderingComparer: StringComparer.Ordinal);
        builder.Add("A", 1);
        builder.Add("B", 2);
        var before = builder.Build();
        builder.Add("a", 3);
        Assert.Equal("items", Assert.Throws<ArgumentException>(() => builder.Build()).ParamName);
        Assert.True(builder.Remove("a"));
        builder["B"] = 5;
        Assert.Equal(2, before["B"]);
        Assert.Equal(5, builder.Build()["B"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    public void Edits_preserve_order_and_prior_snapshots(int index)
    {
        var input = Enumerable.Range(0, 4).Select(i => new KeyValuePair<int, int>(2 * i, i)).ToArray();
        var ordered = new ValueOrderedDictionary<int, int>(input);
        var builder = new ValueOrderedDictionaryBuilder<int, int>(ordered);
        var sorted = new ValueDictionaryBuilder<int, int>(input, ValueDictionaryStorage.SortedArray);
        int key = 2 * index - 1;
        builder.Insert(index, key, 42);
        sorted.Add(key, 42);
        var a = builder.Build();
        var b = Assert.IsType<ValueSortedArrayDictionary<int, int>>(sorted.Build());
        builder.RemoveAt(index);
        Assert.True(sorted.Remove(key));
        Assert.Equal(key, b.GetAt(index).Key);
        Assert.Equal(key, a.GetAt(index).Key);
        Assert.True(a.Equals(ordered.Insert(index, key, 42)));
        Assert.True(ordered.Equals(builder.Build()));
        Assert.Equal(input, sorted.Build().ToArray());
        Assert.Equal(input, ordered.ToArray());
    }

    [Fact]
    public void Ordered_copy_preserves_key_identity_and_reindexes_after_removal()
    {
        var original = new ValueOrderedDictionary<string, int>(
            [new("A", 1), new("B", 2)], StringComparer.OrdinalIgnoreCase);
        var builder = new ValueOrderedDictionaryBuilder<string, int>(original);
        builder["a"] = 3;
        var snapshot = builder.Build();
        Assert.True(builder.Remove("A"));
        builder.Add("a", 4);
        Assert.Equal("A", snapshot.GetAt(0).Key);
        Assert.Equal(3, snapshot["a"]);
        Assert.Equal(1, original["a"]);
        Assert.Equal("a", builder.Build().GetAt(1).Key);
        Assert.Equal(2, builder.Build()["b"]);
        Assert.Same(original.KeyComparer, snapshot.KeyComparer);
        Assert.Equal(3, original.SetItem("C", 3)["c"]);
    }
}
