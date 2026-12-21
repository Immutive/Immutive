using System.Collections;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class BuilderMutationContractTests
{
    [Theory]
    [InlineData(ValueListStorage.Persistent)]
    [InlineData(ValueListStorage.Array)]
    public void List_null_inputs_identify_the_public_parameter(ValueListStorage storage)
    {
        Assert.Throws<ArgumentNullException>("items", () => new ValueListBuilder<int>(items: null!, storage: storage));
        var builder = new ValueListBuilder<int>([1, 2, 3], storage);
        Assert.Throws<ArgumentNullException>("values", () => builder.AddRange(null!));
        Assert.Throws<ArgumentNullException>("values", () => builder.InsertRange(1, null!));
        Assert.Equal(new[] { 1, 2, 3 }, builder);
    }

    [Theory]
    [InlineData(ValueListStorage.Persistent)]
    [InlineData(ValueListStorage.Array)]
    public void A_negative_insert_range_index_is_rejected_before_input_enumeration(ValueListStorage storage)
    {
        var builder = new ValueListBuilder<int>([1, 2, 3], storage);
        var snapshot = builder.Build();
        var input = new EnumerationProbe();
        Assert.Throws<ArgumentOutOfRangeException>("index", () => builder.InsertRange(-1, input));
        Assert.Equal(0, input.EnumerationCount);
        Assert.Equal(new[] { 1, 2, 3 }, builder);
        Assert.Equal(new[] { 1, 2, 3 }, snapshot);
    }

    [Theory]
    [InlineData(ValueSetStorage.PersistentHash)]
    [InlineData(ValueSetStorage.Hash)]
    [InlineData(ValueSetStorage.Sorted)]
    [InlineData(ValueSetStorage.Frozen)]
    public void Set_null_source_identifies_the_public_parameter(ValueSetStorage storage)
        => Assert.Throws<ArgumentNullException>("items", () => new ValueSetBuilder<int>(items: null!, storage: storage));

    [Theory]
    [InlineData(ValueDictionaryStorage.PersistentHash)]
    [InlineData(ValueDictionaryStorage.Hash)]
    [InlineData(ValueDictionaryStorage.Sorted)]
    [InlineData(ValueDictionaryStorage.SortedArray)]
    [InlineData(ValueDictionaryStorage.Frozen)]
    public void Dictionary_null_source_identifies_the_public_parameter(ValueDictionaryStorage storage)
        => Assert.Throws<ArgumentNullException>("items", () => new ValueDictionaryBuilder<string, int>(items: null!, storage: storage));

    [Fact]
    public void Ordered_dictionary_null_source_identifies_the_public_parameter()
        => Assert.Throws<ArgumentNullException>("items", () => new ValueOrderedDictionaryBuilder<string, int>(items: null!));

    [Theory]
    [InlineData("Union")]
    [InlineData("Except")]
    [InlineData("SymmetricExcept")]
    public void Sorted_set_bulk_operations_do_not_treat_ordering_zero_as_value_equality(string operation)
    {
        // Each comparer is stable, but their zero/equality classes disagree for A versus a.
        // Adding that detected collision must fail; removing a distinct value must not remove A.
        var builder = new ValueSetBuilder<string>(["A"], ValueSetStorage.Sorted,
            StringComparer.Ordinal, StringComparer.OrdinalIgnoreCase);
        var snapshot = builder.Build();
        switch (operation)
        {
            case "Union": Assert.Throws<ArgumentException>(() => builder.UnionWith(["a"])); break;
            case "Except": builder.ExceptWith(["a"]); break;
            case "SymmetricExcept": Assert.Throws<ArgumentException>(() => builder.SymmetricExceptWith(["a"])); break;
            default: throw new ArgumentOutOfRangeException(nameof(operation));
        }
        Assert.Equal(new[] { "A" }, builder);
        bool containsDifferentValue = builder.Contains("a");
        bool containsOriginalValue = builder.Contains("A");
        Assert.False(containsDifferentValue);
        Assert.True(containsOriginalValue);
        Assert.Equal(new[] { "A" }, snapshot);
    }

    [Theory]
    [InlineData(ValueDictionaryStorage.Sorted)]
    [InlineData(ValueDictionaryStorage.SortedArray)]
    public void Sorted_dictionary_add_rejects_distinct_colliding_keys_even_for_equal_values(ValueDictionaryStorage storage)
    {
        var builder = new ValueDictionaryBuilder<string, int>(storage, StringComparer.Ordinal,
            EqualityComparer<int>.Default, StringComparer.OrdinalIgnoreCase);
        builder.Add("A", 1);
        var snapshot = builder.Build();
        Assert.Throws<ArgumentException>(() => builder.Add("a", 1));
        Assert.Throws<ArgumentException>(() => builder.AddRange([new("a", 1)]));
        Assert.Equal(new[] { new KeyValuePair<string, int>("A", 1) }, builder);
        Assert.False(builder.ContainsKey("a"));
        Assert.Equal(1, builder["A"]);
        Assert.Equal(new[] { new KeyValuePair<string, int>("A", 1) }, snapshot);
    }

    [Theory]
    [InlineData(ValueDictionaryStorage.Sorted, false)]
    [InlineData(ValueDictionaryStorage.Sorted, true)]
    [InlineData(ValueDictionaryStorage.SortedArray, false)]
    [InlineData(ValueDictionaryStorage.SortedArray, true)]
    public void Explicit_dictionary_ordering_overrides_sorted_source_ordering(ValueDictionaryStorage storage, bool arraySource)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var descending = Comparer<string>.Create((left, right) => policy.Compare(right, left));
        KeyValuePair<string, int>[] input = [new("a", 1), new("C", 3), new("b", 2)];
        IValueSortedDictionary<string, int> source = arraySource
            ? new ValueSortedArrayDictionary<string, int>(input, policy, policy)
            : new ValueSortedDictionary<string, int>(input, policy, policy);
        var builder = new ValueDictionaryBuilder<string, int>(source, storage, orderingComparer: descending);
        Assert.Same(descending, builder.OrderingComparer);
        Assert.Same(source.KeyComparer, builder.KeyComparer);
        Assert.Same(source.ValueComparer, builder.ValueComparer);
        Assert.Equal(new[] { "C", "b", "a" }, builder.Keys);

        builder.Add("D", 4);
        var snapshot = Assert.IsAssignableFrom<IValueSortedDictionary<string, int>>(builder.Build());
        Assert.Same(descending, snapshot.OrderingComparer);
        Assert.Same(source.KeyComparer, snapshot.KeyComparer);
        Assert.Same(source.ValueComparer, snapshot.ValueComparer);
        Assert.Equal(new[] { "D", "C", "b", "a" }, snapshot.Keys);
        Assert.Equal(new[] { 4, 3, 2, 1 }, snapshot.Values);
        Assert.Equal(storage, snapshot.ToBuilder().Storage);
        Assert.Equal(new[] { "a", "b", "C" }, source.Keys);
    }

    private sealed class EnumerationProbe : IEnumerable<int>
    {
        public int EnumerationCount { get; private set; }
        public IEnumerator<int> GetEnumerator()
        {
            EnumerationCount++;
            throw new InvalidOperationException("A rejected index must not enumerate its input.");
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
