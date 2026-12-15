using System.Threading;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class SpecializedBuilderMutationContractTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Priority_builder_rejects_a_detected_ordering_collision_without_changing_the_queue(bool fromSnapshot)
    {
        var order = StringComparer.OrdinalIgnoreCase;
        var equality = StringComparer.Ordinal;
        (string Element, string Priority)[] entries = [("later", "B"), ("first", "A")];
        var builder = fromSnapshot
            ? new ValuePriorityQueue<string, string>(entries, order, equality, equality).ToBuilder()
            : new ValuePriorityQueueBuilder<string, string>(order, equality, equality);
        if (!fromSnapshot)
            foreach (var entry in entries) builder.Enqueue(entry.Element, entry.Priority);
        var original = builder.Build();
        var hash = original.GetHashCode();

        // Ordering finds the existing A bucket, but equality distinguishes a from A.
        Assert.Throws<ArgumentException>(() => builder.Enqueue("rejected", "a"));
        Assert.Equal(2, builder.Count);
        var unchanged = builder.Build();
        Assert.Equal(original.ToArray(), unchanged.ToArray());
        Assert.True(original.Equals(unchanged));
        Assert.Equal(hash, unchanged.GetHashCode());
        Assert.Same(order, unchanged.OrderingComparer);
        Assert.Same(equality, unchanged.PriorityComparer);
        Assert.Same(equality, unchanged.ElementComparer);

        builder.Enqueue("accepted tie", "A");
        Assert.Equal(("first", "A"), builder.Dequeue());
        Assert.Equal(("accepted tie", "A"), builder.Dequeue());
        Assert.Equal(("later", "B"), builder.Dequeue());
        Assert.Empty(builder.Build());
        Assert.Equal(new[] { ("first", "A"), ("later", "B") }, original.ToArray());
        Assert.Equal(hash, original.GetHashCode());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    public void Multimap_build_without_edits_does_not_revisit_frozen_or_removed_groups(int groupCount)
    {
        var keys = new CountingIntComparer();
        var builder = new ValueMultiMapBuilder<int, int>(keys);
        for (var key = 0; key < groupCount; key++) builder.Add(key, key);
        var original = builder.Build();
        Assert.True(keys.HashCalls > 0);

        // The documented cost depends on edited groups, not all past edits. Counting
        // semantic comparer calls detects a repeated traversal without timing assertions.
        keys.Reset();
        var repeated = builder.Build();
        Assert.Equal(0, keys.HashCalls);
        Assert.Equal(groupCount, repeated.Count);
        Assert.Equal(groupCount, repeated.PairCount);
        Assert.Same(keys, repeated.KeyComparer);

        builder.Remove(-1, -1);
        builder.RemoveKey(-2);
        var afterMissingRemovals = builder.Build();
        keys.Reset();
        var repeatedAfterMissingRemovals = builder.Build();
        Assert.Equal(0, keys.HashCalls);
        Assert.Equal(groupCount, repeatedAfterMissingRemovals.Count);
        Assert.Equal(groupCount, repeatedAfterMissingRemovals.PairCount);
        Assert.True(afterMissingRemovals.Equals(repeatedAfterMissingRemovals));

        builder.Add(0, -1);
        var changed = builder.Build();
        keys.Reset();
        var repeatedAfterEdit = builder.Build();
        Assert.Equal(0, keys.HashCalls);
        Assert.Equal(groupCount, repeatedAfterEdit.Count);
        Assert.Equal(groupCount + 1, repeatedAfterEdit.PairCount);
        Assert.True(changed[0].SetEquals([0, -1]));
        Assert.True(repeatedAfterEdit[0].SetEquals([0, -1]));
        Assert.True(original[0].SetEquals([0]));
        Assert.Equal(groupCount, original.PairCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Multimap_conversion_rejects_a_null_source_with_the_public_parameter_name(bool explicitPolicies)
    {
        IValueMultiMap<string, string> source = null!;
        if (explicitPolicies)
            Assert.Throws<ArgumentNullException>("source", () => source.ToValueMultiMap(
                StringComparer.OrdinalIgnoreCase, StringComparer.Ordinal));
        else
            Assert.Throws<ArgumentNullException>("source", () => source.ToValueMultiMap());
    }

    [Fact]
    public void Specialized_bulk_extensions_report_null_receivers_and_inputs_by_public_parameter_name()
    {
        IValueMultiMap<string, int> missingMap = null!;
        Assert.Throws<ArgumentNullException>("value", () => missingMap.AddRange([new("key", 1)]));
        Assert.Throws<ArgumentNullException>("pairs", () => ValueMultiMap<string, int>.Empty.AddRange(null!));

        IValuePriorityQueue<string, int> missingQueue = null!;
        Assert.Throws<ArgumentNullException>("value", () => missingQueue.EnqueueRange([("item", 1)]));
        Assert.Throws<ArgumentNullException>("entries", () => ValuePriorityQueue<string, int>.Empty.EnqueueRange(null!));
    }

    private sealed class CountingIntComparer : IEqualityComparer<int>
    {
        private int hashCalls;
        public int HashCalls => Volatile.Read(ref hashCalls);
        public void Reset() => Interlocked.Exchange(ref hashCalls, 0);
        public bool Equals(int left, int right) => left == right;
        public int GetHashCode(int value)
        {
            Interlocked.Increment(ref hashCalls);
            return value;
        }
    }
}
