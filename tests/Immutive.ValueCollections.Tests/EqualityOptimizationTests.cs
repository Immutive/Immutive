using System.Collections.Immutable;
using Immutive.ValueCollections;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class EqualityOptimizationTests
{
    [Fact]
    public void Frozen_edits_preserve_representatives_policies_and_previous_snapshots()
    {
        var keys = new ResidueComparer();
        var values = new NullableIgnoreCaseComparer();
        var original = new ValueFrozenDictionary<int, string?>([new(1, "Alpha"), new(2, null)], keys, values);
        Assert.Throws<ArgumentException>(() => original.Add(11, "other"));
        Assert.Equal("Alpha", original.Add(11, "ALPHA")[1]);
        Assert.Equal("Alpha", original.SetItem(11, "ALPHA")[1]);
        var changed = original.SetItem(11, null);
        Assert.Contains(1, changed.Keys);
        Assert.Null(changed[11]);
        var added = changed.Add(3, "new");
        var inserted = changed.SetItem(3, "new");
        Assert.True(added.Equals(inserted));
        var removed = added.Remove(12);
        Assert.False(removed.ContainsKey(2));
        Assert.True(added.ContainsKey(2));
        Assert.False(changed.ContainsKey(3));
        Assert.Equal("Alpha", original[1]);
        Assert.Same(keys, removed.KeyComparer);
        Assert.Same(values, removed.ValueComparer);
        Assert.Equal("new", removed[13]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(65)]
    [InlineData(4096)]
    public void Independent_sequences_preserve_length_order_and_mismatch_positions(int count)
    {
        var values = Enumerable.Range(0, count).ToArray();
        var array = new ValueArray<int>(values);
        var arrayCopy = new ValueArray<int>((int[])values.Clone());
        var list = new ValueList<int>(values);
        var listCopy = new ValueList<int>((int[])values.Clone());
        Assert.True(array.Equals(arrayCopy));
        Assert.True(list.Equals(listCopy));
        AssertEquivalent(array, list);
        Assert.False(array.Equals(arrayCopy.Add(-1)));
        Assert.False(list.Equals(listCopy.Add(-1)));

        if (count == 0) return;
        foreach (int index in new[] { 0, count / 2, count - 1 }.Distinct())
        {
            Assert.False(array.Equals(arrayCopy.SetItem(index, -1)));
            Assert.False(arrayCopy.SetItem(index, -1).Equals(array));
            Assert.False(list.Equals(listCopy.SetItem(index, -1)));
            Assert.False(listCopy.SetItem(index, -1).Equals(list));
        }
        if (count > 1)
        {
            Assert.False(array.Equals(new ValueArray<int>(Enumerable.Reverse(values))));
            Assert.False(list.Equals(new ValueList<int>(Enumerable.Reverse(values))));
        }
    }

    [Fact]
    public void Explicit_floating_point_policy_preserves_equality_and_hashes_across_nan_payloads()
    {
        double firstNaN = BitConverter.Int64BitsToDouble(0x7ff8000000000001);
        double secondNaN = BitConverter.Int64BitsToDouble(0x7ff8000000000002);
        AssertSequenceSemantics(new[] { firstNaN, 0d, double.PositiveInfinity },
            new[] { secondNaN, -0d, double.PositiveInfinity }, FloatingPointComparers.Double);
        float firstSingleNaN = BitConverter.ToSingle(BitConverter.GetBytes(0x7fc00001), 0);
        float secondSingleNaN = BitConverter.ToSingle(BitConverter.GetBytes(0x7fc00002), 0);
        AssertSequenceSemantics(new[] { firstSingleNaN, 0f, float.NegativeInfinity },
            new[] { secondSingleNaN, -0f, float.NegativeInfinity }, FloatingPointComparers.Single);
        AssertSequenceSemantics(new double?[] { null, firstNaN, 0d },
            new double?[] { null, secondNaN, -0d }, FloatingPointComparers.NullableDouble);
    }

    [Fact]
    public void Default_sequence_equality_preserves_numeric_values_and_identical_nan_representations()
    {
        double doubleNaN = BitConverter.Int64BitsToDouble(0x7ff8000000000001);
        float singleNaN = BitConverter.ToSingle(BitConverter.GetBytes(0x7fc00001), 0);
        AssertSequenceSemantics(new[] { doubleNaN, 0d, 1.25d, -37d, double.PositiveInfinity, double.NegativeInfinity },
            new[] { doubleNaN, -0d, 1.25d, -37d, double.PositiveInfinity, double.NegativeInfinity });
        AssertSequenceSemantics(new[] { singleNaN, 0f, 1.25f, -37f, float.PositiveInfinity, float.NegativeInfinity },
            new[] { singleNaN, -0f, 1.25f, -37f, float.PositiveInfinity, float.NegativeInfinity });
        AssertSequenceSemantics(new double?[] { null, doubleNaN, 0d, 1.25d, -37d, double.PositiveInfinity, double.NegativeInfinity },
            new double?[] { null, doubleNaN, -0d, 1.25d, -37d, double.PositiveInfinity, double.NegativeInfinity });
        AssertSequenceSemantics(new float?[] { null, singleNaN, 0f, 1.25f, -37f, float.PositiveInfinity, float.NegativeInfinity },
            new float?[] { null, singleNaN, -0f, 1.25f, -37f, float.PositiveInfinity, float.NegativeInfinity });
    }

    [Fact]
    public void Default_sequence_equality_uses_values_instead_of_storage_bytes()
    {
        AssertSequenceSemantics(new[] { 1m, 0m, -2m }, new[] { 1.00m, 0.000m, -2.0m });
        AssertSequenceSemantics(new[] { new DateTime(123456, DateTimeKind.Utc) },
            new[] { new DateTime(123456, DateTimeKind.Unspecified) });
        AssertSequenceSemantics(new[] { new SemanticValue(1, 10), new SemanticValue(2, 20) },
            new[] { new SemanticValue(1, 30), new SemanticValue(2, 40) });
        AssertSequenceSemantics(new[] { ComparisonKind.First, ComparisonKind.Second },
            new[] { ComparisonKind.First, ComparisonKind.Second });
    }

    [Fact]
    public void Default_sequence_equality_accepts_reference_types_without_IEquatable()
    {
        AssertSequenceSemantics(new ObjectValue?[] { null, new(1), new(2) },
            new ObjectValue?[] { null, new(1), new(2) });
        var array = new ValueArray<ObjectValue?>(new ObjectValue?[] { null, new(1) });
        var list = new ValueList<ObjectValue?>(new ObjectValue?[] { null, new(1) });
        Assert.False(array.Equals(new ValueArray<ObjectValue?>(new ObjectValue?[] { new(0), new(1) })));
        Assert.False(list.Equals(new ValueList<ObjectValue?>(new ObjectValue?[] { null, new(2) })));
    }

    [Fact]
    public void Custom_sequence_equality_keeps_null_policy_and_comparer_identity()
    {
        var policy = new NullableIgnoreCaseComparer();
        string?[] left = [null, "Alpha", "", "Z"];
        string?[] right = [null, "ALPHA", "", "z"];
        var array = new ValueArray<string?>(left, policy);
        var arrayCopy = new ValueArray<string?>(right, policy);
        var list = new ValueList<string?>(left, policy);
        var listCopy = new ValueList<string?>(right, policy);
        Assert.True(array.Equals(arrayCopy));
        Assert.True(list.Equals(listCopy));
        AssertEquivalent(array, listCopy);
        Assert.Equal(array.GetHashCode(), arrayCopy.GetHashCode());
        Assert.Equal(list.GetHashCode(), listCopy.GetHashCode());
        Assert.False(array.Equals(new ValueArray<string?>(right, new NullableIgnoreCaseComparer())));
        Assert.False(list.Equals(new ValueList<string?>(right, new NullableIgnoreCaseComparer())));
        Assert.False(array.Equals(new ValueArray<string?>(right)));
        Assert.False(list.Equals(new ValueList<string?>(right)));
        Assert.False(array.Equals(arrayCopy.SetItem(0, "")));
        Assert.False(list.Equals(listCopy.SetItem(0, "")));
        Assert.False(array.Equals(arrayCopy.SetItem(3, "different")));
        Assert.False(list.Equals(listCopy.SetItem(3, "different")));
    }

    [Fact]
    public void Comparer_identity_is_checked_before_shared_sequence_storage()
    {
        var first = new ResidueComparer();
        var second = new ResidueComparer();
        var arrayStorage = ImmutableArray.Create(1, 2);
        var listStorage = ImmutableList.Create(1, 2);
        Assert.False(new ValueArray<int>(arrayStorage, first).Equals(new ValueArray<int>(arrayStorage, second)));
        Assert.False(new ValueList<int>(listStorage, first).Equals(new ValueList<int>(listStorage, second)));
        Assert.False(new ValueArray<int>(Array.Empty<int>(), first).Equals(new ValueArray<int>(Array.Empty<int>(), second)));
        Assert.False(new ValueList<int>(Array.Empty<int>(), first).Equals(new ValueList<int>(Array.Empty<int>(), second)));
        Assert.True(new ValueArray<int>([1, 2], first).Equals(new ValueArray<int>([11, 12], first)));
        Assert.True(new ValueList<int>([1, 2], first).Equals(new ValueList<int>([11, 12], first)));
    }

    [Fact]
    public void Persistent_set_equality_preserves_membership_collisions_and_policies()
    {
        var policy = new ResidueComparer();
        var left = new ValueSet<int>([1, 2, 3], policy);
        var equal = new ValueSet<int>([13, 12, 11], policy);
        Assert.True(left.Equals(equal));
        Assert.True(equal.Equals(left));
        Assert.Equal(left.GetHashCode(), equal.GetHashCode());
        Assert.False(left.Equals(new ValueSet<int>([11, 12, 14], policy)));
        Assert.False(left.Equals(new ValueSet<int>([11, 12], policy)));
        Assert.False(left.Equals(new ValueSet<int>([1, 2, 3], new ResidueComparer())));
        var hash = new ValueHashSet<int>([13, 12, 11], policy);
        var copy = new ValueHashSet<int>([1, 2, 3], policy);
        Assert.True(copy.Equals(hash));
        Assert.False(copy.Equals(new ValueHashSet<int>([1, 2, 4], policy)));
        Assert.False(copy.Equals(new ValueHashSet<int>([1, 2, 3], new ResidueComparer())));
        Assert.True(left.Equals((IValueSet<int>)hash));
        Assert.True(hash.Equals((IValueSet<int>)left));
        Assert.Equal(left.GetHashCode(), hash.GetHashCode());
    }

    [Fact]
    public void Persistent_dictionary_equality_preserves_associations_collisions_and_policies()
    {
        var keys = new ResidueComparer();
        var values = new NullableIgnoreCaseComparer();
        KeyValuePair<int, string?>[] first = [new(1, "Alpha"), new(2, null), new(3, "Gamma")];
        KeyValuePair<int, string?>[] second = [new(13, "GAMMA"), new(12, null), new(11, "ALPHA")];
        var left = new ValueDictionary<int, string?>(first, keys, values);
        var equal = new ValueDictionary<int, string?>(second, keys, values);
        Assert.True(left.Equals(equal));
        Assert.True(equal.Equals(left));
        Assert.Equal(left.GetHashCode(), equal.GetHashCode());
        Assert.False(left.Equals(equal.SetItem(12, "")));
        Assert.False(left.Equals(equal.SetItem(11, "different")));
        Assert.False(left.Equals(equal.Remove(11).Add(14, "ALPHA")));
        Assert.False(left.Equals(equal.Remove(11)));
        Assert.False(left.Equals(new ValueDictionary<int, string?>(first, new ResidueComparer(), values)));
        Assert.False(left.Equals(new ValueDictionary<int, string?>(first, keys, new NullableIgnoreCaseComparer())));
        var hash = new ValueHashDictionary<int, string?>(second, keys, values);
        var copy = new ValueHashDictionary<int, string?>(first.Concat(second), keys, values);
        Assert.True(copy.Equals(hash));
        Assert.Equal("Alpha", copy[11]);
        Assert.False(copy.Equals(hash.SetItem(12, "")));
        Assert.False(copy.Equals(hash.Remove(11).Add(14, "ALPHA")));
        Assert.False(copy.Equals(new ValueHashDictionary<int, string?>(first, new ResidueComparer(), values)));
        Assert.False(copy.Equals(new ValueHashDictionary<int, string?>(first, keys, new NullableIgnoreCaseComparer())));
        Assert.Throws<ArgumentException>(() => new ValueHashDictionary<int, string?>(
            first.Append(new KeyValuePair<int, string?>(11, "different")), keys, values));
        Assert.True(left.Equals((IValueDictionary<int, string?>)hash));
        Assert.True(hash.Equals((IValueDictionary<int, string?>)left));
        Assert.Equal(left.GetHashCode(), hash.GetHashCode());
    }

    private static void AssertSequenceSemantics<T>(T[] first, T[] second, IEqualityComparer<T>? comparer = null)
    {
        var array = new ValueArray<T>(first, comparer);
        var arrayCopy = new ValueArray<T>(second, comparer);
        var list = new ValueList<T>(first, comparer);
        var listCopy = new ValueList<T>(second, comparer);
        Assert.True(array.Equals(arrayCopy));
        Assert.True(list.Equals(listCopy));
        Assert.Equal(array.GetHashCode(), arrayCopy.GetHashCode());
        Assert.Equal(list.GetHashCode(), listCopy.GetHashCode());
        AssertEquivalent(array, listCopy);
    }

    private static void AssertEquivalent<T>(IValueList<T> first, IValueList<T> second)
    {
        Assert.True(first.Equals(second));
        Assert.True(second.Equals(first));
        Assert.True(object.Equals(first, second));
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    private sealed class ResidueComparer : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x % 10 == y % 10;
        public int GetHashCode(int value) => 0;
        public override bool Equals(object? obj) => obj is ResidueComparer;
        public override int GetHashCode() => 0;
    }

    private sealed class NullableIgnoreCaseComparer : IEqualityComparer<string?>
    {
        public bool Equals(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Equals(x, y);
        public int GetHashCode(string? value) => value is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(value);
    }

    private readonly struct SemanticValue(int key, int ignored) : IEquatable<SemanticValue>
    {
        public int Key { get; } = key;
        public int Ignored { get; } = ignored;
        public bool Equals(SemanticValue other) => Key == other.Key;
        public override bool Equals(object? obj) => obj is SemanticValue other && Equals(other);
        public override int GetHashCode() => Key;
    }

    private sealed class ObjectValue(int key)
    {
        public int Key { get; } = key;
        public override bool Equals(object? obj) => obj is ObjectValue other && Key == other.Key;
        public override int GetHashCode() => Key;
    }

    private enum ComparisonKind { First, Second }
}
