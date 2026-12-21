using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class ConversionBoundaryContractTests
{
    [Fact]
    public void Sequence_conversions_preserve_order_and_apply_only_the_requested_policy()
    {
        (Func<IEnumerable<string>, IValueSequence<string>> Inherit,
         Func<IEnumerable<string>, IEqualityComparer<string>, IValueSequence<string>> Select)[] conversions =
        [
            (source => source.ToValueArray(), (source, comparer) => source.ToValueArray(comparer)),
            (source => source.ToValueList(), (source, comparer) => source.ToValueList(comparer)),
            (source => source.ToValueStack(), (source, comparer) => source.ToValueStack(comparer)),
            (source => source.ToValueQueue(), (source, comparer) => source.ToValueQueue(comparer)),
            (source => source.ToValueDeque(), (source, comparer) => source.ToValueDeque(comparer))
        ];
        foreach (var (inherit, select) in conversions)
        {
            string[] items = ["A", "b", "a"];
            var insensitive = select(items, StringComparer.OrdinalIgnoreCase);
            foreach (var converted in new[] { inherit(insensitive), select(insensitive, StringComparer.OrdinalIgnoreCase) })
            {
                Assert.Same(StringComparer.OrdinalIgnoreCase, converted.ElementComparer);
                Assert.Equal(items, converted);
                Assert.True(converted.Contains("B"));
            }
            var ordinal = select(insensitive, StringComparer.Ordinal);
            Assert.Same(StringComparer.Ordinal, ordinal.ElementComparer);
            Assert.Equal(items, ordinal);
            Assert.False(ordinal.Contains("B"));
            Assert.Same(EqualityComparer<string>.Default, inherit(items).ElementComparer);
            Assert.Throws<ArgumentNullException>(() => inherit(null!));
            Assert.Throws<ArgumentNullException>(() => select(null!, StringComparer.Ordinal));
        }
        IValueList<string> list = new ValueArray<string>(["A"], StringComparer.OrdinalIgnoreCase);
        Assert.Same(list, list.Remove("missing"));
        Assert.Empty(list.Remove("a"));
    }

    [Fact]
    public void Set_conversions_retain_representatives_and_do_not_recreate_discarded_duplicates()
    {
        (Func<IEnumerable<string>, IValueSet<string>> Inherit,
         Func<IEnumerable<string>, IEqualityComparer<string>, IValueSet<string>> Select)[] conversions =
        [
            (source => source.ToValueSet(), (source, comparer) => source.ToValueSet(comparer)),
            (source => source.ToValueHashSet(), (source, comparer) => source.ToValueHashSet(comparer)),
            (source => source.ToValueFrozenSet(), (source, comparer) => source.ToValueFrozenSet(comparer))
        ];
        foreach (var (inherit, select) in conversions)
        {
            var insensitive = select(["A", "a", "B"], StringComparer.OrdinalIgnoreCase);
            Assert.Equal(2, insensitive.Count);
            foreach (var converted in new[] { inherit(insensitive), select(insensitive, StringComparer.OrdinalIgnoreCase) })
            {
                Assert.Same(StringComparer.OrdinalIgnoreCase, converted.ElementComparer);
                Assert.True(converted.SetEquals(["a", "b"]));
            }
            var ordinal = select(insensitive, StringComparer.Ordinal);
            Assert.Same(StringComparer.Ordinal, ordinal.ElementComparer);
            Assert.Equal(2, ordinal.Count);
            Assert.True(ordinal.SetEquals(insensitive));
            Assert.Equal(3, inherit(new[] { "A", "a", "B" }).Count);
            Assert.Throws<ArgumentNullException>(() => select(insensitive, null!));
            Assert.Throws<ArgumentNullException>(() => inherit(null!));
        }
    }

    [Fact]
    public void Selector_conversions_validate_input_and_keep_key_value_associations()
    {
        Func<IEnumerable<string>, Func<string, int>, Func<string, string>, IReadOnlyDictionary<int, string>>[] conversions =
        [
            (source, key, value) => source.ToValueDictionary(key, value),
            (source, key, value) => source.ToValueHashDictionary(key, value),
            (source, key, value) => source.ToValueSortedDictionary(key, value),
            (source, key, value) => source.ToValueSortedArrayDictionary(key, value),
            (source, key, value) => source.ToValueFrozenDictionary(key, value),
            (source, key, value) => source.ToValueOrderedDictionary(key, value)
        ];
        foreach (var convert in conversions)
        {
            var dictionary = convert(["bb", "a"], word => word.Length, word => word.ToUpperInvariant());
            Assert.Equal(2, dictionary.Count);
            Assert.Equal("A", dictionary[1]);
            Assert.Equal("BB", dictionary[2]);
            Assert.Empty(convert([], word => word.Length, word => word));
            Assert.Throws<ArgumentNullException>(() => convert(null!, word => word.Length, word => word));
            Assert.Throws<ArgumentNullException>(() => convert([], null!, word => word));
            Assert.Throws<ArgumentNullException>(() => convert([], word => word.Length, null!));
            Assert.Throws<ArgumentException>(() => convert(["a", "b"], word => word.Length, word => word));
        }
    }

    [Fact]
    public void Sorted_dictionary_conversions_inherit_key_and_value_policies_independently()
    {
        Func<IEnumerable<KeyValuePair<string, string>>, IComparer<string>, IEqualityComparer<string>?,
            IEqualityComparer<string>?, IValueDictionary<string, string>>[] conversions =
        [
            (source, order, key, value) => source.ToValueSortedDictionary(order, key, value),
            (source, order, key, value) => source.ToValueSortedArrayDictionary(order, key, value)
        ];
        var policy = StringComparer.OrdinalIgnoreCase;
        KeyValuePair<string, string>[] pairs = [new("B", "VALUE"), new("a", "OTHER")];
        IEnumerable<KeyValuePair<string, string>>[] sources =
        [
            pairs,
            new ValueDictionary<string, string>(pairs, policy, policy),
            new ValueOrderedDictionary<string, string>(pairs, policy, policy)
        ];
        foreach (var convert in conversions)
        foreach (var source in sources)
        {
            bool inherits = source is IValueDictionary<string, string> or IValueOrderedDictionary<string, string>;
            var result = convert(source, inherits ? policy : StringComparer.Ordinal, null, null);
            Assert.Equal(inherits ? new[] { "a", "B" } : new[] { "B", "a" }, result.Keys);
            Assert.Same(inherits ? policy : EqualityComparer<string>.Default, result.KeyComparer);
            Assert.Same(inherits ? policy : EqualityComparer<string>.Default, result.ValueComparer);
            Assert.Equal("VALUE", result["B"]);

            var keyChanged = convert(source, StringComparer.Ordinal, StringComparer.Ordinal, null);
            Assert.Same(StringComparer.Ordinal, keyChanged.KeyComparer);
            Assert.Same(inherits ? policy : EqualityComparer<string>.Default, keyChanged.ValueComparer);
            var valueChanged = convert(source, inherits ? policy : StringComparer.Ordinal, null, StringComparer.Ordinal);
            Assert.Same(inherits ? policy : EqualityComparer<string>.Default, valueChanged.KeyComparer);
            Assert.Same(StringComparer.Ordinal, valueChanged.ValueComparer);
            var bothChanged = convert(source, StringComparer.Ordinal, StringComparer.Ordinal, StringComparer.Ordinal);
            Assert.Same(StringComparer.Ordinal, bothChanged.KeyComparer);
            Assert.Same(StringComparer.Ordinal, bothChanged.ValueComparer);
            Assert.Throws<ArgumentNullException>(() => convert(source, null!, null, null));
        }
    }
}
