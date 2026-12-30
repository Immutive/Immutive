using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class ComplexityRegressionTests
{
    [Theory]
    [InlineData(ValueSetStorage.PersistentHash, 16)]
    [InlineData(ValueSetStorage.PersistentHash, 1024)]
    [InlineData(ValueSetStorage.Hash, 16)]
    [InlineData(ValueSetStorage.Hash, 1024)]
    [InlineData(ValueSetStorage.Frozen, 16)]
    [InlineData(ValueSetStorage.Frozen, 1024)]
    public void Hash_builder_relationship_queries_only_hash_the_supplied_element(ValueSetStorage storage, int count)
    {
        var policy = new RecordingHashComparer();
        var builder = new ValueSetBuilder<int>(Enumerable.Range(0, count), storage, policy);

        // One membership query must not rehash the receiver into another table.
        // Inspect the arguments rather than requiring an implementation-specific
        // number of comparer calls or a wall-clock limit.
        foreach (int query in new[] { count / 2, -1 })
        {
            bool expected = query >= 0;
            AssertOnlyQueryWasHashed(policy, query, () => builder.Overlaps([query]), expected);
            AssertOnlyQueryWasHashed(policy, query, () => builder.IsSupersetOf([query]), expected);
        }

        Assert.Equal(count, builder.Count);
        Assert.Same(policy, builder.ElementComparer);
        Assert.Equal(Enumerable.Range(0, count), builder.OrderBy(value => value));
    }

    private static void AssertOnlyQueryWasHashed(RecordingHashComparer policy, int query,
        Func<bool> operation, bool expected)
    {
        policy.Reset();
        Assert.Equal(expected, operation());
        Assert.NotEmpty(policy.HashArguments);
        Assert.All(policy.HashArguments, value => Assert.Equal(query, value));
    }

    [Fact]
    public void Array_hash_restarts_after_comparer_failure_and_caches_only_the_complete_result()
    {
        var policy = new RecordingHashComparer { ThrowOn = 2 };
        int[] values = [3, 2, 1];
        var array = new ValueArray<int>(values, policy);
        Assert.Throws<InvalidOperationException>(() => array.GetHashCode());
        Assert.Equal(new[] { 3, 2 }, policy.HashArguments);

        policy.ThrowOn = null;
        int expected = ValueEquality.OrderedHash(new ValueList<int>(values, policy));
        policy.Reset();
        Assert.Equal(expected, array.GetHashCode());
        Assert.Equal(expected, array.GetHashCode());
        Assert.Equal(values, policy.HashArguments);
    }

    [Fact]
    public void Empty_array_hash_includes_the_custom_comparer()
    {
        var policy = new RecordingHashComparer();
        var empty = new ValueArray<int>([], policy);
        Assert.Equal(ValueEquality.OrderedHash(new ValueList<int>([], policy)), empty.GetHashCode());
        Assert.Empty(policy.HashArguments);
    }

#if !NETFRAMEWORK
    [Fact]
    public void First_array_hash_does_not_allocate_an_enumerator()
    {
        int[] values = [3, 1, 2, 1];
        int expected = ValueEquality.OrderedHash(values);
        var snapshots = Enumerable.Range(0, 64).Select(_ => new ValueArray<int>(values)).ToArray();
        var hashes = new int[snapshots.Length];

        // Warm the code on a separate snapshot so every measured hash is uncached.
        Assert.Equal(expected, new ValueArray<int>(values).GetHashCode());
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < snapshots.Length; i++)
            hashes[i] = snapshots[i].GetHashCode();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.All(hashes, hash => Assert.Equal(expected, hash));
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void Compatible_deque_conversion_allocation_does_not_grow_with_input_size()
    {
        var small = new ValueDeque<int>(Enumerable.Range(0, 16));
        var large = new ValueDeque<int>(Enumerable.Range(0, 1024));
        var smallResults = new ValueDeque<int>[16];
        var largeResults = new ValueDeque<int>[16];

        // Warm the exact measured path, including the allocation counter. All
        // samples execute synchronously on this thread; outputs escape through
        // preallocated arrays so the conversion cannot be elided as unused.
        for (int pass = 0; pass < 32; pass++)
        {
            MeasureDequeConversions(small, smallResults);
            MeasureDequeConversions(large, largeResults);
        }

        long smallBytes = long.MaxValue;
        long largeBytes = long.MaxValue;
        for (int sample = 0; sample < 8; sample++)
        {
            // Alternate order and retain the smallest warmed measurement to
            // reduce one-time runtime noise without an absolute byte budget.
            if ((sample & 1) == 0)
            {
                smallBytes = Math.Min(smallBytes, MeasureDequeConversions(small, smallResults));
                largeBytes = Math.Min(largeBytes, MeasureDequeConversions(large, largeResults));
            }
            else
            {
                largeBytes = Math.Min(largeBytes, MeasureDequeConversions(large, largeResults));
                smallBytes = Math.Min(smallBytes, MeasureDequeConversions(small, smallResults));
            }
        }

        // This is a bounded regression check for the compatible O(1) conversion,
        // not a proof of asymptotic complexity. A new constant-size wrapper is
        // allowed; neither reference identity nor zero allocation is required.
        Assert.True(largeBytes <= smallBytes,
            $"Compatible conversion allocated {smallBytes} bytes at 16 elements and {largeBytes} bytes at 1024 elements.");
        Assert.Equal(small.ToArray(), smallResults[0].ToArray());
        Assert.Equal(large.ToArray(), largeResults[0].ToArray());
        GC.KeepAlive(smallResults);
        GC.KeepAlive(largeResults);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static long MeasureDequeConversions(ValueDeque<int> source, ValueDeque<int>[] results)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < results.Length; index++)
            results[index] = source.ToValueDeque();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(results);
        return allocated;
    }
#endif

    private sealed class RecordingHashComparer : IEqualityComparer<int>
    {
        public List<int> HashArguments { get; } = [];
        public int? ThrowOn { get; set; }
        public void Reset() => HashArguments.Clear();
        public bool Equals(int left, int right) => left == right;
        public int GetHashCode(int value)
        {
            HashArguments.Add(value);
            if (value == ThrowOn) throw new InvalidOperationException();
            return value;
        }
    }
}
