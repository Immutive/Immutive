using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class BuilderBoundaryContractTests
{
    private static readonly StringComparer Policy = StringComparer.OrdinalIgnoreCase;

    [Theory]
    [InlineData(ValueListStorage.Persistent)]
    [InlineData(ValueListStorage.Array)]
    public void List_builders_copy_inputs_and_preserve_snapshots_across_bulk_and_boundary_operations(ValueListStorage storage)
    {
        var input = new List<string?> { "A", null, "b" };
        var builder = new ValueListBuilder<string?>(input, storage, Policy);
        var original = builder.Build();
        input.Clear();
        Assert.Equal(3, builder.Count);
        Assert.False(builder.IsReadOnly);
        // Exercise the builder's comparer policy; Assert.Contains would perform its own lookup.
        bool containsEquivalent = builder.Contains("a");
        Assert.True(containsEquivalent);
        Assert.Equal(-1, builder.IndexOf("missing"));
        Assert.False(builder.Remove("missing"));
        var copied = new string?[] { "before", null, null, null, "after" };
        builder.CopyTo(copied, 1);
        Assert.Equal(new string?[] { "before", "A", null, "b", "after" }, copied);
        Assert.Equal(original.ToArray(), builder.ToArray());
        Assert.Equal(original.ToArray(), EnumerateNonGeneric<string?>(builder));
        var direct = new List<string?>();
        foreach (var item in builder) direct.Add(item);
        Assert.Equal(original.ToArray(), direct);

        Assert.Throws<ArgumentNullException>(() => builder.AddRange(null!));
        Assert.Throws<ArgumentNullException>(() => builder.InsertRange(0, null!));
        Assert.Throws<ArgumentNullException>(() => builder.RemoveAll(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.InsertRange(-1, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.InsertRange(builder.Count + 1, []));
        Assert.ThrowsAny<ArgumentException>(() => builder.RemoveRange(0, builder.Count + 1));
        Assert.Equal(original.ToArray(), builder.ToArray());

        builder.AddRange(["c", "d"]);
        builder.InsertRange(1, ["B"]);
        Assert.True(builder.Remove("a"));
        Assert.Equal(1, builder.RemoveAll(item => item is null));
        builder.RemoveRange(2, 2);
        ValueList<string?> list = builder.ToValueList();
        ValueArray<string?> array = builder.ToValueArray();
        Assert.Equal(new[] { "B", "b" }, list);
        Assert.True(list.Equals(array));
        Assert.Same(Policy, list.ElementComparer);
        Assert.Same(Policy, array.ElementComparer);
        builder.Clear();
        Assert.Empty(builder);
        Assert.Same(Policy, builder.Build().ElementComparer);
        builder.Add("later");
        Assert.Equal(new[] { "B", "b" }, list);
        Assert.Equal(new[] { "B", "b" }, array);
        Assert.Equal(new string?[] { "A", null, "b" }, original);
    }

    [Theory]
    [InlineData(ValueSetStorage.PersistentHash)]
    [InlineData(ValueSetStorage.Hash)]
    [InlineData(ValueSetStorage.Sorted)]
    [InlineData(ValueSetStorage.Frozen)]
    public void Set_builder_relations_and_collection_views_obey_the_stored_policy(ValueSetStorage storage)
    {
        var input = new List<string> { "A", "b" };
        var builder = new ValueSetBuilder<string>(input, storage, Policy,
            storage == ValueSetStorage.Sorted ? Policy : null);
        input.Clear();
        Assert.False(builder.IsReadOnly);
        ((ICollection<string>)builder).Add("a");
        Assert.Equal(2, builder.Count);
        ((ICollection<string>)builder).Add("C");
        var original = builder.Build();
        var reference = new HashSet<string>(["a", "B", "c"], Policy);
        string[][] others = [[], ["A"], ["A", "b", "C", "a"], ["a", "B", "C", "d"], ["missing"]];
        foreach (var other in others)
        {
            Assert.Equal(reference.IsSubsetOf(other), builder.IsSubsetOf(other));
            Assert.Equal(reference.IsSupersetOf(other), builder.IsSupersetOf(other));
            Assert.Equal(reference.IsProperSubsetOf(other), builder.IsProperSubsetOf(other));
            Assert.Equal(reference.IsProperSupersetOf(other), builder.IsProperSupersetOf(other));
            Assert.Equal(reference.Overlaps(other), builder.Overlaps(other));
            Assert.Equal(reference.SetEquals(other), builder.SetEquals(other));
        }
        Assert.Throws<ArgumentNullException>(() => builder.SetEquals(null!));
        Assert.Throws<ArgumentNullException>(() => builder.RemoveWhere(null!));
        Assert.Throws<ArgumentNullException>("other", () => builder.UnionWith(null!));
        Assert.Throws<ArgumentNullException>("other", () => builder.IntersectWith(null!));
        Assert.Throws<ArgumentNullException>("other", () => builder.ExceptWith(null!));
        Assert.Throws<ArgumentNullException>("other", () => builder.SymmetricExceptWith(null!));
        Assert.True(builder.SetEquals(original));
        var copy = new string[] { "before", "", "", "", "after" };
        builder.CopyTo(copy, 1);
        Assert.Equal("before", copy[0]);
        Assert.Equal("after", copy[copy.Length - 1]);
        Assert.True(reference.SetEquals(copy.Skip(1).Take(builder.Count)));
        Assert.True(reference.SetEquals(builder));
        Assert.Equal(builder.ToArray(), EnumerateNonGeneric<string>(builder));
        var direct = new List<string>();
        foreach (var item in builder) direct.Add(item);
        Assert.True(reference.SetEquals(direct));

        Assert.Equal(0, builder.RemoveWhere(item => Policy.Equals(item, "missing")));
        Assert.Equal(1, builder.RemoveWhere(item => Policy.Equals(item, "c")));
        Assert.False(builder.Remove("missing"));
        Assert.True(builder.SetEquals(["A", "B"]));
        builder.Clear();
        Assert.Empty(builder);
        Assert.Same(Policy, builder.Build().ElementComparer);
        Assert.True(original.SetEquals(reference));
    }

    [Theory]
    [InlineData(ValueDictionaryStorage.PersistentHash)]
    [InlineData(ValueDictionaryStorage.Hash)]
    [InlineData(ValueDictionaryStorage.Sorted)]
    [InlineData(ValueDictionaryStorage.SortedArray)]
    [InlineData(ValueDictionaryStorage.Frozen)]
    public void Dictionary_builders_distinguish_missing_keys_duplicate_keys_and_independent_snapshots(ValueDictionaryStorage storage)
    {
        var input = new List<KeyValuePair<string, string>> { new("A", "X") };
        var builder = new ValueDictionaryBuilder<string, string>(input, storage, Policy, Policy,
            storage is ValueDictionaryStorage.Sorted or ValueDictionaryStorage.SortedArray ? Policy : null);
        input.Clear();
        var original = builder.Build();
        Assert.Single(builder);
        Assert.Equal(new[] { "A" }, builder.Keys);
        Assert.Equal(new[] { "X" }, builder.Values);
        Assert.False(builder.TryGetValue("missing", out var absent));
        Assert.Null(absent);
        Assert.Throws<KeyNotFoundException>(() => builder["missing"]);
        Assert.True(builder.TryAdd("b", "Y"));
        Assert.False(builder.TryAdd("B", "different"));
        Assert.Equal("Y", builder["B"]);
        builder.Add("a", "x");
        Assert.Throws<ArgumentException>(() => builder.Add("A", "conflicting"));
        Assert.Throws<ArgumentNullException>(() => builder.TryAdd(null!, "value"));
        Assert.Throws<ArgumentNullException>("values", () => builder.AddRange(null!));
        Assert.Throws<ArgumentNullException>("values", () => builder.SetItems(null!));
        Assert.Throws<ArgumentNullException>("keys", () => builder.RemoveRange(null!));
        Assert.Equal(2, builder.Count);
        var previous = builder.Build();
        var direct = new List<KeyValuePair<string, string>>();
        foreach (var pair in builder) direct.Add(pair);
        Assert.Equal(builder.ToArray(), direct);
        Assert.Equal(builder.ToArray(), EnumerateNonGeneric<KeyValuePair<string, string>>(builder));
        builder["a"] = "changed";
        // A live key view is a valid input; removing must not invalidate its own traversal.
        builder.RemoveRange(builder.Keys);
        Assert.Empty(builder);
        Assert.Same(Policy, builder.Build().KeyComparer);
        Assert.Same(Policy, builder.Build().ValueComparer);
        builder.Add("later", "new");
        Assert.Equal("X", original["a"]);
        Assert.Single(original);
        Assert.Equal("X", previous["a"]);
        Assert.Equal("Y", previous["b"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ordered_dictionary_builders_preserve_positions_and_reject_conflicting_duplicates(bool fromInput)
    {
        var input = new List<KeyValuePair<string, string>> { new("B", "X"), new("a", "Y") };
        var builder = fromInput
            ? new ValueOrderedDictionaryBuilder<string, string>(input, Policy, Policy)
            : new ValueOrderedDictionaryBuilder<string, string>(Policy, Policy);
        if (!fromInput) foreach (var (key, value) in input) builder.Add(key, value);
        input.Clear();
        var original = builder.Build();
        Assert.Equal(2, builder.Count);
        Assert.True(builder.ContainsKey("b"));
        Assert.True(builder.TryGetValue("A", out var present));
        Assert.Equal("Y", present);
        Assert.False(builder.TryGetValue("missing", out var absent));
        Assert.Null(absent);
        Assert.Equal(new KeyValuePair<string, string>("B", "X"), builder.GetAt(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.GetAt(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.GetAt(builder.Count));
        builder.Add("b", "x");
        Assert.Throws<ArgumentException>(() => builder.Add("b", "conflicting"));
        Assert.Throws<ArgumentException>(() => builder.Insert(0, "b", "x"));
        Assert.Equal(new[] { "B", "a" }, builder.Keys);
        Assert.Equal(new[] { "X", "Y" }, builder.Values);
        var direct = new List<KeyValuePair<string, string>>();
        foreach (var pair in builder) direct.Add(pair);
        Assert.Equal(original.ToArray(), direct);
        Assert.Equal(original.ToArray(), builder.ToArray());
        Assert.Equal(original.ToArray(), EnumerateNonGeneric<KeyValuePair<string, string>>(builder));
        Assert.False(builder.Remove("missing"));
        builder.Insert(1, "C", "Z");
        builder.RemoveAt(0);
        Assert.True(builder.Remove("A"));
        Assert.Equal(new[] { "C" }, builder.Keys);
        builder.Clear();
        Assert.Empty(builder);
        Assert.Same(Policy, builder.Build().KeyComparer);
        Assert.Same(Policy, builder.Build().ValueComparer);
        Assert.False(builder.ContainsKey("c"));
        Assert.False(builder.TryGetValue("c", out var clearedValue));
        Assert.Null(clearedValue);
        Assert.False(builder.Remove("c"));
        builder.Add("c", "new");
        Assert.Single(builder);
        Assert.Equal(new KeyValuePair<string, string>("c", "new"), builder.GetAt(0));
        Assert.Equal("new", builder["C"]);
        Assert.Equal(new[] { "B", "a" }, original.Keys);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void Builder_construction_rejects_unknown_storage_and_incompatible_ordering_options(int invalidStorage)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ValueListBuilder<int>((ValueListStorage)invalidStorage));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ValueSetBuilder<int>((ValueSetStorage)invalidStorage));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ValueDictionaryBuilder<int, int>((ValueDictionaryStorage)invalidStorage));
        Assert.Throws<ArgumentException>(() => new ValueSetBuilder<int>(ValueSetStorage.Hash, orderingComparer: Comparer<int>.Default));
        Assert.Throws<ArgumentException>(() => new ValueDictionaryBuilder<int, int>(ValueDictionaryStorage.Frozen, orderingComparer: Comparer<int>.Default));
        Assert.Throws<NotSupportedException>(() => new ValueSetBuilder<string>(ValueSetStorage.Sorted, Policy));
        Assert.Throws<NotSupportedException>(() => new ValueDictionaryBuilder<string, string>(ValueDictionaryStorage.SortedArray, Policy));
    }

    [Fact]
    public void All_builder_source_constructors_reject_null()
    {
        Action[] calls =
        [
            () => new ValueListBuilder<int>(items: null!),
            () => new ValueSetBuilder<int>(items: null!),
            () => new ValueDictionaryBuilder<int, int>(items: null!),
            () => new ValueOrderedDictionaryBuilder<int, int>(items: null!),
            () => new ValueStackBuilder<int>(topFirst: null!),
            () => new ValueQueueBuilder<int>(dequeueOrder: null!),
            () => new ValueDequeBuilder<int>(value: null!),
            () => new ValueMultiMapBuilder<int, int>(value: null!),
            () => new ValuePriorityQueueBuilder<int, int>(value: null!)
        ];
        foreach (var call in calls) Assert.Throws<ArgumentNullException>(call);
    }

    [Fact]
    public void Stack_and_queue_builders_distinguish_null_elements_from_empty_try_results()
    {
        var input = new List<string?> { "A", null };
        var stack = new ValueStackBuilder<string?>(input, Policy);
        var queue = new ValueQueueBuilder<string?>(input, Policy);
        input.Clear();
        var originalStack = stack.Build();
        var originalQueue = queue.Build();
        Assert.Equal(2, stack.Count);
        Assert.Equal(2, queue.Count);
        Assert.Equal("A", stack.Peek());
        Assert.Equal("A", queue.Peek());
        Assert.Equal(originalStack.ToArray(), stack.ToArray());
        Assert.Equal(originalQueue.ToArray(), queue.ToArray());
        Assert.Equal(originalStack.ToArray(), EnumerateNonGeneric<string?>(stack));
        Assert.Equal(originalQueue.ToArray(), EnumerateNonGeneric<string?>(queue));
        var stackItems = new List<string?>();
        var queueItems = new List<string?>();
        foreach (var item in stack) stackItems.Add(item);
        foreach (var item in queue) queueItems.Add(item);
        Assert.Equal(originalStack.ToArray(), stackItems);
        Assert.Equal(originalQueue.ToArray(), queueItems);
        Assert.True(stack.TryPop(out var firstStack));
        Assert.True(queue.TryDequeue(out var firstQueue));
        Assert.Equal("A", firstStack);
        Assert.Equal("A", firstQueue);
        Assert.True(stack.TryPop(out var nullStack));
        Assert.True(queue.TryDequeue(out var nullQueue));
        Assert.Null(nullStack);
        Assert.Null(nullQueue);
        Assert.False(stack.TryPop(out var emptyStack));
        Assert.False(queue.TryDequeue(out var emptyQueue));
        Assert.Null(emptyStack);
        Assert.Null(emptyQueue);
        Assert.Throws<InvalidOperationException>(() => stack.Peek());
        Assert.Throws<InvalidOperationException>(() => stack.Pop());
        Assert.Throws<InvalidOperationException>(() => queue.Peek());
        Assert.Throws<InvalidOperationException>(() => queue.Dequeue());
        stack.Push("later");
        queue.Enqueue("later");
        stack.Clear();
        queue.Clear();
        Assert.Empty(stack);
        Assert.Empty(queue);
        Assert.Same(Policy, stack.Build().ElementComparer);
        Assert.Same(Policy, queue.Build().ElementComparer);
        Assert.Equal(new string?[] { "A", null }, originalStack);
        Assert.Equal(new string?[] { "A", null }, originalQueue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Specialized_builders_preserve_external_source_policies_and_handle_empty_transitions(bool external)
    {
        IValueDeque<string> dequeSource = new ValueDeque<string>(["first"], Policy);
        if (external) dequeSource = new ExternalDeque(dequeSource);
        var deque = new ValueDequeBuilder<string>(dequeSource);
        deque.AddLast("last");
        var originalDeque = deque.Build();
        Assert.Equal("first", deque.RemoveFirst());
        Assert.Equal("last", deque.RemoveLast());
        Assert.Throws<InvalidOperationException>(() => deque.RemoveFirst());
        Assert.Throws<InvalidOperationException>(() => deque.RemoveLast());
        deque.AddLast("later");
        deque.Clear();
        Assert.Equal(0, deque.Count);
        Assert.Same(Policy, deque.Build().ElementComparer);
        Assert.Equal(new[] { "first", "last" }, originalDeque);
        Assert.Equal(new[] { "first" }, dequeSource);

        IValueMultiMap<string, string> mapSource = new ValueMultiMap<string, string>([new("A", "X")], Policy, Policy);
        if (external) mapSource = new ExternalMultiMap(mapSource);
        var map = new ValueMultiMapBuilder<string, string>(mapSource);
        var originalMap = map.Build();
        map.Add("a", "Y");
        map.Add("A", "y");
        Assert.Equal(2, map.PairCount);
        map.RemoveKey("missing");
        map.Remove("a", "x");
        Assert.True(map.Build()["A"].SetEquals(["Y"]));
        map.RemoveKey("a");
        Assert.Equal(0, map.Count);
        Assert.Equal(0, map.PairCount);
        map.Add("later", "new");
        map.Clear();
        Assert.Empty(map.Build());
        Assert.Same(Policy, map.Build().KeyComparer);
        Assert.Same(Policy, map.Build().ValueComparer);
        Assert.True(originalMap["A"].SetEquals(["X"]));
        Assert.True(mapSource["A"].SetEquals(["X"]));

        IValuePriorityQueue<string, string> queueSource = new ValuePriorityQueue<string, string>([("first", "A")], Policy, Policy, Policy);
        if (external) queueSource = new ExternalPriorityQueue(queueSource);
        var queue = new ValuePriorityQueueBuilder<string, string>(queueSource);
        var originalQueue = queue.Build();
        Assert.Same(Policy, queue.OrderingComparer);
        queue.Enqueue("second", "a");
        Assert.Equal(("first", "A"), queue.Dequeue());
        Assert.Equal(("second", "A"), queue.Dequeue());
        Assert.Throws<InvalidOperationException>(() => queue.Dequeue());
        queue.Enqueue("later", "B");
        queue.Clear();
        Assert.Equal(0, queue.Count);
        Assert.Empty(queue.Build());
        Assert.Same(Policy, queue.Build().PriorityComparer);
        Assert.Same(Policy, queue.Build().ElementComparer);
        Assert.Equal(("first", "A"), originalQueue.Peek());
        Assert.Equal(("first", "A"), queueSource.Peek());

        Assert.Empty(new ValueDequeBuilder<int>().Build());
        Assert.Empty(new ValueMultiMapBuilder<int, int>().Build());
        Assert.Empty(new ValuePriorityQueueBuilder<int, int>().Build());
        var configuredMap = new ValueMultiMapBuilder<string, string>(Policy, Policy);
        configuredMap.Add("A", "X");
        configuredMap.Add("a", "x");
        Assert.Equal(1, configuredMap.PairCount);
        Assert.Same(Policy, configuredMap.Build()["A"].ElementComparer);
    }

    private static T[] EnumerateNonGeneric<T>(IEnumerable source)
    {
        var result = new List<T>();
        var enumerator = source.GetEnumerator();
        try
        {
            while (enumerator.MoveNext()) result.Add((T)enumerator.Current!);
        }
        finally
        {
            (enumerator as IDisposable)?.Dispose();
        }
        return result.ToArray();
    }

    private sealed class ExternalDeque(IValueDeque<string> inner) : IValueDeque<string>
    {
        public IEqualityComparer<string> ElementComparer => inner.ElementComparer;
        public int Count => inner.Count;
        public bool IsEmpty => inner.IsEmpty;
        public string PeekFirst() => inner.PeekFirst();
        public string PeekLast() => inner.PeekLast();
        public IValueDeque<string> AddFirst(string item) => new ExternalDeque(inner.AddFirst(item));
        public IValueDeque<string> AddLast(string item) => new ExternalDeque(inner.AddLast(item));
        public IValueDeque<string> RemoveFirst() => new ExternalDeque(inner.RemoveFirst());
        public IValueDeque<string> RemoveLast() => new ExternalDeque(inner.RemoveLast());
        public IValueDeque<string> Clear() => new ExternalDeque(inner.Clear());
        public bool Equals(IValueDeque<string>? other) => inner.Equals(other);
        public override bool Equals(object? other) => other is IValueDeque<string> deque && Equals(deque);
        public override int GetHashCode() => inner.GetHashCode();
        public IEnumerator<string> GetEnumerator() => inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // A conforming external map can use a nonpersistent set representation for its groups.
    private sealed class ExternalMultiMap(IValueMultiMap<string, string> inner) : IValueMultiMap<string, string>
    {
        public IEqualityComparer<string> KeyComparer => inner.KeyComparer;
        public IEqualityComparer<string> ValueComparer => inner.ValueComparer;
        public int Count => inner.Count;
        public int PairCount => inner.PairCount;
        public IEnumerable<string> Keys => inner.Keys;
        public IEnumerable<IValueSet<string>> Values => inner.Values.Select(values => values.ToValueHashSet());
        public IValueSet<string> this[string key] => inner[key].ToValueHashSet();
        public bool ContainsKey(string key) => inner.ContainsKey(key);
        public bool Contains(string key, string value) => inner.Contains(key, value);
        public bool TryGetValue(string key, [MaybeNullWhen(false)] out IValueSet<string> value)
        {
            if (inner.TryGetValue(key, out var values)) { value = values.ToValueHashSet(); return true; }
            value = null; return false;
        }
#if NETFRAMEWORK
        bool IReadOnlyDictionary<string, IValueSet<string>>.TryGetValue(string key, out IValueSet<string> value)
            => TryGetValue(key, out value!);
#endif
        public IValueMultiMap<string, string> Add(string key, string value) => new ExternalMultiMap(inner.Add(key, value));
        public IValueMultiMap<string, string> Remove(string key, string value) => new ExternalMultiMap(inner.Remove(key, value));
        public IValueMultiMap<string, string> RemoveKey(string key) => new ExternalMultiMap(inner.RemoveKey(key));
        public IValueMultiMap<string, string> Clear() => new ExternalMultiMap(inner.Clear());
        public bool Equals(IValueMultiMap<string, string>? other) => inner.Equals(other);
        public override bool Equals(object? other) => other is IValueMultiMap<string, string> map && Equals(map);
        public override int GetHashCode() => inner.GetHashCode();
        public IEnumerator<KeyValuePair<string, IValueSet<string>>> GetEnumerator()
        {
            foreach (var (key, values) in inner) yield return new(key, values.ToValueHashSet());
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ExternalPriorityQueue(IValuePriorityQueue<string, string> inner) : IValuePriorityQueue<string, string>
    {
        public IComparer<string> OrderingComparer => inner.OrderingComparer;
        public IEqualityComparer<string> PriorityComparer => inner.PriorityComparer;
        public IEqualityComparer<string> ElementComparer => inner.ElementComparer;
        public int Count => inner.Count;
        public bool IsEmpty => inner.IsEmpty;
        public (string Element, string Priority) Peek() => inner.Peek();
        public IValuePriorityQueue<string, string> Enqueue(string element, string priority) => new ExternalPriorityQueue(inner.Enqueue(element, priority));
        public IValuePriorityQueue<string, string> Dequeue() => new ExternalPriorityQueue(inner.Dequeue());
        public IValuePriorityQueue<string, string> Clear() => new ExternalPriorityQueue(inner.Clear());
        public bool Equals(IValuePriorityQueue<string, string>? other) => inner.Equals(other);
        public override bool Equals(object? other) => other is IValuePriorityQueue<string, string> queue && Equals(queue);
        public override int GetHashCode() => inner.GetHashCode();
        public IEnumerator<(string Element, string Priority)> GetEnumerator() => inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
