using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class MultiMapOverflowContractTests
{
    private const int GroupSize = 1 << 16;
    private const int KeyCount = 1 << 15;

    [Fact]
    public void Pair_count_overflow_preserves_the_builder_and_previously_built_snapshots()
    {
        // Shared immutable groups represent (32767 * 65536) + 65535 distinct pairs.
        // Only 32768 keys and roughly 65536 value nodes are needed; never flatten the pairs.
        var fullGroup = new ValueSet<int>(Enumerable.Range(0, GroupSize));
        var lastGroup = fullGroup.Remove(GroupSize - 1);
        var source = new SharedGroupsMap(new ValueDictionary<int, IValueSet<int>>(
            Enumerable.Range(0, KeyCount).Select(key =>
                new KeyValuePair<int, IValueSet<int>>(key, key == KeyCount - 1 ? lastGroup : fullGroup))));
        AssertAtCapacity(source);
        Assert.Same(source[0], source[1]);

        // Cover a new value in an existing group and the first value for a new key.
        foreach (int key in new[] { 0, KeyCount })
        {
            var builder = source.ToBuilder();
            var original = builder.Build();
            int originalGroupHash = original[0].GetHashCode();

            // A duplicate remains a no-op even when PairCount is already at its limit.
            builder.Add(0, 0);
            Assert.Throws<OverflowException>(() => builder.Add(key, GroupSize));

            Assert.Equal(KeyCount, builder.Count);
            Assert.Equal(int.MaxValue, builder.PairCount);
            var afterFailure = builder.Build();
            AssertAtCapacity(afterFailure);
            Assert.False(afterFailure.Contains(key, GroupSize));
            AssertAtCapacity(original);
            AssertAtCapacity(source);
            Assert.Equal(originalGroupHash, original[0].GetHashCode());

            builder.Add(0, 0);
            var afterDuplicate = builder.Build();
            AssertAtCapacity(afterDuplicate);

            // Removing one pair makes room for a distinct pair without replacing the builder.
            builder.Remove(0, 0);
            Assert.Equal(int.MaxValue - 1, builder.PairCount);
            builder.Add(key, GroupSize);
            Assert.Equal(int.MaxValue, builder.PairCount);
            var recovered = builder.Build();
            Assert.Equal(key == 0 ? KeyCount : KeyCount + 1, recovered.Count);
            Assert.Equal(int.MaxValue, recovered.PairCount);
            Assert.Equal((long)int.MaxValue, CountPairs(recovered));
            Assert.False(recovered.Contains(0, 0));
            Assert.True(recovered.Contains(key, GroupSize));
            Assert.Equal(key == 0 ? GroupSize : GroupSize - 1, recovered[0].Count);

            AssertAtCapacity(original);
            AssertAtCapacity(afterFailure);
            AssertAtCapacity(afterDuplicate);
            AssertAtCapacity(source);
            Assert.Equal(originalGroupHash, original[0].GetHashCode());
        }
    }

    private static long CountPairs(IValueMultiMap<int, int> value)
        => value.Sum(pair => (long)pair.Value.Count);

    private static void AssertAtCapacity(IValueMultiMap<int, int> value)
    {
        Assert.Equal(KeyCount, value.Count);
        Assert.Equal(int.MaxValue, value.PairCount);
        // Sum group counts in O(number of keys), never enumerate all logical pairs.
        Assert.Equal((long)int.MaxValue, CountPairs(value));
        Assert.Equal(GroupSize, value[0].Count);
        Assert.True(value.Contains(0, 0));
        Assert.True(value.Contains(0, GroupSize - 1));
        Assert.False(value.Contains(0, GroupSize));
        Assert.Equal(GroupSize - 1, value[KeyCount - 1].Count);
        Assert.False(value.Contains(KeyCount - 1, GroupSize - 1));
        Assert.False(value.ContainsKey(KeyCount));
        Assert.Same(EqualityComparer<int>.Default, value.KeyComparer);
        Assert.Same(EqualityComparer<int>.Default, value.ValueComparer);
    }

    // A conforming external immutable multimap with shared, nonempty value sets.
    // PairCount is derived from the actual groups; it is never an injected counter.
    private sealed class SharedGroupsMap : IValueMultiMap<int, int>
    {
        private readonly ValueDictionary<int, IValueSet<int>> groups;

        public SharedGroupsMap(ValueDictionary<int, IValueSet<int>> groups)
        {
            this.groups = groups;
            PairCount = checked((int)groups.Sum(pair => (long)pair.Value.Count));
        }

        public IEqualityComparer<int> KeyComparer => groups.KeyComparer;
        public IEqualityComparer<int> ValueComparer => EqualityComparer<int>.Default;
        public int Count => groups.Count;
        public int PairCount { get; }
        public IEnumerable<int> Keys => groups.Keys;
        public IEnumerable<IValueSet<int>> Values => groups.Values;
        public IValueSet<int> this[int key] => groups[key];
        public bool ContainsKey(int key) => groups.ContainsKey(key);
        public bool Contains(int key, int value) => groups.TryGetValue(key, out var group) && group.Contains(value);
        public bool TryGetValue(int key, [MaybeNullWhen(false)] out IValueSet<int> value)
            => groups.TryGetValue(key, out value);
#if NETFRAMEWORK
        bool IReadOnlyDictionary<int, IValueSet<int>>.TryGetValue(int key, out IValueSet<int> value)
            => TryGetValue(key, out value!);
#endif

        public IValueMultiMap<int, int> Add(int key, int value)
        {
            var group = groups.TryGetValue(key, out var existing) ? existing : ValueSet<int>.Empty;
            if (group.Contains(value)) return this;
            return new SharedGroupsMap(groups.SetItem(key, group.Add(value)));
        }

        public IValueMultiMap<int, int> Remove(int key, int value)
        {
            if (!groups.TryGetValue(key, out var group) || !group.Contains(value)) return this;
            var remaining = group.Remove(value);
            return new SharedGroupsMap(remaining.Count == 0 ? groups.Remove(key) : groups.SetItem(key, remaining));
        }

        public IValueMultiMap<int, int> RemoveKey(int key)
            => groups.ContainsKey(key) ? new SharedGroupsMap(groups.Remove(key)) : this;
        public IValueMultiMap<int, int> Clear()
            => Count == 0 ? this : new SharedGroupsMap(groups.Clear());

        public bool Equals(IValueMultiMap<int, int>? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null || Count != other.Count || PairCount != other.PairCount ||
                !ReferenceEquals(KeyComparer, other.KeyComparer) || !ReferenceEquals(ValueComparer, other.ValueComparer))
                return false;
            foreach (var pair in groups)
                if (!other.TryGetValue(pair.Key, out var values) || !pair.Value.Equals(values)) return false;
            return true;
        }

        public override bool Equals(object? other) => other is IValueMultiMap<int, int> map && Equals(map);
        // This fixture always uses the default value comparer, matching the built-in multimap hash domain.
        public override int GetHashCode() => groups.GetHashCode();
        public IEnumerator<KeyValuePair<int, IValueSet<int>>> GetEnumerator() => groups.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
