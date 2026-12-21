using FsCheck.Xunit;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class SpecializedBuilderModelProperties
{
    private static readonly string[] Keys = ["k0", "K0", "k1", "K1", "k2", "K2"];
    private static readonly string?[] Elements = [null, "", "a", "A", "b", "B", "c", "C"];

    // FsCheck shrinks both the operation list and its integer operands. Small domains
    // deliberately produce duplicate pairs, equivalent priorities and empty transitions.
    [Property(MaxTest = 100, EndSize = 64, Replay = "20261216,11400714819323198485")]
    public void Multimap_builder_matches_independent_groups_across_freezes_and_branches(int[] commands)
    {
        var keys = StringComparer.OrdinalIgnoreCase;
        var values = new CollidingTextComparer();
        var builder = new ValueMultiMapBuilder<string, string?>(keys, values);
        var model = new Dictionary<string, HashSet<string?>>(keys);
        var history = new List<MapSnapshot>();
        RememberMap(builder, model, history, keys, values);

        foreach (var command in commands)
        {
            var word = unchecked((uint)command);
            var key = Keys[(int)(word / 11 % Keys.Length)];
            var value = Elements[(int)(word / 3 % Elements.Length)];
            switch (word % 11)
            {
                case 0:
                case 1:
                case 2:
                    builder.Add(key, value);
                    AddPair(model, key, value, values);
                    break;
                case 3:
                    builder.Remove(key, value);
                    if (model.TryGetValue(key, out var group))
                    {
                        group.Remove(value);
                        if (group.Count == 0) model.Remove(key);
                    }
                    break;
                case 4:
                    builder.RemoveKey(key);
                    model.Remove(key);
                    break;
                case 5:
                    builder.Clear();
                    model.Clear();
                    break;
                case 6:
                    RememberMap(builder, model, history, keys, values);
                    break;
                case 7:
                    var frozen = RememberMap(builder, model, history, keys, values);
                    var repeated = builder.Build();
                    Assert.True(frozen.Actual.Equals(repeated));
                    Assert.Equal(frozen.Hash, repeated.GetHashCode());
                    builder = repeated.ToBuilder();
                    break;
                case 8:
                    var previous = history[(int)(word / 11 % history.Count)];
                    builder = previous.Actual.ToBuilder();
                    model = CopyGroups(previous.Expected, keys, values);
                    break;
                case 9:
                    builder.Add(key, value);
                    builder.Add(key.ToUpperInvariant(), value?.ToUpperInvariant());
                    AddPair(model, key, value, values);
                    AddPair(model, key.ToUpperInvariant(), value?.ToUpperInvariant(), values);
                    break;
                case 10:
                    Assert.Throws<ArgumentNullException>(() => builder.Add(null!, value));
                    Assert.Throws<ArgumentNullException>(() => builder.Remove(null!, value));
                    Assert.Throws<ArgumentNullException>(() => builder.RemoveKey(null!));
                    break;
            }

            // Do not Build here: consecutive edits must exercise uncommitted groups.
            AssertMapBuilder(builder, model, keys, values);
            CheckMapHistory(history, keys, values);
        }

        RememberMap(builder, model, history, keys, values);
        builder.Clear();
        model.Clear();
        AssertMapBuilder(builder, model, keys, values);
        AssertMap(builder.Build(), model, keys, values);
        CheckMapHistory(history, keys, values);
    }

    [Property(MaxTest = 100, EndSize = 64, Replay = "20261217,11400714819323198485")]
    public void Priority_builder_matches_independent_fifo_buckets(int[] commands, bool descending)
    {
        var priorities = StringComparer.OrdinalIgnoreCase;
        IComparer<string> order = descending
            ? Comparer<string>.Create((left, right) => priorities.Compare(right, left))
            : priorities;
        var elements = new CollidingTextComparer();
        var builder = new ValuePriorityQueueBuilder<string?, string>(order, priorities, elements);
        var model = new List<PriorityBucket>();
        var history = new List<PrioritySnapshot>();
        RememberPriority(builder, model, history, order, priorities, elements);

        foreach (var command in commands)
        {
            var word = unchecked((uint)command);
            var priority = Keys[(int)(word / 12 % Keys.Length)];
            var element = Elements[(int)(word / 3 % Elements.Length)];
            switch (word % 12)
            {
                case 0:
                case 1:
                case 2:
                case 3:
                case 4:
                    builder.Enqueue(element, priority);
                    EnqueueModel(model, element, priority, priorities);
                    break;
                case 5:
                    if (model.Count == 0)
                        Assert.Throws<InvalidOperationException>(() => builder.Dequeue());
                    else
                        Assert.Equal(DequeueModel(model, order), builder.Dequeue());
                    break;
                case 6:
                    builder.Clear();
                    model.Clear();
                    break;
                case 7:
                    RememberPriority(builder, model, history, order, priorities, elements);
                    break;
                case 8:
                    var frozen = RememberPriority(builder, model, history, order, priorities, elements);
                    var repeated = builder.Build();
                    Assert.True(frozen.Actual.Equals(repeated));
                    Assert.Equal(frozen.Hash, repeated.GetHashCode());
                    builder = repeated.ToBuilder();
                    break;
                case 9:
                    var previous = history[(int)(word / 12 % history.Count)];
                    builder = previous.Actual.ToBuilder();
                    model = CopyBuckets(previous.Expected);
                    break;
                case 10:
                    Assert.Throws<ArgumentNullException>(() => builder.Enqueue(element, null!));
                    break;
                case 11:
                    builder.Enqueue(element, priority);
                    builder.Enqueue(element?.ToUpperInvariant(), priority.ToUpperInvariant());
                    EnqueueModel(model, element, priority, priorities);
                    EnqueueModel(model, element?.ToUpperInvariant(), priority.ToUpperInvariant(), priorities);
                    break;
            }

            AssertPriorityBuilder(builder, model, order, priorities, elements);
            CheckPriorityHistory(history, order, priorities, elements);
        }

        RememberPriority(builder, model, history, order, priorities, elements);
        while (model.Count != 0)
        {
            Assert.Equal(DequeueModel(model, order), builder.Dequeue());
            AssertPriorityBuilder(builder, model, order, priorities, elements);
            CheckPriorityHistory(history, order, priorities, elements);
        }
        Assert.Throws<InvalidOperationException>(() => builder.Dequeue());
        AssertPriority(builder.Build(), [], order, priorities, elements);
        CheckPriorityHistory(history, order, priorities, elements);
    }

    [Property(MaxTest = 100, EndSize = 64, Replay = "20261218,11400714819323198485")]
    public void Deque_builder_matches_independent_list_at_both_ends(int[] commands)
    {
        var elements = new CollidingTextComparer();
        var builder = new ValueDeque<string?>([], elements).ToBuilder();
        var model = new List<string?>();
        var history = new List<DequeSnapshot>();
        RememberDeque(builder, model, history, elements);

        foreach (var command in commands)
        {
            var word = unchecked((uint)command);
            var element = Elements[(int)(word / 3 % Elements.Length)];
            switch (word % 10)
            {
                case 0:
                case 1:
                    builder.AddFirst(element);
                    model.Insert(0, element);
                    break;
                case 2:
                case 3:
                    builder.AddLast(element);
                    model.Add(element);
                    break;
                case 4:
                    if (model.Count == 0)
                        Assert.Throws<InvalidOperationException>(() => builder.RemoveFirst());
                    else
                    {
                        Assert.Equal(model[0], builder.RemoveFirst());
                        model.RemoveAt(0);
                    }
                    break;
                case 5:
                    if (model.Count == 0)
                        Assert.Throws<InvalidOperationException>(() => builder.RemoveLast());
                    else
                    {
                        Assert.Equal(model[model.Count - 1], builder.RemoveLast());
                        model.RemoveAt(model.Count - 1);
                    }
                    break;
                case 6:
                    builder.Clear();
                    model.Clear();
                    break;
                case 7:
                    RememberDeque(builder, model, history, elements);
                    break;
                case 8:
                    var frozen = RememberDeque(builder, model, history, elements);
                    var repeated = builder.Build();
                    Assert.True(frozen.Actual.Equals(repeated));
                    Assert.Equal(frozen.Hash, repeated.GetHashCode());
                    builder = repeated.ToBuilder();
                    break;
                case 9:
                    var previous = history[(int)(word / 10 % history.Count)];
                    builder = previous.Actual.ToBuilder();
                    model = new List<string?>(previous.Expected);
                    break;
            }

            Assert.Equal(model.Count, builder.Count);
            Assert.Same(elements, builder.ElementComparer);
            CheckDequeHistory(history, elements);
        }

        RememberDeque(builder, model, history, elements);
        while (model.Count != 0)
        {
            if (model.Count % 2 == 0)
            {
                Assert.Equal(model[0], builder.RemoveFirst());
                model.RemoveAt(0);
            }
            else
            {
                Assert.Equal(model[model.Count - 1], builder.RemoveLast());
                model.RemoveAt(model.Count - 1);
            }
            Assert.Equal(model.Count, builder.Count);
            CheckDequeHistory(history, elements);
        }
        Assert.Throws<InvalidOperationException>(() => builder.RemoveFirst());
        Assert.Throws<InvalidOperationException>(() => builder.RemoveLast());
        AssertDeque(builder.Build(), [], elements);
        CheckDequeHistory(history, elements);
    }

    private static void AddPair(Dictionary<string, HashSet<string?>> model, string key, string? value,
        IEqualityComparer<string?> values)
    {
        if (!model.TryGetValue(key, out var group))
        {
            group = new HashSet<string?>(values);
            model.Add(key, group);
        }
        group.Add(value);
    }

    private static Dictionary<string, HashSet<string?>> CopyGroups(
        Dictionary<string, HashSet<string?>> source, IEqualityComparer<string> keys,
        IEqualityComparer<string?> values)
    {
        var copy = new Dictionary<string, HashSet<string?>>(keys);
        foreach (var pair in source) copy.Add(pair.Key, new HashSet<string?>(pair.Value, values));
        return copy;
    }

    private static void AssertMapBuilder(ValueMultiMapBuilder<string, string?> actual,
        Dictionary<string, HashSet<string?>> expected, IEqualityComparer<string> keys,
        IEqualityComparer<string?> values)
    {
        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(expected.Values.Sum(group => group.Count), actual.PairCount);
        Assert.Same(keys, actual.KeyComparer);
        Assert.Same(values, actual.ValueComparer);
    }

    private static void AssertMap(IValueMultiMap<string, string?> actual,
        Dictionary<string, HashSet<string?>> expected, IEqualityComparer<string> keys,
        IEqualityComparer<string?> values)
    {
        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(expected.Values.Sum(group => group.Count), actual.PairCount);
        Assert.Same(keys, actual.KeyComparer);
        Assert.Same(values, actual.ValueComparer);
        Assert.Equal(expected.Count, actual.ToArray().Length);
        Assert.True(new HashSet<string>(actual.Keys, keys).SetEquals(expected.Keys));
        foreach (var key in Keys)
        {
            var found = expected.TryGetValue(key, out var expectedGroup);
            Assert.Equal(found, actual.ContainsKey(key));
            Assert.Equal(found, actual.TryGetValue(key, out var actualGroup));
            if (found)
            {
                Assert.NotNull(actualGroup);
                Assert.Same(values, actualGroup.ElementComparer);
                Assert.Equal(expectedGroup!.Count, actualGroup.Count);
                Assert.True(expectedGroup.SetEquals(actualGroup));
                Assert.True(expectedGroup.SetEquals(actual[key]));
            }
            else Assert.Null(actualGroup);
            foreach (var value in Elements)
                Assert.Equal(found && expectedGroup!.Contains(value), actual.Contains(key, value));
        }
    }

    private static MapSnapshot RememberMap(ValueMultiMapBuilder<string, string?> builder,
        Dictionary<string, HashSet<string?>> model, List<MapSnapshot> history,
        IEqualityComparer<string> keys, IEqualityComparer<string?> values)
    {
        var snapshot = new MapSnapshot(builder.Build(), CopyGroups(model, keys, values));
        AssertMap(snapshot.Actual, snapshot.Expected, keys, values);
        history.Add(snapshot);
        return snapshot;
    }

    private static void CheckMapHistory(IEnumerable<MapSnapshot> history,
        IEqualityComparer<string> keys, IEqualityComparer<string?> values)
    {
        foreach (var snapshot in history)
        {
            AssertMap(snapshot.Actual, snapshot.Expected, keys, values);
            Assert.Equal(snapshot.Hash, snapshot.Actual.GetHashCode());
            // These exact captures test stability of this particular snapshot and its
            // previously obtained views; AssertMap still supplies the independent oracle.
            Assert.Equal(snapshot.SavedKeys, snapshot.Actual.Keys.ToArray());
            Assert.Equal(snapshot.SavedKeys, snapshot.Keys.ToArray());
            AssertSavedGroups(snapshot.SavedValues, snapshot.Actual.Values, values);
            AssertSavedGroups(snapshot.SavedValues, snapshot.Values, values);
            var entries = snapshot.Actual.ToArray();
            Assert.Equal(snapshot.SavedEntries.Length, entries.Length);
            for (var i = 0; i < entries.Length; i++)
            {
                Assert.Equal(snapshot.SavedEntries[i].Key, entries[i].Key);
                Assert.Equal(snapshot.SavedEntries[i].Values, entries[i].Value.ToArray());
            }
        }
    }

    private static void AssertSavedGroups(string?[][] expected, IEnumerable<IValueSet<string?>> actual,
        IEqualityComparer<string?> values)
    {
        var groups = actual.ToArray();
        Assert.Equal(expected.Length, groups.Length);
        for (var i = 0; i < groups.Length; i++)
        {
            Assert.Same(values, groups[i].ElementComparer);
            Assert.Equal(expected[i], groups[i].ToArray());
        }
    }

    private static void EnqueueModel(List<PriorityBucket> model, string? element, string priority,
        IEqualityComparer<string> priorities)
    {
        var bucket = model.Find(candidate => priorities.Equals(candidate.Representative, priority));
        if (bucket is null)
        {
            bucket = new PriorityBucket(priority, []);
            model.Add(bucket);
        }
        bucket.Elements.Add(element);
    }

    private static (string? Element, string Priority) DequeueModel(List<PriorityBucket> model,
        IComparer<string> order)
    {
        var bucket = model.OrderBy(candidate => candidate.Representative, order).First();
        var entry = (bucket.Elements[0], bucket.Representative);
        bucket.Elements.RemoveAt(0);
        if (bucket.Elements.Count == 0) model.Remove(bucket);
        return entry;
    }

    private static List<PriorityBucket> CopyBuckets(IEnumerable<PriorityBucket> model) =>
        model.Select(bucket => new PriorityBucket(bucket.Representative, bucket.Elements)).ToList();

    private static (string? Element, string Priority)[] OrderedEntries(IEnumerable<PriorityBucket> model,
        IComparer<string> order) => model.OrderBy(bucket => bucket.Representative, order)
            .SelectMany(bucket => bucket.Elements.Select(element => (element, bucket.Representative))).ToArray();

    private static void AssertPriorityBuilder(ValuePriorityQueueBuilder<string?, string> actual,
        List<PriorityBucket> model, IComparer<string> order, IEqualityComparer<string> priorities,
        IEqualityComparer<string?> elements)
    {
        Assert.Equal(model.Sum(bucket => bucket.Elements.Count), actual.Count);
        Assert.Same(order, actual.OrderingComparer);
        Assert.Same(priorities, actual.PriorityComparer);
        Assert.Same(elements, actual.ElementComparer);
    }

    private static void AssertPriority(IValuePriorityQueue<string?, string> actual,
        (string? Element, string Priority)[] expected, IComparer<string> order,
        IEqualityComparer<string> priorities, IEqualityComparer<string?> elements)
    {
        Assert.Equal(expected.Length, actual.Count);
        Assert.Equal(expected.Length == 0, actual.IsEmpty);
        Assert.Equal(expected, actual.ToArray());
        Assert.Same(order, actual.OrderingComparer);
        Assert.Same(priorities, actual.PriorityComparer);
        Assert.Same(elements, actual.ElementComparer);
        if (expected.Length == 0) Assert.Throws<InvalidOperationException>(() => actual.Peek());
        else Assert.Equal(expected[0], actual.Peek());
    }

    private static PrioritySnapshot RememberPriority(ValuePriorityQueueBuilder<string?, string> builder,
        List<PriorityBucket> model, List<PrioritySnapshot> history, IComparer<string> order,
        IEqualityComparer<string> priorities, IEqualityComparer<string?> elements)
    {
        var snapshot = new PrioritySnapshot(builder.Build(), CopyBuckets(model));
        var expected = OrderedEntries(model, order);
        AssertPriority(snapshot.Actual, expected, order, priorities, elements);
        var found = snapshot.Actual.TryDequeue(out var element, out var priority, out var rest);
        Assert.Equal(expected.Length != 0, found);
        if (found)
        {
            Assert.Equal(expected[0], (element, priority));
            AssertPriority(rest, expected.Skip(1).ToArray(), order, priorities, elements);
        }
        else
        {
            Assert.Null(element);
            Assert.Null(priority);
            Assert.Same(snapshot.Actual, rest);
        }
        history.Add(snapshot);
        return snapshot;
    }

    private static void CheckPriorityHistory(IEnumerable<PrioritySnapshot> history, IComparer<string> order,
        IEqualityComparer<string> priorities, IEqualityComparer<string?> elements)
    {
        foreach (var snapshot in history)
        {
            AssertPriority(snapshot.Actual, OrderedEntries(snapshot.Expected, order), order, priorities, elements);
            Assert.Equal(snapshot.Hash, snapshot.Actual.GetHashCode());
        }
    }

    private static void AssertDeque(IValueDeque<string?> actual, string?[] expected,
        IEqualityComparer<string?> elements)
    {
        Assert.Equal(expected.Length, actual.Count);
        Assert.Equal(expected.Length == 0, actual.IsEmpty);
        Assert.Equal(expected, actual.ToArray());
        Assert.Same(elements, actual.ElementComparer);
        if (expected.Length == 0)
        {
            Assert.Throws<InvalidOperationException>(() => actual.PeekFirst());
            Assert.Throws<InvalidOperationException>(() => actual.PeekLast());
        }
        else
        {
            Assert.Equal(expected[0], actual.PeekFirst());
            Assert.Equal(expected[expected.Length - 1], actual.PeekLast());
        }
    }

    private static DequeSnapshot RememberDeque(ValueDequeBuilder<string?> builder, List<string?> model,
        List<DequeSnapshot> history, IEqualityComparer<string?> elements)
    {
        var snapshot = new DequeSnapshot(builder.Build(), model.ToArray());
        AssertDeque(snapshot.Actual, snapshot.Expected, elements);
        var firstFound = snapshot.Actual.TryRemoveFirst(out var first, out var afterFirst);
        var lastFound = snapshot.Actual.TryRemoveLast(out var last, out var afterLast);
        Assert.Equal(model.Count != 0, firstFound);
        Assert.Equal(firstFound, lastFound);
        if (firstFound)
        {
            Assert.Equal(model[0], first);
            Assert.Equal(model[model.Count - 1], last);
            AssertDeque(afterFirst, model.Skip(1).ToArray(), elements);
            AssertDeque(afterLast, model.Take(model.Count - 1).ToArray(), elements);
        }
        else
        {
            Assert.Null(first);
            Assert.Null(last);
            Assert.Same(snapshot.Actual, afterFirst);
            Assert.Same(snapshot.Actual, afterLast);
        }
        history.Add(snapshot);
        return snapshot;
    }

    private static void CheckDequeHistory(IEnumerable<DequeSnapshot> history,
        IEqualityComparer<string?> elements)
    {
        foreach (var snapshot in history)
        {
            AssertDeque(snapshot.Actual, snapshot.Expected, elements);
            Assert.Equal(snapshot.Hash, snapshot.Actual.GetHashCode());
        }
    }

    private sealed class CollidingTextComparer : IEqualityComparer<string?>
    {
        public bool Equals(string? left, string? right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);
        public int GetHashCode(string? value) => 0;
    }

    private sealed class MapSnapshot(ValueMultiMap<string, string?> actual,
        Dictionary<string, HashSet<string?>> expected)
    {
        public ValueMultiMap<string, string?> Actual { get; } = actual;
        public Dictionary<string, HashSet<string?>> Expected { get; } = expected;
        public int Hash { get; } = actual.GetHashCode();
        public IEnumerable<string> Keys { get; } = actual.Keys;
        public IEnumerable<IValueSet<string?>> Values { get; } = actual.Values;
        public string[] SavedKeys { get; } = actual.Keys.ToArray();
        public string?[][] SavedValues { get; } = actual.Values.Select(group => group.ToArray()).ToArray();
        public (string Key, string?[] Values)[] SavedEntries { get; } =
            actual.Select(pair => (pair.Key, pair.Value.ToArray())).ToArray();
    }

    private sealed class PriorityBucket(string representative, IEnumerable<string?> elements)
    {
        public string Representative { get; } = representative;
        public List<string?> Elements { get; } = new(elements);
    }

    private sealed class PrioritySnapshot(ValuePriorityQueue<string?, string> actual,
        List<PriorityBucket> expected)
    {
        public ValuePriorityQueue<string?, string> Actual { get; } = actual;
        public List<PriorityBucket> Expected { get; } = expected;
        public int Hash { get; } = actual.GetHashCode();
    }

    private sealed class DequeSnapshot(ValueDeque<string?> actual, string?[] expected)
    {
        public ValueDeque<string?> Actual { get; } = actual;
        public string?[] Expected { get; } = expected;
        public int Hash { get; } = actual.GetHashCode();
    }
}
