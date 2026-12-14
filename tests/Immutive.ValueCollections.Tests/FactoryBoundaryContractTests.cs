using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class FactoryBoundaryContractTests
{
    [Fact]
    public void Sequence_and_set_factories_accept_empty_input_and_copy_nonempty_spans()
    {
        Func<int[], IValueCollection<int>>[] factories =
        [
            items => ValueCollectionFactories.CreateValueArray<int>(items),
            items => ValueCollectionFactories.CreateValueList<int>(items),
            items => ValueCollectionFactories.CreateValueStack<int>(items),
            items => ValueCollectionFactories.CreateValueQueue<int>(items),
            items => ValueCollectionFactories.CreateValueSet<int>(items),
            items => ValueCollectionFactories.CreateValueHashSet<int>(items),
            items => ValueCollectionFactories.CreateValueSortedSet<int>(items),
            items => ValueCollectionFactories.CreateValueFrozenSet<int>(items),
            items => ValueCollectionFactories.CreateIValueList<int>(items),
            items => ValueCollectionFactories.CreateIValueStack<int>(items),
            items => ValueCollectionFactories.CreateIValueQueue<int>(items),
            items => ValueCollectionFactories.CreateIValueSet<int>(items)
        ];

        foreach (var factory in factories)
        {
            var empty = factory([]);
            Assert.Empty(empty);
            int[] input = [2, 1, 2];
            var snapshot = factory(input);
            input[0] = 99;
            if (snapshot is IValueSet<int> set)
            {
                Assert.Equal(2, set.Count);
                Assert.True(set.SetEquals([1, 2]));
                Assert.False(set.Contains(99));
            }
            else
            {
                Assert.Equal(3, snapshot.Count);
                Assert.Equal(new[] { 2, 1, 2 }, snapshot);
            }
            Assert.Empty(empty);
        }
    }

    [Fact]
    public void Dictionary_factories_accept_empty_input_and_copy_associations()
    {
        Func<KeyValuePair<int, string>[], IValueCollection<KeyValuePair<int, string>>>[] factories =
        [
            items => ValueCollectionFactories.CreateValueDictionary<int, string>(items),
            items => ValueCollectionFactories.CreateValueHashDictionary<int, string>(items),
            items => ValueCollectionFactories.CreateValueSortedDictionary<int, string>(items),
            items => ValueCollectionFactories.CreateValueSortedArrayDictionary<int, string>(items),
            items => ValueCollectionFactories.CreateValueFrozenDictionary<int, string>(items),
            items => ValueCollectionFactories.CreateValueOrderedDictionary<int, string>(items),
            items => ValueCollectionFactories.CreateIValueDictionary<int, string>(items),
            items => ValueCollectionFactories.CreateIValueOrderedDictionary<int, string>(items)
        ];

        foreach (var factory in factories)
        {
            var empty = factory([]);
            Assert.Empty(empty);
            KeyValuePair<int, string>[] input = [new(2, "two"), new(1, "one")];
            var snapshot = Assert.IsAssignableFrom<IReadOnlyDictionary<int, string>>(factory(input));
            input[0] = new(99, "changed");
            Assert.Equal(2, snapshot.Count);
            Assert.Equal("two", snapshot[2]);
            Assert.Equal("one", snapshot[1]);
            Assert.False(snapshot.ContainsKey(99));
            Assert.Empty(empty);
        }
    }
}
