using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class FloatingPointComparerTests
{
    [Fact]
    public void Typed_properties_reuse_their_comparer_instances_without_replacing_standard_defaults()
    {
        Assert.Same(FloatingPointComparers.Double, FloatingPointComparers.Double);
        Assert.Same(FloatingPointComparers.Single, FloatingPointComparers.Single);
        Assert.Same(FloatingPointComparers.NullableDouble, FloatingPointComparers.NullableDouble);
        Assert.Same(FloatingPointComparers.NullableSingle, FloatingPointComparers.NullableSingle);
        Assert.NotSame(EqualityComparer<double>.Default, FloatingPointComparers.Double);
        Assert.NotSame(EqualityComparer<float>.Default, FloatingPointComparers.Single);
        Assert.NotSame(EqualityComparer<double?>.Default, FloatingPointComparers.NullableDouble);
        Assert.NotSame(EqualityComparer<float?>.Default, FloatingPointComparers.NullableSingle);
        Assert.Same(EqualityComparer<double>.Default, new ValueArray<double>([double.NaN]).ElementComparer);
        Assert.Same(EqualityComparer<float>.Default, new ValueHashSet<float>([float.NaN]).ElementComparer);
    }

    [Fact]
    public void Double_obeys_equality_and_hash_laws_for_signed_payloads_zero_and_numeric_boundaries()
    {
        Assert.All(DoubleNaNs(), value => Assert.True(double.IsNaN(value)));
        AssertEqualityGroups(FloatingPointComparers.Double, DoubleGroups());
        foreach (double value in DoubleGroups().Skip(1).SelectMany(group => group))
            Assert.Equal(value.GetHashCode(), FloatingPointComparers.Double.GetHashCode(value));
    }

    [Fact]
    public void Single_obeys_equality_and_hash_laws_for_signed_payloads_zero_and_numeric_boundaries()
    {
        Assert.All(SingleNaNs(), value => Assert.True(float.IsNaN(value)));
        AssertEqualityGroups(FloatingPointComparers.Single, SingleGroups());
        foreach (float value in SingleGroups().Skip(1).SelectMany(group => group))
            Assert.Equal(value.GetHashCode(), FloatingPointComparers.Single.GetHashCode(value));
    }

    [Fact]
    public void Nullable_double_preserves_numeric_equivalence_and_keeps_null_distinct()
        => AssertNullableComparer(FloatingPointComparers.NullableDouble, FloatingPointComparers.Double, DoubleGroups());

    [Fact]
    public void Nullable_single_preserves_numeric_equivalence_and_keeps_null_distinct()
        => AssertNullableComparer(FloatingPointComparers.NullableSingle, FloatingPointComparers.Single, SingleGroups());

    [Fact]
    public void Standard_double_hash_tables_find_equal_payloads_and_reject_duplicate_keys()
        => AssertStandardHashTables(FloatingPointComparers.Double, DoubleNaNs(), 0d, -0d, double.PositiveInfinity);

    [Fact]
    public void Standard_single_hash_tables_find_equal_payloads_and_reject_duplicate_keys()
        => AssertStandardHashTables(FloatingPointComparers.Single, SingleNaNs(), 0f, -0f, float.PositiveInfinity);

    [Fact]
    public void Standard_nullable_hash_sets_keep_one_null_one_nan_and_one_zero()
    {
        AssertNullableHashSet(FloatingPointComparers.NullableDouble, DoubleNaNs(), 0d, -0d);
        AssertNullableHashSet(FloatingPointComparers.NullableSingle, SingleNaNs(), 0f, -0f);
    }

    [Fact]
    public void Sequence_values_share_equality_and_hashes_across_array_and_persistent_storage()
    {
        AssertSequences(FloatingPointComparers.Double,
            [DoubleNaNs()[0], 0d, double.NegativeInfinity], [DoubleNaNs()[7], -0d, double.NegativeInfinity]);
        AssertSequences(FloatingPointComparers.Single,
            [SingleNaNs()[0], 0f, float.PositiveInfinity], [SingleNaNs()[7], -0f, float.PositiveInfinity]);
        AssertSequences(FloatingPointComparers.NullableDouble,
            [null, DoubleNaNs()[0], 0d], [null, DoubleNaNs()[7], -0d]);
        AssertSequences(FloatingPointComparers.NullableSingle,
            [null, SingleNaNs()[0], 0f], [null, SingleNaNs()[7], -0f]);
    }

    [Fact]
    public void Set_values_share_nan_membership_and_hashes_across_storage_types()
    {
        AssertSets(FloatingPointComparers.Double, DoubleNaNs(), 0d, -0d, double.PositiveInfinity);
        AssertSets(FloatingPointComparers.Single, SingleNaNs(), 0f, -0f, float.PositiveInfinity);
        AssertSets(FloatingPointComparers.NullableDouble, DoubleNaNs().Select(value => (double?)value).ToArray(), 0d, -0d, null);
        AssertSets(FloatingPointComparers.NullableSingle, SingleNaNs().Select(value => (float?)value).ToArray(), 0f, -0f, null);
    }

    [Fact]
    public void Dictionary_values_share_key_lookup_value_equality_and_hashes_across_storage_types()
    {
        AssertDictionaries(FloatingPointComparers.Double, DoubleNaNs(), 0d, -0d, double.PositiveInfinity);
        AssertDictionaries(FloatingPointComparers.Single, SingleNaNs(), 0f, -0f, float.PositiveInfinity);
    }

    [Fact]
    public void Dictionary_nullable_values_distinguish_null_from_nan_with_consistent_hashes()
    {
        AssertNullableDictionaryValues(FloatingPointComparers.NullableDouble, DoubleNaNs(), 0d, -0d);
        AssertNullableDictionaryValues(FloatingPointComparers.NullableSingle, SingleNaNs(), 0f, -0f);
    }

    [Fact]
    public void Unsafe_array_and_set_moves_keep_each_explicit_comparer_and_nan_semantics()
    {
        AssertSequenceAndSetMoves(FloatingPointComparers.Double,
            [DoubleNaNs()[0], 0d, double.NegativeInfinity], [DoubleNaNs()[7], -0d, double.NegativeInfinity]);
        AssertSequenceAndSetMoves(FloatingPointComparers.Single,
            [SingleNaNs()[0], 0f, float.PositiveInfinity], [SingleNaNs()[7], -0f, float.PositiveInfinity]);
        AssertSequenceAndSetMoves(FloatingPointComparers.NullableDouble,
            [null, DoubleNaNs()[0], 0d], [null, DoubleNaNs()[7], -0d]);
        AssertSequenceAndSetMoves(FloatingPointComparers.NullableSingle,
            [null, SingleNaNs()[0], 0f], [null, SingleNaNs()[7], -0f]);
    }

    [Fact]
    public void Unsafe_dictionary_moves_keep_nan_key_and_nullable_value_policies()
    {
        AssertDictionaryMove(FloatingPointComparers.Double, FloatingPointComparers.NullableSingle,
            DoubleNaNs(), SingleNaNs().Select(value => (float?)value).ToArray(), 0d, -0d);
        AssertDictionaryMove(FloatingPointComparers.Single, FloatingPointComparers.NullableDouble,
            SingleNaNs(), DoubleNaNs().Select(value => (double?)value).ToArray(), 0f, -0f);
    }

    private static void AssertEqualityGroups<T>(IEqualityComparer<T> comparer, T[][] groups)
    {
        for (int leftGroup = 0; leftGroup < groups.Length; leftGroup++)
        for (int rightGroup = 0; rightGroup < groups.Length; rightGroup++)
        foreach (T left in groups[leftGroup])
        foreach (T right in groups[rightGroup])
        {
            Assert.Equal(leftGroup == rightGroup, comparer.Equals(left, right));
            if (leftGroup == rightGroup)
                Assert.Equal(comparer.GetHashCode(left!), comparer.GetHashCode(right!));
        }
    }

    private static void AssertNullableComparer<T>(IEqualityComparer<T?> comparer, IEqualityComparer<T> elements, T[][] groups)
        where T : struct
    {
        var nullableGroups = groups.Select(group => group.Select(value => (T?)value).ToArray())
            .Concat(new[] { new T?[] { null } }).ToArray();
        AssertEqualityGroups(comparer, nullableGroups);
        Assert.Equal(0, comparer.GetHashCode(null!));
        foreach (T value in groups.SelectMany(group => group))
            Assert.Equal(elements.GetHashCode(value), comparer.GetHashCode(value));
    }

    private static void AssertStandardHashTables<T>(IEqualityComparer<T> comparer, T[] nans, T positiveZero, T negativeZero, T infinity)
        where T : notnull
    {
        var set = new HashSet<T>(comparer);
        var dictionary = new Dictionary<T, int>(comparer);
        Assert.True(set.Add(nans[0]));
        dictionary.Add(nans[0], 42);
        foreach (T nan in nans)
        {
            bool found = set.Contains(nan);
            Assert.True(found);
            Assert.False(set.Add(nan));
            Assert.True(dictionary.TryGetValue(nan, out int value));
            Assert.Equal(42, value);
            Assert.Throws<ArgumentException>(() => dictionary.Add(nan, 99));
        }
        Assert.Single(set);
        Assert.Single(dictionary);
        Assert.True(set.Add(positiveZero));
        Assert.False(set.Add(negativeZero));
        Assert.True(set.Add(infinity));
        dictionary.Add(positiveZero, 7);
        dictionary[negativeZero] = 8;
        dictionary.Add(infinity, 9);
        Assert.Equal(8, dictionary[positiveZero]);
        Assert.Equal(3, set.Count);
        Assert.Equal(3, dictionary.Count);
        Assert.True(set.Remove(nans[nans.Length - 1]));
        Assert.True(dictionary.Remove(nans[nans.Length - 1]));
        foreach (T nan in nans)
        {
            bool found = set.Contains(nan);
            Assert.False(found);
            Assert.False(dictionary.TryGetValue(nan, out _));
        }
    }

    private static void AssertNullableHashSet<T>(IEqualityComparer<T?> comparer, T[] nans, T positiveZero, T negativeZero)
        where T : struct
    {
        var set = new HashSet<T?>(comparer) { null, positiveZero };
        foreach (T nan in nans) set.Add(nan);
        Assert.False(set.Add(null));
        Assert.False(set.Add(negativeZero));
        Assert.Equal(3, set.Count);
        foreach (T? value in nans.Select(nan => (T?)nan).Concat(new T?[] { null, negativeZero }))
        {
            bool found = set.Contains(value);
            Assert.True(found);
        }
    }

    private static void AssertSequences<T>(IEqualityComparer<T> comparer, T[] first, T[] second)
    {
        IValueList<T>[] lists = [first.ToValueArray(comparer), new ValueList<T>(first, comparer),
            second.ToValueArray(comparer), new ValueList<T>(second, comparer)];
        foreach (var left in lists)
        {
            Assert.Same(comparer, left.ElementComparer);
            Assert.False(left.Equals(new ValueArray<T>(first)));
            foreach (var right in lists)
            {
                Assert.True(left.Equals(right));
                Assert.Equal(left.GetHashCode(), right.GetHashCode());
            }
        }
    }

    private static void AssertSets<T>(IEqualityComparer<T> comparer, T[] nans, T positiveZero, T negativeZero, T other)
    {
        var first = nans.Concat(new[] { positiveZero, other }).ToArray();
        T[] second = [other, negativeZero, nans[nans.Length - 1]];
        IValueSet<T>[] sets = [new ValueSet<T>(first, comparer), new ValueHashSet<T>(second, comparer),
            new ValueSortedSet<T>(first, Comparer<T>.Default, comparer), new ValueFrozenSet<T>(second, comparer)];
        foreach (var left in sets)
        {
            Assert.Same(comparer, left.ElementComparer);
            Assert.Equal(3, left.Count);
            foreach (T value in first)
            {
                bool found = left.Contains(value);
                Assert.True(found);
            }
            foreach (var right in sets)
            {
                Assert.True(left.Equals(right));
                Assert.Equal(left.GetHashCode(), right.GetHashCode());
            }
        }
    }

    private static void AssertDictionaries<T>(IEqualityComparer<T> comparer, T[] nans, T positiveZero, T negativeZero, T infinity)
        where T : notnull
    {
        KeyValuePair<T, T>[] first = [new(nans[0], nans[1]), new(positiveZero, infinity)];
        KeyValuePair<T, T>[] second = [new(negativeZero, infinity), new(nans[nans.Length - 1], nans[nans.Length - 2])];
        IValueDictionary<T, T>[] dictionaries = [new ValueDictionary<T, T>(first, comparer, comparer),
            new ValueHashDictionary<T, T>(second, comparer, comparer),
            new ValueSortedDictionary<T, T>(first, Comparer<T>.Default, comparer, comparer),
            new ValueSortedArrayDictionary<T, T>(second, Comparer<T>.Default, comparer, comparer),
            new ValueFrozenDictionary<T, T>(first, comparer, comparer)];
        foreach (var left in dictionaries)
        {
            Assert.Same(comparer, left.KeyComparer);
            Assert.Same(comparer, left.ValueComparer);
            foreach (T nan in nans)
            {
                Assert.True(left.TryGetValue(nan, out var value));
                Assert.True(comparer.Equals(nans[0], value));
            }
            foreach (var right in dictionaries)
            {
                Assert.True(left.Equals(right));
                Assert.Equal(left.GetHashCode(), right.GetHashCode());
            }
        }
    }

    private static void AssertNullableDictionaryValues<T>(IEqualityComparer<T?> comparer, T[] nans, T positiveZero, T negativeZero)
        where T : struct
    {
        var first = new ValueDictionary<int, T?>([new(1, nans[0]), new(2, null), new(3, positiveZero)],
            EqualityComparer<int>.Default, comparer);
        var second = new ValueHashDictionary<int, T?>([new(3, negativeZero), new(2, null), new(1, nans[nans.Length - 1])],
            EqualityComparer<int>.Default, comparer);
        Assert.True(first.Equals(second));
        Assert.True(second.Equals(first));
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.False(first.Equals(second.SetItem(2, nans[0])));
    }

    private static void AssertSequenceAndSetMoves<T>(IEqualityComparer<T> comparer, T[] first, T[] second)
    {
        var source = (T[])first.Clone();
        var set = new HashSet<T>(first, comparer);
        var movedArray = ValueArray<T>.UnsafeMoveFrom(ref source, comparer);
        var movedSet = ValueHashSet<T>.UnsafeMoveFrom(ref set);
        Assert.Empty(source);
        Assert.Empty(set);
        Assert.Same(comparer, set.Comparer);
        Assert.Same(comparer, movedArray.ElementComparer);
        Assert.Same(comparer, movedSet.ElementComparer);
        var expectedArray = new ValueList<T>(second, comparer);
        var expectedSet = new ValueSet<T>(second, comparer);
        Assert.True(movedArray.Equals(expectedArray));
        Assert.True(movedSet.Equals(expectedSet));
        Assert.Equal(expectedArray.GetHashCode(), movedArray.GetHashCode());
        Assert.Equal(expectedSet.GetHashCode(), movedSet.GetHashCode());
        foreach (T value in second)
        {
            bool found = movedSet.Contains(value);
            Assert.True(found);
        }
    }

    private static void AssertDictionaryMove<TKey, TValue>(IEqualityComparer<TKey> keys, IEqualityComparer<TValue?> values,
        TKey[] nanKeys, TValue?[] nanValues, TKey positiveZero, TKey negativeZero)
        where TKey : notnull where TValue : struct
    {
        var source = new Dictionary<TKey, TValue?>(keys) { [nanKeys[0]] = nanValues[0], [positiveZero] = null };
        var moved = ValueHashDictionary<TKey, TValue?>.UnsafeMoveFrom(ref source, values);
        var expected = new ValueDictionary<TKey, TValue?>([new(negativeZero, null), new(nanKeys[nanKeys.Length - 1], nanValues[nanValues.Length - 1])], keys, values);
        Assert.Empty(source);
        Assert.Same(keys, source.Comparer);
        Assert.Same(keys, moved.KeyComparer);
        Assert.Same(values, moved.ValueComparer);
        Assert.True(moved.Equals(expected));
        Assert.Equal(expected.GetHashCode(), moved.GetHashCode());
        foreach (TKey nan in nanKeys)
        {
            Assert.True(moved.TryGetValue(nan, out var value));
            Assert.True(values.Equals(nanValues[0], value));
        }
        Assert.Null(moved[negativeZero]);
    }

    private static double[][] DoubleGroups() => [DoubleNaNs(), [0d, -0d], [1d], [-1d],
        [double.Epsilon], [-double.Epsilon], [double.MaxValue], [double.MinValue],
        [double.PositiveInfinity], [double.NegativeInfinity]];

    private static float[][] SingleGroups() => [SingleNaNs(), [0f, -0f], [1f], [-1f],
        [float.Epsilon], [-float.Epsilon], [float.MaxValue], [float.MinValue],
        [float.PositiveInfinity], [float.NegativeInfinity]];

    private static double[] DoubleNaNs() =>
    [
        BitConverter.Int64BitsToDouble(0x7ff8000000000001L),
        BitConverter.Int64BitsToDouble(0x7ff8000000000002L),
        BitConverter.Int64BitsToDouble(0x7ff0000000000001L),
        BitConverter.Int64BitsToDouble(0x7ff0000000000002L),
        BitConverter.Int64BitsToDouble(unchecked((long)0xfff8000000000001UL)),
        BitConverter.Int64BitsToDouble(unchecked((long)0xfff8000000000002UL)),
        BitConverter.Int64BitsToDouble(unchecked((long)0xfff0000000000001UL)),
        BitConverter.Int64BitsToDouble(unchecked((long)0xfff0000000000002UL)),
    ];

    private static float[] SingleNaNs() =>
    [
        SingleFromBits(0x7fc00001),
        SingleFromBits(0x7fc00002),
        SingleFromBits(0x7f800001),
        SingleFromBits(0x7f800002),
        SingleFromBits(unchecked((int)0xffc00001)),
        SingleFromBits(unchecked((int)0xffc00002)),
        SingleFromBits(unchecked((int)0xff800001)),
        SingleFromBits(unchecked((int)0xff800002)),
    ];

    private static float SingleFromBits(int bits) => BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
}
