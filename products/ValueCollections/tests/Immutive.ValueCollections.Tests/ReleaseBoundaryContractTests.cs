using System.Collections;
using System.Collections.Immutable;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class ReleaseBoundaryContractTests
{
    [Fact]
    public void Default_stack_enumerators_have_no_elements_before_or_after_reset()
    {
        var direct = default(ValueStack<string>.Enumerator);
        Assert.False(direct.MoveNext());
        Assert.False(direct.MoveNext());
        direct.Reset();
        Assert.False(direct.MoveNext());
        direct.Dispose();

        using IEnumerator<string> generic = default(ValueStack<string>.Enumerator);
        IEnumerator nongeneric = generic;
        Assert.False(generic.MoveNext());
        nongeneric.Reset();
        Assert.False(nongeneric.MoveNext());
    }

    [Fact]
    public void Default_ordered_dictionary_enumerators_obey_empty_current_and_reset_states()
    {
        var direct = default(ValueOrderedDictionary<string, string>.Enumerator);
        Assert.Equal(default, direct.Current);
        Assert.False(direct.MoveNext());
        Assert.Equal(default, direct.Current);
        Assert.False(direct.MoveNext());
        direct.Dispose();

        using IEnumerator<KeyValuePair<string, string>> generic =
            default(ValueOrderedDictionary<string, string>.Enumerator);
        IEnumerator nongeneric = generic;
        Assert.Equal(default, generic.Current);
        Assert.Throws<InvalidOperationException>(() => nongeneric.Current);
        Assert.False(generic.MoveNext());
        Assert.Equal(default, generic.Current);
        Assert.Throws<InvalidOperationException>(() => nongeneric.Current);
        nongeneric.Reset();
        Assert.Equal(default, generic.Current);
        Assert.Throws<InvalidOperationException>(() => nongeneric.Current);
        Assert.False(nongeneric.MoveNext());
    }

    [Theory]
    [InlineData("sorted")]
    [InlineData("sorted-array")]
    public void Missing_sorted_dictionary_indexers_throw_without_changing_the_snapshot(string kind)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        KeyValuePair<string, string>[][] inputs = [[], [new("B", "two"), new("a", "one")]];
        foreach (var input in inputs)
        {
            var source = CreateMap(kind, input, policy, policy, policy);
            var retained = source.ToArray();
            int hash = source.GetHashCode();

            Assert.False(source.ContainsKey("missing"));
            Assert.False(source.TryGetValue("missing", out var absent));
            Assert.Null(absent);
            Assert.Throws<KeyNotFoundException>(() => source["missing"]);

            var next = source.Add("missing", "new");
            Assert.Equal("new", next["MISSING"]);
            Assert.Equal(input.Length + 1, next.Count);
            Assert.Equal(retained, source.ToArray());
            Assert.Equal(hash, source.GetHashCode());
        }
    }

    [Theory]
    [InlineData("persistent")]
    [InlineData("hash")]
    [InlineData("frozen")]
    [InlineData("ordered")]
    public void Required_dictionary_key_comparers_reject_null_for_empty_and_nonempty_input(string kind)
    {
        KeyValuePair<string, string>[][] inputs = [[], [new("key", "value")]];
        foreach (var input in inputs)
        {
            Assert.Throws<ArgumentNullException>("keyComparer", () =>
                CreateMap(kind, input, null!, StringComparer.Ordinal));

            var source = CreateMap(kind, input, StringComparer.Ordinal, StringComparer.OrdinalIgnoreCase);
            Assert.Throws<ArgumentNullException>("keyComparer", () =>
                ConvertMap(kind, source, null!, null));
            Assert.Equal(input.Length, source.Count);
            AssertMapPolicies(source, StringComparer.Ordinal, StringComparer.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Required_sorted_ordering_comparers_reject_null_even_for_empty_input()
    {
        string[] values = [];
        KeyValuePair<string, string>[] pairs = [];
        Action[] calls =
        [
            () => new ValueSortedSet<string>(values, null!),
            () => _ = values.ToValueSortedSet(null!),
            () => new ValueSortedDictionary<string, string>(pairs, null!),
            () => _ = pairs.ToValueSortedDictionary(null!),
            () => new ValueSortedArrayDictionary<string, string>(pairs, null!),
            () => _ = pairs.ToValueSortedArrayDictionary(null!)
        ];
        foreach (var call in calls) Assert.Throws<ArgumentNullException>("orderingComparer", call);
    }

    [Theory]
    [InlineData(ValueSetStorage.PersistentHash)]
    [InlineData(ValueSetStorage.Hash)]
    [InlineData(ValueSetStorage.Sorted)]
    [InlineData(ValueSetStorage.Frozen)]
    public void Set_no_ops_preserve_representatives_policies_and_retained_snapshots(ValueSetStorage storage)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        IValueSet<string> source = new ValueSetBuilder<string>(["Alpha", "Beta"], storage,
            policy, storage == ValueSetStorage.Sorted ? policy : null).Build();
        int hash = source.GetHashCode();

        foreach (var unchanged in new[] { source.Add("ALPHA"), source.Remove("missing") })
        {
            Assert.True(source.Equals(unchanged));
            Assert.Equal(hash, unchanged.GetHashCode());
            Assert.Same(policy, unchanged.ElementComparer);
            Assert.True(unchanged.TryGetValue("alpha", out var representative));
            Assert.Equal("Alpha", representative);
            Assert.Equal(2, unchanged.Count);

            var changed = unchanged.Add("Gamma").Remove("beta");
            Assert.True(changed.SetEquals(["alpha", "gamma"]));
            Assert.True(unchanged.SetEquals(["alpha", "beta"]));
            Assert.Equal(hash, unchanged.GetHashCode());
        }

        var empty = source.Clear();
        var clearedAgain = empty.Clear();
        Assert.Empty(clearedAgain);
        Assert.Same(policy, clearedAgain.ElementComparer);
        Assert.True(empty.Equals(clearedAgain));
        Assert.Equal(empty.GetHashCode(), clearedAgain.GetHashCode());
        Assert.True(source.SetEquals(["alpha", "beta"]));
        Assert.Equal(hash, source.GetHashCode());
    }

    [Theory]
    [InlineData("persistent")]
    [InlineData("hash")]
    [InlineData("sorted")]
    [InlineData("sorted-array")]
    [InlineData("frozen")]
    [InlineData("ordered")]
    public void Dictionary_no_ops_preserve_representatives_policies_and_retained_snapshots(string kind)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var source = CreateMap(kind, [new("Beta", "SECOND"), new("Alpha", "FIRST")], policy, policy, policy);
        var retained = source.ToArray();
        int hash = source.GetHashCode();
        IImmutableDictionary<string, string>[] unchangedValues =
            [source.Add("ALPHA", "first"), source.SetItem("alpha", "first"), source.Remove("missing")];

        foreach (var unchanged in unchangedValues)
        {
            Assert.True(object.Equals(source, unchanged));
            Assert.Equal(hash, unchanged.GetHashCode());
            AssertMapPolicies(unchanged, policy, policy);
            Assert.True(unchanged.TryGetKey("alpha", out var representative));
            Assert.Equal("Alpha", representative);
            Assert.Equal("FIRST", unchanged["ALPHA"]);
            Assert.Equal(2, unchanged.Count);
            if (unchanged is IValueOrderedDictionary<string, string> ordered)
                Assert.Equal(new[] { "Beta", "Alpha" }, ordered.Keys);

            var changed = unchanged.SetItem("alpha", "changed").Add("Gamma", "THIRD");
            Assert.Equal("changed", changed["ALPHA"]);
            Assert.Equal(3, changed.Count);
            Assert.Equal("FIRST", unchanged["alpha"]);
            Assert.Equal(2, unchanged.Count);
            Assert.Equal(hash, unchanged.GetHashCode());
        }

        var empty = source.Clear();
        var clearedAgain = empty.Clear();
        Assert.Empty(clearedAgain);
        AssertMapPolicies(clearedAgain, policy, policy);
        Assert.True(object.Equals(empty, clearedAgain));
        Assert.Equal(empty.GetHashCode(), clearedAgain.GetHashCode());
        Assert.Equal(retained, source.ToArray());
        Assert.Equal(hash, source.GetHashCode());
    }

    [Theory]
    [InlineData("array")]
    [InlineData("list")]
    [InlineData("stack")]
    [InlineData("queue")]
    [InlineData("deque")]
    public void Repeated_sequence_clear_preserves_default_and_custom_policies(string kind)
    {
        IEqualityComparer<string>[] policies = [EqualityComparer<string>.Default, StringComparer.OrdinalIgnoreCase];
        foreach (var policy in policies)
        {
            IValueSequence<string> source = kind switch
            {
                "array" => new ValueArray<string>(["Alpha"], policy),
                "list" => new ValueList<string>(["Alpha"], policy),
                "stack" => new ValueStack<string>(["Alpha"], policy),
                "queue" => new ValueQueue<string>(["Alpha"], policy),
                "deque" => new ValueDeque<string>(["Alpha"], policy),
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            int hash = source.GetHashCode();
            var empty = ClearSequence(source);
            var clearedAgain = ClearSequence(empty);

            Assert.Empty(clearedAgain);
            Assert.Same(policy, empty.ElementComparer);
            Assert.Same(policy, clearedAgain.ElementComparer);
            Assert.True(object.Equals(empty, clearedAgain));
            Assert.Equal(empty.GetHashCode(), clearedAgain.GetHashCode());
            Assert.Equal(new[] { "Alpha" }, source);
            Assert.Equal(hash, source.GetHashCode());
        }
    }

    [Fact]
    public void Hash_dictionary_clear_retains_custom_value_policy_with_default_key_equality()
    {
        var source = new ValueHashDictionary<string, string>([new("key", "VALUE")],
            EqualityComparer<string>.Default, StringComparer.OrdinalIgnoreCase);
        var empty = source.Clear().Clear();
        Assert.Empty(empty);
        AssertMapPolicies(empty, EqualityComparer<string>.Default, StringComparer.OrdinalIgnoreCase);

        var added = empty.Add("key", "VALUE").Add("key", "value");
        Assert.Single(added);
        Assert.Equal("VALUE", added["key"]);
        Assert.Equal("VALUE", source["key"]);
        Assert.Empty(empty);
    }

    [Fact]
    public void Empty_specialized_snapshots_retain_policies_after_repeated_clear()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var map = new ValueMultiMap<string, string>([new("key", "VALUE")], policy, policy);
        var emptyMap = map.Clear();
        var clearedMap = emptyMap.Clear();
        Assert.Empty(clearedMap);
        Assert.Equal(0, clearedMap.PairCount);
        Assert.Same(policy, clearedMap.KeyComparer);
        Assert.Same(policy, clearedMap.ValueComparer);
        Assert.True(emptyMap.Equals(clearedMap));
        Assert.Equal(emptyMap.GetHashCode(), clearedMap.GetHashCode());
        Assert.True(clearedMap.Add("KEY", "value").Contains("key", "VALUE"));
        Assert.True(map.Contains("KEY", "value"));
        Assert.Empty(clearedMap);

        var queue = new ValuePriorityQueue<string, string>([("VALUE", "A")], policy, policy, policy);
        var emptyQueue = queue.Clear();
        var clearedQueue = emptyQueue.Clear();
        Assert.Empty(clearedQueue);
        Assert.True(clearedQueue.IsEmpty);
        Assert.Same(policy, clearedQueue.OrderingComparer);
        Assert.Same(policy, clearedQueue.PriorityComparer);
        Assert.Same(policy, clearedQueue.ElementComparer);
        Assert.True(emptyQueue.Equals(clearedQueue));
        Assert.Equal(emptyQueue.GetHashCode(), clearedQueue.GetHashCode());
        Assert.Equal(("first", "b"), clearedQueue.Enqueue("first", "b").Enqueue("second", "B").Peek());
        Assert.Equal(("VALUE", "A"), queue.Peek());
        Assert.Empty(clearedQueue);
    }

    [Fact]
    public void Multimap_equality_distinguishes_pair_counts_when_the_key_count_is_unchanged()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var source = new ValueMultiMap<string, string>([new("A", "one")], policy, policy);
        var expanded = source.Add("a", "two");
        Assert.Equal(source.Count, expanded.Count);
        Assert.Equal(1, source.PairCount);
        Assert.Equal(2, expanded.PairCount);
        Assert.False(source.Equals(expanded));
        Assert.False(expanded.Equals(source));
        Assert.False(object.Equals(source, expanded));
        Assert.True(source["a"].SetEquals(["one"]));
        Assert.True(expanded["A"].SetEquals(["one", "two"]));
    }

    [Fact]
    public void Empty_multimap_conversion_applies_new_policies_without_creating_groups()
    {
        IValueMultiMap<string, string> source = new ValueMultiMap<string, string>([],
            StringComparer.Ordinal, StringComparer.Ordinal);
        var converted = source.ToValueMultiMap(StringComparer.OrdinalIgnoreCase, StringComparer.OrdinalIgnoreCase);
        Assert.Empty(converted);
        Assert.Equal(0, converted.PairCount);
        Assert.Same(StringComparer.OrdinalIgnoreCase, converted.KeyComparer);
        Assert.Same(StringComparer.OrdinalIgnoreCase, converted.ValueComparer);

        var added = converted.Add("A", "VALUE").Add("a", "value");
        Assert.Single(added);
        Assert.Equal(1, added.PairCount);
        Assert.True(added.Contains("a", "value"));
        Assert.Empty(converted);
        Assert.Empty(source);
        Assert.Same(StringComparer.Ordinal, source.KeyComparer);
        Assert.Same(StringComparer.Ordinal, source.ValueComparer);
    }

    [Theory]
    [InlineData("persistent")]
    [InlineData("hash")]
    [InlineData("frozen")]
    [InlineData("ordered")]
    public void Ordered_source_conversions_inherit_each_policy_and_apply_only_explicit_overrides(string kind)
    {
        var keyPolicy = StringComparer.OrdinalIgnoreCase;
        var valuePolicy = StringComparer.Ordinal;
        IValueOrderedDictionary<string, string> original = new ValueOrderedDictionary<string, string>(
            [new("B", "VALUE"), new("a", "OTHER")], keyPolicy, valuePolicy);
        IValueOrderedDictionary<string, string>[] sources = [original, new ExternalOrderedMap<string, string>(original)];
        foreach (var source in sources)
        {
            var inherited = ConvertMap(kind, source);
            AssertMapPolicies(inherited, keyPolicy, valuePolicy);
            Assert.Equal("VALUE", inherited["b"]);
            Assert.True(inherited.Contains(new("b", "VALUE")));
            Assert.False(inherited.Contains(new("b", "value")));

            var keyChanged = ConvertMap(kind, source, StringComparer.Ordinal, null);
            AssertMapPolicies(keyChanged, StringComparer.Ordinal, valuePolicy);
            Assert.False(keyChanged.ContainsKey("b"));
            Assert.Equal("VALUE", keyChanged["B"]);

            var valueChanged = ConvertMap(kind, source, keyPolicy, StringComparer.OrdinalIgnoreCase);
            AssertMapPolicies(valueChanged, keyPolicy, StringComparer.OrdinalIgnoreCase);
            Assert.True(valueChanged.Contains(new("b", "value")));

            foreach (var converted in new[] { inherited, keyChanged, valueChanged })
            {
                Assert.Equal(2, converted.Count);
                Assert.True(converted.TryGetKey("B", out var representative));
                Assert.Equal("B", representative);
                Assert.Equal("OTHER", converted["a"]);
                if (converted is IValueOrderedDictionary<string, string> ordered)
                    Assert.Equal(new[] { "B", "a" }, ordered.Keys);
            }
            AssertMapPolicies(source, keyPolicy, valuePolicy);
            Assert.Equal(new[] { "B", "a" }, source.Keys);
            Assert.Equal(new[] { "VALUE", "OTHER" }, source.Values);
        }
    }

    [Theory]
    [InlineData("persistent")]
    [InlineData("hash")]
    [InlineData("frozen")]
    [InlineData("ordered")]
    public void Ordinary_dictionary_input_with_explicit_keys_uses_default_value_equality(string kind)
    {
        KeyValuePair<string, string>[] input = [new("B", "VALUE"), new("a", "OTHER")];
        var converted = ConvertMap(kind, input, StringComparer.OrdinalIgnoreCase, null);
        AssertMapPolicies(converted, StringComparer.OrdinalIgnoreCase, EqualityComparer<string>.Default);
        Assert.Equal(2, converted.Count);
        Assert.True(converted.Contains(new("b", "VALUE")));
        Assert.False(converted.Contains(new("b", "value")));
        Assert.Throws<ArgumentException>(() => converted.Add("b", "value"));

        var changed = converted.SetItem("b", "value");
        input[0] = new("changed", "changed");
        Assert.Equal("value", changed["B"]);
        Assert.Equal("VALUE", converted["b"]);
        Assert.Equal("OTHER", converted["A"]);
        Assert.False(converted.ContainsKey("changed"));
        AssertMapPolicies(changed, StringComparer.OrdinalIgnoreCase, EqualityComparer<string>.Default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ordered_sources_with_default_key_equality_inherit_value_policy_when_sorted(bool array)
    {
        var source = new ValueOrderedDictionary<string, string>([new("b", "VALUE"), new("A", "OTHER")],
            EqualityComparer<string>.Default, StringComparer.OrdinalIgnoreCase);
        IValueSortedDictionary<string, string> sorted = array
            ? source.ToValueSortedArrayDictionary()
            : source.ToValueSortedDictionary();
        AssertMapPolicies(sorted, EqualityComparer<string>.Default, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(new[] { "A", "b" }, sorted.Keys);
        Assert.Equal("VALUE", sorted["b"]);
        Assert.True(sorted.Contains(new("b", "value")));

        var customKeys = new ValueOrderedDictionary<string, string>(source,
            StringComparer.OrdinalIgnoreCase, StringComparer.OrdinalIgnoreCase);
        if (array) Assert.Throws<NotSupportedException>(() => customKeys.ToValueSortedArrayDictionary());
        else Assert.Throws<NotSupportedException>(() => customKeys.ToValueSortedDictionary());
        Assert.Equal(new[] { "b", "A" }, source.Keys);
    }

    [Fact]
    public void Sorted_set_conversions_of_ordinary_input_use_default_equality_or_explicit_policy()
    {
        string[] input = ["b", "A", "a"];
        var defaultPolicy = input.ToValueSortedSet();
        var explicitOrdering = input.ToValueSortedSet(StringComparer.Ordinal);
        Assert.Equal(new[] { "A", "a", "b" }, defaultPolicy.ToArray());
        Assert.Same(EqualityComparer<string>.Default, defaultPolicy.ElementComparer);
        Assert.True(defaultPolicy.Equals(explicitOrdering));
        Assert.Equal(defaultPolicy.GetHashCode(), explicitOrdering.GetHashCode());

        var changedPolicy = input.ToValueSortedSet(StringComparer.OrdinalIgnoreCase, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(new[] { "A", "b" }, changedPolicy);
        Assert.Same(StringComparer.OrdinalIgnoreCase, changedPolicy.ElementComparer);
        Assert.True(((IValueSet<string>)changedPolicy).TryGetValue("a", out var representative));
        Assert.Equal("A", representative);
        Assert.Equal(new[] { "b", "A", "a" }, input);
    }

    [Fact]
    public void Converting_sorted_snapshots_to_the_same_storage_preserves_policies_and_snapshot_contents()
    {
        var keyPolicy = StringComparer.OrdinalIgnoreCase;
        var valuePolicy = StringComparer.Ordinal;
        var ordering = Comparer<string>.Create((left, right) => keyPolicy.Compare(right, left));
        var set = new ValueSortedSet<string>(["A", "b"], ordering, keyPolicy);
        int setHash = set.GetHashCode();
        var convertedSet = set.ToValueSortedSet();
        Assert.True(set.Equals(convertedSet));
        Assert.Equal(setHash, convertedSet.GetHashCode());
        Assert.Same(ordering, convertedSet.OrderingComparer);
        Assert.Same(keyPolicy, convertedSet.ElementComparer);
        Assert.Equal(new[] { "b", "A" }, convertedSet.ToArray());
        var changedSet = convertedSet.Add("C").Remove("a");
        Assert.Equal(new[] { "C", "b" }, changedSet.ToArray());
        Assert.Equal(new[] { "b", "A" }, set.ToArray());
        Assert.Equal(new[] { "b", "A" }, convertedSet.ToArray());
        Assert.Equal(setHash, set.GetHashCode());

        KeyValuePair<string, string>[] pairs = [new("A", "first"), new("b", "second")];
        IValueSortedDictionary<string, string>[] dictionaries =
        [
            new ValueSortedDictionary<string, string>(pairs, ordering, keyPolicy, valuePolicy),
            new ValueSortedArrayDictionary<string, string>(pairs, ordering, keyPolicy, valuePolicy)
        ];
        foreach (var source in dictionaries)
        {
            int hash = source.GetHashCode();
            IValueSortedDictionary<string, string> converted = source is ValueSortedArrayDictionary<string, string>
                ? source.ToValueSortedArrayDictionary()
                : source.ToValueSortedDictionary();
            Assert.True(source.Equals(converted));
            Assert.Equal(hash, converted.GetHashCode());
            Assert.Same(ordering, converted.OrderingComparer);
            AssertMapPolicies(converted, keyPolicy, valuePolicy);
            Assert.Equal(new[] { "b", "A" }, converted.Keys);

            var changed = converted.SetItem("a", "changed").Add("C", "third");
            Assert.True(new[] { "C", "b", "A" }.SequenceEqual(changed.Keys, keyPolicy));
            Assert.Equal("changed", changed["A"]);
            Assert.Equal(new[] { "b", "A" }, source.Keys);
            Assert.Equal(new[] { "b", "A" }, converted.Keys);
            Assert.Equal("first", source["a"]);
            Assert.Equal("first", converted["a"]);
            Assert.Equal(2, source.Count);
            Assert.Equal(2, converted.Count);
            Assert.Equal(hash, source.GetHashCode());
        }
    }

    [Fact]
    public void Ordered_equality_helpers_use_default_policy_for_general_read_only_collections()
    {
        IReadOnlyCollection<string?> ordinary = new List<string?> { null, "Alpha", "beta" }.AsReadOnly();
        IReadOnlyCollection<string?> equal = new ValueArray<string?>([null, "Alpha", "beta"]);
        IReadOnlyCollection<string?> anotherOrdinary = new List<string?> { null, "Alpha", "beta" }.AsReadOnly();

        Assert.True(ValueEquality.OrderedEquals(ordinary, ordinary));
        Assert.True(ValueEquality.OrderedEquals(ordinary, anotherOrdinary));
        Assert.True(ValueEquality.OrderedEquals(ordinary, equal));
        Assert.True(ValueEquality.OrderedEquals(equal, ordinary));
        Assert.Equal(ValueEquality.OrderedHash(ordinary), ValueEquality.OrderedHash(anotherOrdinary));
        Assert.Equal(ValueEquality.OrderedHash(ordinary), equal.GetHashCode());
        Assert.False(ValueEquality.OrderedEquals(ordinary, null));
        Assert.False(ValueEquality.OrderedEquals(ordinary, new string?[] { null, "Alpha" }));
        Assert.False(ValueEquality.OrderedEquals(ordinary, new string?[] { null, "beta", "Alpha" }));
        Assert.False(ValueEquality.OrderedEquals(ordinary, new string?[] { null, "ALPHA", "beta" }));

        IReadOnlyCollection<string?> otherPolicy = new ValueList<string?>(
            [null, "Alpha", "beta"], StringComparer.Ordinal);
        Assert.False(ValueEquality.OrderedEquals(ordinary, otherPolicy));
        Assert.False(ValueEquality.OrderedEquals(otherPolicy, ordinary));
        Assert.True(ValueEquality.OrderedEquals(Array.Empty<string?>(), ValueList<string?>.Empty));
        Assert.Equal(ValueEquality.OrderedHash(Array.Empty<string?>()), ValueList<string?>.Empty.GetHashCode());
    }

    [Fact]
    public void Specialized_span_factories_accept_empty_input_and_copy_nonempty_input()
    {
        var emptyDeque = SpecializedFactories.CreateDeque<int>([]);
        IValueDeque<int> emptyDequeInterface = SpecializedFactories.CreateIDeque<int>([]);
        Assert.Empty(emptyDeque);
        Assert.True(emptyDeque.Equals(emptyDequeInterface));
        int[] elements = [2, 1, 2];
        var deque = SpecializedFactories.CreateDeque<int>(elements);
        elements[0] = 99;
        Assert.Equal(new[] { 2, 1, 2 }, deque);
        Assert.Single(emptyDeque.AddFirst(3));
        Assert.Empty(emptyDeque);

        var emptyQueue = SpecializedFactories.CreatePriorityQueue<string, int>([]);
        IValuePriorityQueue<string, int> emptyQueueInterface = SpecializedFactories.CreateIPriorityQueue<string, int>([]);
        Assert.Empty(emptyQueue);
        Assert.True(emptyQueue.Equals(emptyQueueInterface));
        (string Element, int Priority)[] entries = [("later", 2), ("first", 1), ("tie", 1)];
        var queue = SpecializedFactories.CreatePriorityQueue<string, int>(entries);
        entries[1] = ("changed", 99);
        Assert.Equal(new[] { ("first", 1), ("tie", 1), ("later", 2) }, queue);
        Assert.Single(emptyQueue.Enqueue("only", 1));
        Assert.Empty(emptyQueue);
    }

    private static IValueSequence<string> ClearSequence(IValueSequence<string> source) => source switch
    {
        IValueList<string> list => list.Clear(),
        IValueStack<string> stack => stack.Clear(),
        IValueQueue<string> queue => queue.Clear(),
        IValueDeque<string> deque => deque.Clear(),
        _ => throw new ArgumentException("Unknown sequence domain.", nameof(source))
    };

    private static IImmutableDictionary<string, string> CreateMap(string kind,
        IEnumerable<KeyValuePair<string, string>> items, IEqualityComparer<string> keyComparer,
        IEqualityComparer<string> valueComparer, IComparer<string>? orderingComparer = null) => kind switch
    {
        "persistent" => new ValueDictionary<string, string>(items, keyComparer, valueComparer),
        "hash" => new ValueHashDictionary<string, string>(items, keyComparer, valueComparer),
        "sorted" => new ValueSortedDictionary<string, string>(items, orderingComparer!, keyComparer, valueComparer),
        "sorted-array" => new ValueSortedArrayDictionary<string, string>(items, orderingComparer!, keyComparer, valueComparer),
        "frozen" => new ValueFrozenDictionary<string, string>(items, keyComparer, valueComparer),
        "ordered" => new ValueOrderedDictionary<string, string>(items, keyComparer, valueComparer),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static IImmutableDictionary<string, string> ConvertMap(string kind,
        IEnumerable<KeyValuePair<string, string>> source) => kind switch
    {
        "persistent" => source.ToValueDictionary(),
        "hash" => source.ToValueHashDictionary(),
        "frozen" => source.ToValueFrozenDictionary(),
        "ordered" => source.ToValueOrderedDictionary(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static IImmutableDictionary<string, string> ConvertMap(string kind,
        IEnumerable<KeyValuePair<string, string>> source, IEqualityComparer<string> keyComparer,
        IEqualityComparer<string>? valueComparer) => kind switch
    {
        "persistent" => source.ToValueDictionary(keyComparer, valueComparer),
        "hash" => source.ToValueHashDictionary(keyComparer, valueComparer),
        "frozen" => source.ToValueFrozenDictionary(keyComparer, valueComparer),
        "ordered" => source.ToValueOrderedDictionary(keyComparer, valueComparer),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static void AssertMapPolicies(IImmutableDictionary<string, string> source,
        IEqualityComparer<string> keyComparer, IEqualityComparer<string> valueComparer)
    {
        if (source is IValueDictionary<string, string> unordered)
        {
            Assert.Same(keyComparer, unordered.KeyComparer);
            Assert.Same(valueComparer, unordered.ValueComparer);
        }
        else
        {
            var ordered = Assert.IsAssignableFrom<IValueOrderedDictionary<string, string>>(source);
            Assert.Same(keyComparer, ordered.KeyComparer);
            Assert.Same(valueComparer, ordered.ValueComparer);
        }
    }
}
