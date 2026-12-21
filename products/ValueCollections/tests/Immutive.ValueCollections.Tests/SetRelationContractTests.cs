using System.Collections;
using System.Collections.Immutable;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class SetRelationContractTests
{
    private static readonly StringComparer Policy = StringComparer.OrdinalIgnoreCase;

    [Theory]
    [InlineData(ValueSetStorage.PersistentHash)]
    [InlineData(ValueSetStorage.Hash)]
    [InlineData(ValueSetStorage.Sorted)]
    [InlineData(ValueSetStorage.Frozen)]
    public void Relations_use_distinct_members_under_the_receivers_policy(ValueSetStorage storage)
    {
        // Expected values are mathematical set relations, not results from another implementation.
        // Order: subset, proper subset, superset, proper superset, overlap, equality.
        (string Name, string?[] Receiver, string?[] Other, bool[] Expected)[] cases =
        [
            ("empty other", [null, "A", "b"], [], [false, false, true, true, false, false]),
            ("proper subset with equal raw count", [null, "A", "b"], [null, null, "a"], [false, false, true, true, true, false]),
            ("proper subset with larger raw count", [null, "A", "b"], [null, null, "a", "A", "a", "A"], [false, false, true, true, true, false]),
            ("same members repeated", [null, "A", "b"], [null, null, "a", "A", "b", "B"], [true, false, true, false, true, true]),
            ("proper superset repeated", [null, "A", "b"], [null, "a", "A", "B", "c", "C"], [true, true, false, false, true, false]),
            ("overlap and missing member", [null, "A", "b"], [null, "missing", "MISSING"], [false, false, false, false, true, false]),
            ("disjoint repeated members", [null, "A", "b"], ["missing", "MISSING"], [false, false, false, false, false, false]),
            ("both empty", [], [], [true, false, true, false, false, true]),
            ("empty receiver", [], [null, null], [true, true, false, false, false, false]),
            ("singleton repeated", [null], [null, null], [true, false, true, false, true, true]),
            ("singleton and empty", [null], [], [false, false, true, true, false, false]),
        ];

        foreach (var test in cases)
        {
            var value = Create(storage, test.Receiver);
            var builder = new ValueSetBuilder<string?>(test.Receiver, storage, Policy,
                storage == ValueSetStorage.Sorted ? Policy : null);
            var original = value.ToArray();
            int hash = value.GetHashCode();
            foreach (var query in Queries(value, builder))
            {
                bool expected = test.Expected[query.Relation];
                Assert.True(query.Invoke(test.Other) == expected, $"{test.Name}: {query.Name}, array input; expected {expected}.");
                var input = new SinglePass(test.Other);
                Assert.True(query.Invoke(input) == expected, $"{test.Name}: {query.Name}, single-pass input; expected {expected}.");
                Assert.InRange(input.EnumerationCount, 0, 1);
            }
            Assert.Equal(original, value.ToArray());
            Assert.Equal(hash, value.GetHashCode());
            Assert.Equal(test.Receiver.Length, builder.Count);
            Assert.True(new HashSet<string?>(test.Receiver, Policy).SetEquals(builder));
        }
    }

    [Theory]
    [InlineData(ValueSetStorage.PersistentHash)]
    [InlineData(ValueSetStorage.Hash)]
    [InlineData(ValueSetStorage.Sorted)]
    [InlineData(ValueSetStorage.Frozen)]
    public void Relations_reject_null_input_even_for_empty_receivers(ValueSetStorage storage)
    {
        foreach (string?[] input in new string?[][] { [], [null, "A", "b"] })
        {
            var value = Create(storage, input);
            var builder = new ValueSetBuilder<string?>(input, storage, Policy,
                storage == ValueSetStorage.Sorted ? Policy : null);
            foreach (var query in Queries(value, builder))
                Assert.Throws<ArgumentNullException>("other", () => query.Invoke(null!));
        }
    }

    [Fact]
    public void Multimap_groups_ignore_duplicates_when_testing_proper_supersets()
    {
        var source = new ValueMultiMap<string, string>(
            [new("group", "A"), new("group", "b"), new("group", "C")], Policy, Policy);
        var snapshots = new[] { source, source.ToBuilder().Build(), source.Add("group", "D").Remove("group", "C") };
        foreach (var snapshot in snapshots)
        {
            var group = snapshot["GROUP"];
            Assert.Equal(3, group.Count);
            Assert.True(group.IsProperSupersetOf(["a", "A", "B"]));
            Assert.True(((IImmutableSet<string>)group).IsProperSupersetOf(["a", "A", "B"]));
        }
    }

    private static IValueSet<string?> Create(ValueSetStorage storage, IEnumerable<string?> input) => storage switch
    {
        ValueSetStorage.PersistentHash => new ValueSet<string?>(input, Policy),
        ValueSetStorage.Hash => new ValueHashSet<string?>(input, Policy),
        ValueSetStorage.Sorted => new ValueSortedSet<string?>(input, Policy, Policy),
        ValueSetStorage.Frozen => new ValueFrozenSet<string?>(input, Policy),
        _ => throw new ArgumentOutOfRangeException(nameof(storage))
    };

    private static (string Name, int Relation, Func<IEnumerable<string?>, bool> Invoke)[] Queries(
        IValueSet<string?> value, ValueSetBuilder<string?> builder)
    {
        IImmutableSet<string?> standard = value;
        return
        [
            ("value subset", 0, value.IsSubsetOf),
            ("value proper subset", 1, value.IsProperSubsetOf),
            ("value superset", 2, value.IsSupersetOf),
            ("value proper superset", 3, value.IsProperSupersetOf),
            ("value overlap", 4, value.Overlaps),
            ("value equality", 5, value.SetEquals),
            ("immutable subset", 0, standard.IsSubsetOf),
            ("immutable proper subset", 1, standard.IsProperSubsetOf),
            ("immutable superset", 2, standard.IsSupersetOf),
            ("immutable proper superset", 3, standard.IsProperSupersetOf),
            ("immutable overlap", 4, standard.Overlaps),
            ("immutable equality", 5, standard.SetEquals),
            ("builder subset", 0, builder.IsSubsetOf),
            ("builder proper subset", 1, builder.IsProperSubsetOf),
            ("builder superset", 2, builder.IsSupersetOf),
            ("builder proper superset", 3, builder.IsProperSupersetOf),
            ("builder overlap", 4, builder.Overlaps),
            ("builder equality", 5, builder.SetEquals)
        ];
    }

    private sealed class SinglePass(IEnumerable<string?> values) : IEnumerable<string?>
    {
        public int EnumerationCount { get; private set; }
        public IEnumerator<string?> GetEnumerator()
        {
            if (++EnumerationCount != 1) throw new InvalidOperationException("Input was enumerated more than once.");
            return values.GetEnumerator();
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
