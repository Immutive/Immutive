using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class ConcreteValueContractTests
{
    [Theory]
    [InlineData("array")]
    [InlineData("list")]
    [InlineData("stack")]
    [InlineData("queue")]
    [InlineData("deque")]
    [InlineData("set")]
    [InlineData("hash-set")]
    [InlineData("sorted-set")]
    [InlineData("frozen-set")]
    [InlineData("dictionary")]
    [InlineData("hash-dictionary")]
    [InlineData("sorted-dictionary")]
    [InlineData("sorted-array-dictionary")]
    [InlineData("frozen-dictionary")]
    [InlineData("ordered-dictionary")]
    [InlineData("multimap")]
    [InlineData("priority-queue")]
    public void Concrete_operators_and_typed_equals_obey_content_policy_and_null_contracts(string kind)
    {
        // Bind each operator at its concrete static type, rather than object or an interface.
        switch (kind)
        {
            case "array":
                Check<ValueArray<string>>((items, policy) => new(items, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "list":
                Check<ValueList<string>>((items, policy) => new(items, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "stack":
                Check<ValueStack<string>>((items, policy) => new(items, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "queue":
                Check<ValueQueue<string>>((items, policy) => new(items, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "deque":
                Check<ValueDeque<string>>((items, policy) => new(items, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "set":
                Check<ValueSet<string>>((items, policy) => new(items, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "hash-set":
                Check<ValueHashSet<string>>((items, policy) => new(items, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "sorted-set":
                Check<ValueSortedSet<string>>((items, policy) => new(items, StringComparer.OrdinalIgnoreCase, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "frozen-set":
                Check<ValueFrozenSet<string>>((items, policy) => new(items, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "dictionary":
                Check<ValueDictionary<int, string>>((items, policy) => new(Pairs(items), EqualityComparer<int>.Default, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "hash-dictionary":
                Check<ValueHashDictionary<int, string>>((items, policy) => new(Pairs(items), EqualityComparer<int>.Default, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "sorted-dictionary":
                Check<ValueSortedDictionary<int, string>>((items, policy) => new(Pairs(items), Comparer<int>.Default, valueComparer: policy), (a, b) => a == b, (a, b) => a != b); break;
            case "sorted-array-dictionary":
                Check<ValueSortedArrayDictionary<int, string>>((items, policy) => new(Pairs(items), Comparer<int>.Default, valueComparer: policy), (a, b) => a == b, (a, b) => a != b); break;
            case "frozen-dictionary":
                Check<ValueFrozenDictionary<int, string>>((items, policy) => new(Pairs(items), EqualityComparer<int>.Default, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "ordered-dictionary":
                Check<ValueOrderedDictionary<int, string>>((items, policy) => new(Pairs(items), EqualityComparer<int>.Default, policy), (a, b) => a == b, (a, b) => a != b); break;
            case "multimap":
                Check<ValueMultiMap<int, string>>((items, policy) => new(Pairs(items), valueComparer: policy), (a, b) => a == b, (a, b) => a != b); break;
            case "priority-queue":
                Check<ValuePriorityQueue<string, int>>((items, policy) => new(Entries(items), elementComparer: policy), (a, b) => a == b, (a, b) => a != b); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static void Check<T>(Func<string[], IEqualityComparer<string>, T> create,
        Func<T?, T?, bool> equal, Func<T?, T?, bool> unequal) where T : class, IEquatable<T>
    {
        var policy = new IgnoreCasePolicy();
        var first = create(["Alpha", "beta"], policy);
        var equivalent = create(["ALPHA", "BETA"], policy);
        var different = create(["Alpha", "gamma"], policy);
        var otherPolicy = create(["Alpha", "beta"], new IgnoreCasePolicy());
        var empty = create([], policy);
        var equalEmpty = create([], policy);
        var differentEmptyPolicy = create([], new IgnoreCasePolicy());

        CheckPair(null, null, true);
        CheckPair(first, null, false);
        CheckPair(first, first, true);
        CheckPair(first, equivalent, true);
        CheckPair(first, different, false);
        CheckPair(first, otherPolicy, false);
        CheckPair(first, empty, false);
        CheckPair(empty, equalEmpty, true);
        CheckPair(empty, differentEmptyPolicy, false);

        void CheckPair(T? left, T? right, bool expected)
        {
            Assert.Equal(expected, equal(left, right));
            Assert.Equal(expected, equal(right, left));
            Assert.Equal(!expected, unequal(left, right));
            Assert.Equal(!expected, unequal(right, left));
            Assert.Equal(expected, object.Equals(left, right));
            Assert.Equal(expected, object.Equals(right, left));
            // Framework's IEquatable<T> metadata lacks nullable annotations; null is an intentional input here.
            if (left is not null) Assert.Equal(expected, left.Equals(right!));
            if (right is not null) Assert.Equal(expected, right.Equals(left!));
            if (expected && left is not null && right is not null)
                Assert.Equal(left.GetHashCode(), right.GetHashCode());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Concrete_foreach_patterns_enumerate_the_snapshot_contents(bool empty)
    {
        string[] input = empty ? [] : ["b", "a", "c"];
        var policy = StringComparer.Ordinal;
        var observed = new List<string>();
        foreach (var item in new ValueArray<string>(input, policy)) observed.Add(item);
        AssertSequence(input);
        foreach (var item in new ValueList<string>(input, policy)) observed.Add(item);
        AssertSequence(input);
        foreach (var item in new ValueStack<string>(input, policy)) observed.Add(item);
        AssertSequence(input);
        foreach (var item in new ValueQueue<string>(input, policy)) observed.Add(item);
        AssertSequence(input);
        foreach (var item in new ValueDeque<string>(input, policy)) observed.Add(item);
        AssertSequence(input);
        foreach (var item in new ValueSet<string>(input, policy)) observed.Add(item);
        AssertSet();
        foreach (var item in new ValueHashSet<string>(input, policy)) observed.Add(item);
        AssertSet();
        foreach (var item in new ValueSortedSet<string>(input, policy, policy)) observed.Add(item);
        AssertSequence(input.OrderBy(item => item, policy));
        foreach (var item in new ValueFrozenSet<string>(input, policy)) observed.Add(item);
        AssertSet();
        foreach (var pair in new ValueDictionary<int, string>(Pairs(input))) observed.Add(pair.Key + ":" + pair.Value);
        AssertPairs();
        foreach (var pair in new ValueHashDictionary<int, string>(Pairs(input))) observed.Add(pair.Key + ":" + pair.Value);
        AssertPairs();
        foreach (var pair in new ValueSortedDictionary<int, string>(Pairs(input))) observed.Add(pair.Key + ":" + pair.Value);
        AssertSequence(Pairs(input).Select(pair => pair.Key + ":" + pair.Value));
        foreach (var pair in new ValueSortedArrayDictionary<int, string>(Pairs(input))) observed.Add(pair.Key + ":" + pair.Value);
        AssertSequence(Pairs(input).Select(pair => pair.Key + ":" + pair.Value));
        foreach (var pair in new ValueFrozenDictionary<int, string>(Pairs(input))) observed.Add(pair.Key + ":" + pair.Value);
        AssertPairs();
        foreach (var pair in new ValueOrderedDictionary<int, string>(Pairs(input))) observed.Add(pair.Key + ":" + pair.Value);
        AssertSequence(Pairs(input).Select(pair => pair.Key + ":" + pair.Value));
        foreach (var pair in new ValueMultiMap<int, string>(Pairs(input))) observed.Add(pair.Key + ":" + Assert.Single(pair.Value));
        AssertPairs();
        foreach (var entry in new ValuePriorityQueue<string, int>(Entries(input))) observed.Add(entry.Element);
        AssertSequence(input);

        void AssertSequence(IEnumerable<string> expected)
        {
            Assert.Equal(expected, observed);
            observed.Clear();
        }
        void AssertSet()
        {
            observed.Sort(policy);
            AssertSequence(input.OrderBy(item => item, policy));
        }
        void AssertPairs()
        {
            observed.Sort(policy);
            AssertSequence(Pairs(input).Select(pair => pair.Key + ":" + pair.Value).OrderBy(item => item, policy));
        }
    }

    private static IEnumerable<KeyValuePair<int, string>> Pairs(string[] items)
        => items.Select((item, index) => new KeyValuePair<int, string>(index, item));
    private static IEnumerable<(string Element, int Priority)> Entries(string[] items)
        => items.Select((item, index) => (item, index));

    private sealed class IgnoreCasePolicy : IEqualityComparer<string>
    {
        public bool Equals(string? left, string? right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);
        public int GetHashCode(string value) => StringComparer.OrdinalIgnoreCase.GetHashCode(value);
    }
}
