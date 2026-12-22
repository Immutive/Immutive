using System.Threading;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class QualityHashPublicationTests
{
    [Theory]
    [InlineData("Array")]
    [InlineData("List")]
    [InlineData("Set")]
    [InlineData("HashSet")]
    [InlineData("SortedSet")]
    [InlineData("FrozenSet")]
    [InlineData("Dictionary")]
    [InlineData("HashDictionary")]
    [InlineData("SortedDictionary")]
    [InlineData("SortedArrayDictionary")]
    [InlineData("FrozenDictionary")]
    [InlineData("OrderedDictionary")]
    [InlineData("Stack")]
    [InlineData("Queue")]
    [InlineData("Deque")]
    [InlineData("MultiMap")]
    [InlineData("PriorityQueue")]
    public void Concurrent_first_hashes_publish_one_stable_value_and_later_calls_reuse_it(string kind)
    {
        var policy = new CountingPolicy();
        object snapshot = Create(kind, policy);
        object equivalent = Create(kind, policy);
        int expected = equivalent.GetHashCode();
        int beforeCold = policy.HashCalls;

        // The snapshot has not been hashed before these potentially concurrent calls.
        Parallel.For(0, 64, _ => Assert.Equal(expected, snapshot.GetHashCode()));
        Assert.True(policy.HashCalls > beforeCold);

        int afterCold = policy.HashCalls;
        for (int i = 0; i < 8; i++) Assert.Equal(expected, snapshot.GetHashCode());
        Parallel.For(0, 64, _ => Assert.Equal(expected, snapshot.GetHashCode()));
        Assert.Equal(afterCold, policy.HashCalls);
        Assert.True(snapshot.Equals(equivalent));
        Assert.True(equivalent.Equals(snapshot));
    }

    private static object Create(string kind, CountingPolicy policy)
    {
        int[] values = [3, 1, 2, 1];
        KeyValuePair<int, int>[] pairs = [new(3, 30), new(1, 10), new(2, 20)];
        return kind switch
        {
            "Array" => new ValueArray<int>(values, policy),
            "List" => new ValueList<int>(values, policy),
            "Set" => new ValueSet<int>(values, policy),
            "HashSet" => new ValueHashSet<int>(values, policy),
            "SortedSet" => new ValueSortedSet<int>(values, policy, policy),
            "FrozenSet" => new ValueFrozenSet<int>(values, policy),
            "Dictionary" => new ValueDictionary<int, int>(pairs, policy, policy),
            "HashDictionary" => new ValueHashDictionary<int, int>(pairs, policy, policy),
            "SortedDictionary" => new ValueSortedDictionary<int, int>(pairs, policy, policy, policy),
            "SortedArrayDictionary" => new ValueSortedArrayDictionary<int, int>(pairs, policy, policy, policy),
            "FrozenDictionary" => new ValueFrozenDictionary<int, int>(pairs, policy, policy),
            "OrderedDictionary" => new ValueOrderedDictionary<int, int>(pairs, policy, policy),
            "Stack" => new ValueStack<int>(values, policy),
            "Queue" => new ValueQueue<int>(values, policy),
            "Deque" => new ValueDeque<int>(values, policy),
            "MultiMap" => new ValueMultiMap<int, int>(pairs, policy, policy),
            "PriorityQueue" => new ValuePriorityQueue<int, int>([(3, 2), (1, 1), (2, 1)], policy, policy, policy),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private sealed class CountingPolicy : IEqualityComparer<int>, IComparer<int>
    {
        private int hashCalls;
        public int HashCalls => Volatile.Read(ref hashCalls);
        public bool Equals(int x, int y) => x == y;
        public int Compare(int x, int y) => x.CompareTo(y);
        public int GetHashCode(int value)
        {
            Interlocked.Increment(ref hashCalls);
            return value.GetHashCode();
        }
    }
}
