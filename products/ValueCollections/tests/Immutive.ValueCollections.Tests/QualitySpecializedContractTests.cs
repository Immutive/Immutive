using System.Collections;
using System.Collections.Immutable;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class QualitySpecializedContractTests
{
    [Fact]
    public void Ordered_equality_checks_keys_and_values_independently_at_each_position()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        IValueOrderedDictionary<string, string> source =
            new ValueOrderedDictionary<string, string>([new("a", "same"), new("b", "same")], policy, policy);
        KeyValuePair<string, string>[][] different =
        [
            [new("c", "same"), new("b", "same")],
            [new("a", "changed"), new("b", "same")],
            [new("b", "same"), new("a", "same")]
        ];
        foreach (var pairs in different)
        {
            IValueOrderedDictionary<string, string> candidate = new ValueOrderedDictionary<string, string>(pairs, policy, policy);
            Assert.Equal(source.Count, candidate.Count);
            Assert.False(source.Equals(candidate));
            Assert.False(candidate.Equals(source));
            Assert.False(object.Equals(source, candidate));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dictionary_equality_requires_each_policy_identity_at_fixed_contents(bool empty)
    {
        var keys = new OrdinalPolicy();
        var values = new OrdinalPolicy();
        KeyValuePair<string, string>[] pairs = empty ? [] : [new("B", "two"), new("A", "one")];
        var originals = Dictionaries(pairs, keys, values).ToArray();
        var equal = Dictionaries(Enumerable.Reverse(pairs), keys, values).ToArray();
        var differentPolicies = Dictionaries(pairs, new OrdinalPolicy(), values)
            .Concat(Dictionaries(pairs, keys, new OrdinalPolicy())).ToArray();

        foreach (var original in originals)
        {
            var lookup = new HashSet<IValueDictionary<string, string>> { original };
            foreach (var other in equal)
            {
                Assert.True(original.Equals(other));
                Assert.True(other.Equals(original));
                Assert.True(object.Equals(original, other));
                Assert.Equal(original.GetHashCode(), other.GetHashCode());
                // Exercise the actual hash lookup, including GetHashCode consistency.
                var foundInHashSet = lookup.Contains(other);
                Assert.True(foundInHashSet);
            }
            foreach (var other in differentPolicies)
            {
                Assert.Equal(original.Count, other.Count);
                Assert.False(original.Equals(other));
                Assert.False(other.Equals(original));
                Assert.False(object.Equals(original, other));
                var foundInHashSet = lookup.Contains(other);
                Assert.False(foundInHashSet);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ordered_dictionary_equality_requires_each_policy_identity_at_fixed_contents(bool empty)
    {
        var keys = new OrdinalPolicy();
        var values = new OrdinalPolicy();
        KeyValuePair<string, string>[] pairs = empty ? [] : [new("B", "two"), new("A", "one")];
        IValueOrderedDictionary<string, string> original = new ValueOrderedDictionary<string, string>(pairs, keys, values);
        IValueOrderedDictionary<string, string> equal = new ValueOrderedDictionary<string, string>(pairs, keys, values);
        Assert.True(original.Equals(equal));
        Assert.Equal(original.GetHashCode(), equal.GetHashCode());

        IValueOrderedDictionary<string, string>[] differentPolicies =
        [
            new ValueOrderedDictionary<string, string>(pairs, new OrdinalPolicy(), values),
            new ValueOrderedDictionary<string, string>(pairs, keys, new OrdinalPolicy())
        ];
        foreach (var other in differentPolicies)
        {
            Assert.Equal(original.ToArray(), other.ToArray());
            Assert.False(original.Equals(other));
            Assert.False(other.Equals(original));
            Assert.False(object.Equals(original, other));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Multimap_equality_checks_key_and_value_policies_independently(bool empty)
    {
        var keys = new OrdinalPolicy();
        var values = new OrdinalPolicy();
        KeyValuePair<string, string>[] pairs = empty ? [] : [new("A", "one"), new("A", "two"), new("B", "one")];
        IValueMultiMap<string, string> original = new ValueMultiMap<string, string>(pairs, keys, values);
        IValueMultiMap<string, string> equal = new ValueMultiMap<string, string>(Enumerable.Reverse(pairs), keys, values);
        Assert.True(original.Equals(equal));
        Assert.True(equal.Equals(original));
        Assert.True(object.Equals(original, equal));
        Assert.Equal(original.GetHashCode(), equal.GetHashCode());
        var foundInHashSet = new HashSet<IValueMultiMap<string, string>> { original }.Contains(equal);
        Assert.True(foundInHashSet);

        IValueMultiMap<string, string>[] differentPolicies =
        [
            new ValueMultiMap<string, string>(pairs, new OrdinalPolicy(), values),
            new ValueMultiMap<string, string>(pairs, keys, new OrdinalPolicy())
        ];
        foreach (var other in differentPolicies)
        {
            Assert.Equal(original.Count, other.Count);
            Assert.Equal(original.PairCount, other.PairCount);
            Assert.False(original.Equals(other));
            Assert.False(other.Equals(original));
            Assert.False(object.Equals(original, other));
        }
        if (!empty)
        {
            IValueMultiMap<string, string> differentValue = new ValueMultiMap<string, string>(
                [new("A", "one"), new("A", "three"), new("B", "one")], keys, values);
            IValueMultiMap<string, string> differentKey = new ValueMultiMap<string, string>(
                [new("A", "one"), new("A", "two"), new("C", "one")], keys, values);
            Assert.False(original.Equals(differentValue));
            Assert.False(differentValue.Equals(original));
            Assert.False(original.Equals(differentKey));
            Assert.False(differentKey.Equals(original));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Priority_queue_equality_checks_all_three_policy_identities_independently(bool empty)
    {
        var order = new OrdinalPolicy();
        var priorities = new OrdinalPolicy();
        var elements = new OrdinalPolicy();
        (string Element, string Priority)[] entries = empty ? [] : [("first", "A"), ("last", "B")];
        IValuePriorityQueue<string, string> original = new ValuePriorityQueue<string, string>(entries, order, priorities, elements);
        IValuePriorityQueue<string, string> equal = new ValuePriorityQueue<string, string>(Enumerable.Reverse(entries), order, priorities, elements);
        Assert.True(original.Equals(equal));
        Assert.True(equal.Equals(original));
        Assert.True(object.Equals(original, equal));
        Assert.Equal(original.GetHashCode(), equal.GetHashCode());
        var foundInHashSet = new HashSet<IValuePriorityQueue<string, string>> { original }.Contains(equal);
        Assert.True(foundInHashSet);

        IValuePriorityQueue<string, string>[] differentPolicies =
        [
            new ValuePriorityQueue<string, string>(entries, new OrdinalPolicy(), priorities, elements),
            new ValuePriorityQueue<string, string>(entries, order, new OrdinalPolicy(), elements),
            new ValuePriorityQueue<string, string>(entries, order, priorities, new OrdinalPolicy())
        ];
        foreach (var other in differentPolicies)
        {
            Assert.Equal(original.ToArray(), other.ToArray());
            Assert.False(original.Equals(other));
            Assert.False(other.Equals(original));
            Assert.False(object.Equals(original, other));
        }
        if (!empty)
        {
            IValuePriorityQueue<string, string> differentElement = new ValuePriorityQueue<string, string>(
                [("changed", "A"), ("last", "B")], order, priorities, elements);
            IValuePriorityQueue<string, string> differentPriority = new ValuePriorityQueue<string, string>(
                [("first", "A"), ("last", "C")], order, priorities, elements);
            Assert.False(original.Equals(differentElement));
            Assert.False(differentElement.Equals(original));
            Assert.False(original.Equals(differentPriority));
            Assert.False(differentPriority.Equals(original));
        }
    }

    [Fact]
    public void Flat_multimap_conversion_uses_only_explicit_policies_and_enumerates_once()
    {
        KeyValuePair<string, string>[] pairs = [new("a", "x"), new("A", "X"), new("a", "X"), new("a", "y"), new("b", "z")];
        var defaults = new SinglePass<KeyValuePair<string, string>>(pairs).ToValueMultiMap();
        var explicitNulls = new SinglePass<KeyValuePair<string, string>>(pairs).ToValueMultiMap(null, null);
        var keysOnly = new SinglePass<KeyValuePair<string, string>>(pairs).ToValueMultiMap(StringComparer.OrdinalIgnoreCase);
        var valuesOnly = new SinglePass<KeyValuePair<string, string>>(pairs).ToValueMultiMap(valueComparer: StringComparer.OrdinalIgnoreCase);
        var both = new SinglePass<KeyValuePair<string, string>>(pairs).ToValueMultiMap(StringComparer.OrdinalIgnoreCase, StringComparer.OrdinalIgnoreCase);

        Assert.Equal(3, defaults.Count);
        Assert.Equal(5, defaults.PairCount);
        Assert.True(defaults.Equals(explicitNulls));
        Assert.Same(EqualityComparer<string>.Default, defaults.KeyComparer);
        Assert.Same(EqualityComparer<string>.Default, defaults.ValueComparer);
        Assert.Equal(2, keysOnly.Count);
        Assert.Equal(4, keysOnly.PairCount);
        Assert.Same(EqualityComparer<string>.Default, keysOnly.ValueComparer);
        Assert.Equal(3, valuesOnly.Count);
        Assert.Equal(4, valuesOnly.PairCount);
        Assert.Same(EqualityComparer<string>.Default, valuesOnly.KeyComparer);
        Assert.Equal(2, both.Count);
        Assert.Equal(3, both.PairCount);
        Assert.True(both.Contains("A", "Y"));

        // A flat dictionary is not the grouped IValueMultiMap source contract.
        IEnumerable<KeyValuePair<string, string>> flatSnapshot = new ValueDictionary<string, string>(
            [new("A", "X")], StringComparer.OrdinalIgnoreCase, StringComparer.OrdinalIgnoreCase);
        var fromFlatSnapshot = flatSnapshot.ToValueMultiMap();
        Assert.Same(EqualityComparer<string>.Default, fromFlatSnapshot.KeyComparer);
        Assert.Same(EqualityComparer<string>.Default, fromFlatSnapshot.ValueComparer);
        Assert.False(fromFlatSnapshot.Contains("a", "x"));

        pairs[0] = new("changed", "changed");
        Assert.True(defaults.Contains("a", "x"));
        Assert.True(both.Contains("a", "x"));
        Assert.False(defaults.ContainsKey("changed"));
    }

    [Fact]
    public void Multimap_snapshot_conversion_inherits_each_unspecified_policy_and_recounts()
    {
        IValueMultiMap<string, string> original = new ValueMultiMap<string, string>(
            [new("a", "x"), new("A", "X"), new("a", "X"), new("a", "y"), new("b", "z")],
            StringComparer.Ordinal, StringComparer.Ordinal);
        var inherited = original.ToValueMultiMap();
        var nulls = original.ToValueMultiMap(null, null);
        Assert.True(original.Equals(inherited));
        Assert.True(original.Equals(nulls));
        Assert.Equal(original.GetHashCode(), inherited.GetHashCode());
        Assert.Same(original.KeyComparer, inherited.KeyComparer);
        Assert.Same(original.ValueComparer, inherited.ValueComparer);

        var keysOnly = original.ToValueMultiMap(keyComparer: StringComparer.OrdinalIgnoreCase);
        Assert.Same(original.ValueComparer, keysOnly.ValueComparer);
        Assert.Same(StringComparer.OrdinalIgnoreCase, keysOnly.KeyComparer);
        Assert.Equal(2, keysOnly.Count);
        Assert.Equal(4, keysOnly.PairCount);
        var valuesOnly = original.ToValueMultiMap(valueComparer: StringComparer.OrdinalIgnoreCase);
        Assert.Same(original.KeyComparer, valuesOnly.KeyComparer);
        Assert.Same(StringComparer.OrdinalIgnoreCase, valuesOnly.ValueComparer);
        Assert.Equal(3, valuesOnly.Count);
        Assert.Equal(4, valuesOnly.PairCount);

        var collapsed = original.ToValueMultiMap(StringComparer.OrdinalIgnoreCase, StringComparer.OrdinalIgnoreCase);
        var reset = collapsed.ToValueMultiMap(EqualityComparer<string>.Default, EqualityComparer<string>.Default);
        Assert.Same(EqualityComparer<string>.Default, reset.KeyComparer);
        Assert.Same(EqualityComparer<string>.Default, reset.ValueComparer);
        Assert.Equal(2, reset.Count);
        Assert.Equal(3, reset.PairCount);
        foreach (var (key, group) in collapsed)
            foreach (var value in group)
                Assert.True(reset.Contains(key, value));
        Assert.Equal(3, original.Count);
        Assert.Equal(5, original.PairCount);
    }

    [Fact]
    public void Multimap_readonly_surfaces_keep_nonempty_groups_and_absence_contracts()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        IValueMultiMap<string, string?> map = new ValueMultiMap<string, string?>(
            [new("A", "x"), new("a", "X"), new("A", null), new("B", "y")], policy, policy);
        IReadOnlyDictionary<string, IValueSet<string?>> readOnly = map;
        Assert.True(map.TryGetValue("a", out var group));
        Assert.NotNull(group);
        Assert.Equal(2, group.Count);
        Assert.True(group.Contains(null));
        Assert.True(group.Contains("X"));
        Assert.True(readOnly.TryGetValue("a", out var standardGroup));
        Assert.True(group.Equals(standardGroup));
        Assert.False(map.TryGetValue("missing", out var absent));
        Assert.Null(absent);
        Assert.False(readOnly.TryGetValue("missing", out var standardAbsent));
        Assert.Null(standardAbsent);
        Assert.Throws<KeyNotFoundException>(() => readOnly["missing"]);

        Assert.True(new HashSet<string>(map.Keys, policy).SetEquals(["a", "b"]));
        var groups = map.Values.ToArray();
        Assert.Equal(map.Count, groups.Length);
        Assert.Equal(map.PairCount, groups.Sum(value => value.Count));
        Assert.All(groups, value =>
        {
            Assert.NotEmpty(value);
            Assert.Same(policy, value.ElementComparer);
        });
        var removed = map.Remove("a", null).Remove("a", "X");
        Assert.Single(removed);
        var remainingKeyCount = removed.Count;
        Assert.Equal(1, remainingKeyCount);
        Assert.Equal(1, removed.PairCount);
        Assert.False(removed.ContainsKey("A"));
        Assert.True(removed.Contains("b", "Y"));
        Assert.Equal(2, map.Count);
        Assert.Equal(3, map.PairCount);
    }

    [Fact]
    public void Priority_queue_conversion_from_plain_input_preserves_duplicates_and_fifo()
    {
        (string Element, string Priority)[] entries = [("b2", "B"), ("a1", "a"), ("b1", "b"), ("a2", "A"), ("a3", "a")];
        var defaults = new SinglePass<(string Element, string Priority)>(entries).ToValuePriorityQueue();
        Assert.Same(EqualityComparer<string>.Default, defaults.PriorityComparer);
        Assert.Same(EqualityComparer<string>.Default, defaults.ElementComparer);
        Assert.Equal(new[] { ("a2", "A"), ("b2", "B"), ("a1", "a"), ("a3", "a"), ("b1", "b") }, defaults.ToArray());

        var folded = new SinglePass<(string Element, string Priority)>(entries)
            .ToValuePriorityQueue(StringComparer.OrdinalIgnoreCase, StringComparer.OrdinalIgnoreCase);
        Assert.Same(StringComparer.OrdinalIgnoreCase, folded.OrderingComparer);
        Assert.Same(StringComparer.OrdinalIgnoreCase, folded.PriorityComparer);
        Assert.Same(EqualityComparer<string>.Default, folded.ElementComparer);
        Assert.Equal(new[] { ("a1", "a"), ("a2", "a"), ("a3", "a"), ("b2", "B"), ("b1", "B") }, folded.ToArray());
        Assert.Equal(entries.Length, folded.Count);
        entries[0] = ("changed", "changed");
        Assert.Equal(("b2", "B"), folded.ElementAt(3));
        Assert.Equal(("b1", "B"), folded.Last());
        Assert.DoesNotContain(folded, entry => entry.Element == "changed");
    }

    [Fact]
    public void Priority_queue_snapshot_conversion_preserves_or_resets_only_selected_policies()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        IValuePriorityQueue<string, string> original = new ValuePriorityQueue<string, string>(
            [("FIRST", "A"), ("second", "a"), ("third", "B")], policy, policy, policy);
        IEnumerable<(string Element, string Priority)> enumerable = original;
        var inherited = enumerable.ToValuePriorityQueue();
        var nulls = enumerable.ToValuePriorityQueue(policy, null, null);
        Assert.True(original.Equals(inherited));
        Assert.True(original.Equals(nulls));
        Assert.Equal(original.GetHashCode(), inherited.GetHashCode());

        var reverse = Comparer<string>.Create((left, right) => policy.Compare(right, left));
        var reversed = enumerable.ToValuePriorityQueue(reverse);
        Assert.Same(reverse, reversed.OrderingComparer);
        Assert.Same(policy, reversed.PriorityComparer);
        Assert.Same(policy, reversed.ElementComparer);
        Assert.Equal(new[] { ("third", "B"), ("FIRST", "A"), ("second", "A") }, reversed.ToArray());

        var resetElements = enumerable.ToValuePriorityQueue(policy, elementComparer: EqualityComparer<string>.Default);
        Assert.Same(policy, resetElements.OrderingComparer);
        Assert.Same(policy, resetElements.PriorityComparer);
        Assert.Same(EqualityComparer<string>.Default, resetElements.ElementComparer);
        Assert.Equal(original.ToArray(), resetElements.ToArray());
        Assert.False(original.Equals(resetElements));
        var resetPriorities = enumerable.ToValuePriorityQueue(StringComparer.Ordinal, EqualityComparer<string>.Default);
        Assert.Same(StringComparer.Ordinal, resetPriorities.OrderingComparer);
        Assert.Same(EqualityComparer<string>.Default, resetPriorities.PriorityComparer);
        Assert.Same(policy, resetPriorities.ElementComparer);
        Assert.Equal(original.ToArray(), resetPriorities.ToArray());
        Assert.Equal(3, original.Count);
    }

    [Fact]
    public void Immutable_deque_empty_operations_throw_or_return_defaults_without_losing_policies()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        IValueDeque<string?> original = new ValueDeque<string?>([null], policy);
        foreach (var empty in new[] { original.Clear(), original.RemoveFirst(), original.RemoveLast() })
        {
            Assert.True(empty.IsEmpty);
            Assert.Empty(empty);
            var emptyCount = empty.Count;
            Assert.Equal(0, emptyCount);
            Assert.Same(policy, empty.ElementComparer);
            Assert.Throws<InvalidOperationException>(() => empty.PeekFirst());
            Assert.Throws<InvalidOperationException>(() => empty.PeekLast());
            Assert.Throws<InvalidOperationException>(() => empty.RemoveFirst());
            Assert.Throws<InvalidOperationException>(() => empty.RemoveLast());
            Assert.False(empty.TryRemoveFirst(out var first, out var afterFirst));
            Assert.Null(first);
            Assert.Same(empty, afterFirst);
            Assert.False(empty.TryRemoveLast(out var last, out var afterLast));
            Assert.Null(last);
            Assert.Same(empty, afterLast);
        }
        Assert.True(original.TryRemoveFirst(out var presentNull, out var remainder));
        Assert.Null(presentNull);
        Assert.Empty(remainder);
        Assert.Same(policy, remainder.ElementComparer);
        Assert.Single(original);
        var originalCount = original.Count;
        Assert.Equal(1, originalCount);
    }

    [Fact]
    public void Immutable_priority_queue_empty_operations_keep_all_policies_and_default_out_values()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        IValuePriorityQueue<string?, string> original = new ValuePriorityQueue<string?, string>([(null, "A")], policy, policy, policy);
        foreach (var empty in new[] { original.Clear(), original.Dequeue() })
        {
            Assert.True(empty.IsEmpty);
            Assert.Empty(empty);
            var emptyCount = empty.Count;
            Assert.Equal(0, emptyCount);
            Assert.Same(policy, empty.OrderingComparer);
            Assert.Same(policy, empty.PriorityComparer);
            Assert.Same(policy, empty.ElementComparer);
            Assert.Throws<InvalidOperationException>(() => empty.Peek());
            Assert.Throws<InvalidOperationException>(() => empty.Dequeue());
            Assert.False(empty.TryDequeue(out var element, out var priority, out var remainder));
            Assert.Null(element);
            Assert.Null(priority);
            Assert.Same(empty, remainder);
        }
        Assert.True(original.TryDequeue(out var presentNull, out var presentPriority, out var rest));
        Assert.Null(presentNull);
        Assert.Equal("A", presentPriority);
        Assert.Empty(rest);
        Assert.Same(policy, rest.PriorityComparer);
        Assert.Single(original);
        var originalCount = original.Count;
        Assert.Equal(1, originalCount);

        IValuePriorityQueue<int, int> zero = new ValuePriorityQueue<int, int>([(0, 0)]);
        Assert.True(zero.TryDequeue(out var zeroElement, out var zeroPriority, out var afterZero));
        Assert.Equal(0, zeroElement);
        Assert.Equal(0, zeroPriority);
        Assert.False(afterZero.TryDequeue(out var absentElement, out var absentPriority, out var same));
        Assert.Equal(0, absentElement);
        Assert.Equal(0, absentPriority);
        Assert.Same(afterZero, same);
    }

    [Fact]
    public void Immutable_queue_try_operations_distinguish_present_null_from_absence()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        IValueQueue<string?> original = new ValueQueue<string?>([null, "tail"], policy);
        Assert.True(original.TryPeek(out var peeked));
        Assert.Null(peeked);
        Assert.True(original.TryDequeue(out var removed, out var rest));
        Assert.Null(removed);
        Assert.Equal("tail", rest.Peek());
        Assert.Same(policy, rest.ElementComparer);
        Assert.Equal(2, original.Count);
        foreach (var empty in new[] { original.Clear(), rest.Dequeue() })
        {
            Assert.True(empty.IsEmpty);
            Assert.Same(policy, empty.ElementComparer);
            Assert.False(empty.TryPeek(out var absentPeek));
            Assert.Null(absentPeek);
            Assert.False(empty.TryDequeue(out var absentRemoved, out var remainder));
            Assert.Null(absentRemoved);
            Assert.Same(empty, remainder);
            Assert.Throws<InvalidOperationException>(() => empty.Peek());
            Assert.Throws<InvalidOperationException>(() => empty.Dequeue());
            IImmutableQueue<string?> standard = empty;
            Assert.Throws<InvalidOperationException>(() => standard.Peek());
            Assert.Throws<InvalidOperationException>(() => standard.Dequeue());
        }

        IValueQueue<int> zero = ValueQueue<int>.Empty.Enqueue(0);
        Assert.True(zero.TryPeek(out var presentZero));
        Assert.Equal(0, presentZero);
        Assert.True(zero.TryDequeue(out var removedZero, out var afterZero));
        Assert.Equal(0, removedZero);
        Assert.False(afterZero.TryPeek(out var absentZero));
        Assert.Equal(0, absentZero);
    }

    [Fact]
    public void Immutable_try_extensions_reject_null_sources_with_the_public_parameter_name()
    {
        IValueQueue<string> queue = null!;
        IValueDeque<string> deque = null!;
        IValuePriorityQueue<string, string> priorityQueue = null!;
        Assert.Throws<ArgumentNullException>("source", () => queue.TryPeek(out _));
        Assert.Throws<ArgumentNullException>("source", () => queue.TryDequeue(out _, out _));
        Assert.Throws<ArgumentNullException>("value", () => deque.TryRemoveFirst(out _, out _));
        Assert.Throws<ArgumentNullException>("value", () => deque.TryRemoveLast(out _, out _));
        Assert.Throws<ArgumentNullException>("value", () => priorityQueue.TryDequeue(out _, out _, out _));
    }

    private static IEnumerable<IValueDictionary<string, string>> Dictionaries(
        IEnumerable<KeyValuePair<string, string>> pairs, IEqualityComparer<string> keys, IEqualityComparer<string> values)
    {
        yield return new ValueDictionary<string, string>(pairs, keys, values);
        yield return new ValueHashDictionary<string, string>(pairs, keys, values);
        yield return new ValueFrozenDictionary<string, string>(pairs, keys, values);
        yield return new ValueSortedDictionary<string, string>(pairs, StringComparer.Ordinal, keys, values);
        yield return new ValueSortedArrayDictionary<string, string>(pairs, StringComparer.Ordinal, keys, values);
    }

    // Two instances deliberately have identical behavior but distinct identity.
    private sealed class OrdinalPolicy : IComparer<string>, IEqualityComparer<string>
    {
        public int Compare(string? left, string? right) => StringComparer.Ordinal.Compare(left, right);
        public bool Equals(string? left, string? right) => StringComparer.Ordinal.Equals(left, right);
        public int GetHashCode(string value) => StringComparer.Ordinal.GetHashCode(value);
    }

    private sealed class SinglePass<T>(IEnumerable<T> source) : IEnumerable<T>
    {
        private bool enumerated;
        public IEnumerator<T> GetEnumerator()
        {
            if (enumerated) throw new InvalidOperationException("The source was enumerated more than once.");
            enumerated = true;
            return source.GetEnumerator();
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
