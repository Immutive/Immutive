using System.Collections.Immutable;
using Immutive.ValueCollections;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class CopyStorageTests
{
    [Fact]
    public void Array_rejects_uninitialized_input_during_construction()
    {
        IEnumerable<string> missing = default(ImmutableArray<string>);
        Assert.Throws<InvalidOperationException>(() => ImmutableArray.CreateRange(missing));
        Assert.Throws<InvalidOperationException>(() => new ValueArray<string>(missing));
        Assert.Throws<InvalidOperationException>(() => missing.ToValueArray());
        Assert.Throws<InvalidOperationException>(() => missing.ToValueArray(StringComparer.OrdinalIgnoreCase));
        Assert.Throws<ArgumentNullException>("items", () => new ValueArray<string>(null!));

        var empty = ImmutableArray<string>.Empty.ToValueArray();
        Assert.Empty(empty);
        Assert.Equal(ValueArray<string>.Empty, empty);
        Assert.Equal(ValueArray<string>.Empty.GetHashCode(), empty.GetHashCode());
    }

    [Fact]
    public void Array_captures_one_pass_and_preserves_comparison_policy()
    {
        int passes = 0;
        IEnumerable<string> Read()
        {
            if (++passes > 1) throw new InvalidOperationException("Source already read");
            yield return "A";
        }

        var comparer = StringComparer.OrdinalIgnoreCase;
        var saved = Read().ToValueArray(comparer);
        var copied = new ValueArray<string>(saved);
        Assert.Same(comparer, copied.ElementComparer);
        Assert.Equal("A", Assert.Single(copied));
        Assert.Equal(ImmutableArray.Create("a").ToValueArray(comparer), copied);
        Assert.Equal(1, passes);
    }

    [Fact]
    public void Map_storage_is_not_part_of_value_identity()
    {
        var source = new Dictionary<string, int?> { ["b"] = null, ["a"] = 1 };
        IValueDictionary<string, int?> copied = new ValueHashDictionary<string, int?>(source);
        IValueDictionary<string, int?> persistent = ValueDictionary<string, int?>.Empty.Add("a", 1).Add("b", null);
        source["a"] = 99;
        source.Add("c", 2);
        Assert.True(copied.Equals(persistent));
        Assert.True(persistent.Equals(copied));
        Assert.True(object.Equals(copied, persistent));
        Assert.Equal(persistent.GetHashCode(), copied.GetHashCode());
        Assert.Contains(copied, new HashSet<IValueDictionary<string, int?>> { persistent });
        Assert.Equal(1, copied["a"]);
        Assert.False(copied.ContainsKey("c"));
        Assert.Equal(3, copied.Add("c", 2).Count);
        Assert.Equal(2, copied.Count);
        Assert.Equal(4, copied.SetItem("a", 4)["a"]);
        Assert.Equal(1, copied["a"]);
        Assert.Single(copied.Remove("b"));
        Assert.Equal(2, copied.Count);
        Assert.Empty(copied.Clear());
        Assert.Same(copied, copied.Add("a", 1));
        Assert.Throws<ArgumentException>(() => copied.Add("a", 2));
    }

    [Fact]
    public void Set_storage_is_not_part_of_value_identity()
    {
        var source = new HashSet<string?> { "a", "b", null };
        IValueSet<string?> copied = new ValueHashSet<string?>(source);
        IValueSet<string?> persistent = new ValueSet<string?>(new string?[] { null, "b", "a" });
        source.Clear();
        Assert.True(copied.Equals(persistent));
        Assert.True(persistent.Equals(copied));
        Assert.True(object.Equals(copied, persistent));
        Assert.Equal(copied.GetHashCode(), persistent.GetHashCode());
        Assert.Contains(copied, new HashSet<IValueSet<string?>> { persistent });
        Assert.Equal(3, copied.Count);
        Assert.Equal(4, copied.Add("c").Count);
        Assert.Equal(2, copied.Remove("b").Count);
        Assert.Equal(4, copied.Union(new[] { "c" }).Count);
        Assert.Single(copied.Intersect(new[] { "a" }));
        Assert.Equal(2, copied.Except(new[] { "a" }).Count);
        Assert.True(copied.SymmetricExcept(new[] { "a", "c" }).SetEquals(new string?[] { "b", "c", null }));
        Assert.Empty(copied.Clear());
        Assert.Equal(3, copied.Count);
    }

    [Fact]
    public void Source_comparers_do_not_change_equality_domain()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["a"] = 1 };
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a" };
        Assert.False(new ValueHashDictionary<string, int>(map).ContainsKey("A"));
        Assert.False(new ValueHashSet<string>(set).Contains("A"));
        Assert.False(new ValueDictionary<string, int>(map.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase)).ContainsKey("A"));
        Assert.False(new ValueSet<string>(set.ToImmutableHashSet(StringComparer.OrdinalIgnoreCase)).Contains("A"));
    }

    [Fact]
    public void Equality_and_hashes_are_transitive_across_storage_and_nested_records()
    {
        var a = new ValueHashSet<int>(new[] { 1, 2, 1 });
        var b = new ValueSet<int>(new[] { 2, 1 });
        var c = new ValueHashSet<int>(new[] { 2, 1 });
        Assert.True(a.Equals(b));
        Assert.True(b.Equals(c));
        Assert.True(a.Equals(c));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(b.GetHashCode(), c.GetHashCode());
        var x = new Snapshot(ValueHashDictionary<string, IValueSet<int>>.Empty.Add("key", a));
        var y = new Snapshot(ValueDictionary<string, IValueSet<int>>.Empty.Add("key", b));
        Assert.Equal(x, y);
        Assert.Equal(x.GetHashCode(), y.GetHashCode());
    }

    private sealed record Snapshot(IValueDictionary<string, IValueSet<int>> Map);
}
