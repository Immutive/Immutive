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

#if !NETFRAMEWORK
    [Theory]
    [InlineData(128, true)]
    [InlineData(128, false)]
    [InlineData(4096, true)]
    [InlineData(4096, false)]
    public void Sorted_overlap_with_few_probes_has_bounded_allocation(int count, bool expected)
    {
        var value = new ValueSortedSet<int>(Enumerable.Range(0, count));
        var probes = new HashSet<int> { -1, -2, expected ? count - 1 : count };
        Assert.Equal(expected, value.Overlaps(probes));

        const int calls = 8;
        var fresh = Enumerable.Range(0, calls)
            .Select(_ => new ValueSortedSet<int>(Enumerable.Range(0, count))).ToArray();
        int hits = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < calls; i++)
            if (fresh[i].Overlaps(probes)) hits++;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(expected ? calls : 0, hits);
        // Allow fixed enumeration overhead but less than a copy of even 128 integers.
        Assert.InRange(allocated, 0L, 256L * calls);
    }
#endif

    [Fact]
    public void Sorted_overlap_uses_receiver_equality_when_ordering_and_probe_equality_disagree()
    {
        var items = Enumerable.Range(0, 128).Select(i => $"A{i}").ToArray();
        var folded = new ValueSortedSet<string>(items, StringComparer.Ordinal, Policy);
        var exact = new ValueSortedSet<string>(items, Policy, StringComparer.Ordinal);

        Assert.True(folded.Overlaps(new HashSet<string>(StringComparer.Ordinal) { "a1" }));
        Assert.False(exact.Overlaps(new HashSet<string>(Policy) { "a1" }));
    }

    [Fact]
    public void Sorted_overlap_does_not_order_probes_or_skip_custom_hash_failures()
    {
        var items = Enumerable.Range(0, 128);
        var order = Comparer<int>.Create((x, y) => x < 0 || y < 0
            ? throw new InvalidOperationException() : x.CompareTo(y));
        var probes = new HashSet<int> { -1 };
        Assert.False(new ValueSortedSet<int>(items, order).Overlaps(probes));

        var value = new ValueSortedSet<int>(items, Comparer<int>.Default, new RejectNegativeHash());
        Assert.Throws<InvalidOperationException>(() => value.Overlaps(probes));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(1024)]
    public void Sorted_overlap_preserves_the_first_hit_and_disposal_across_the_switch(int misses)
    {
        bool disposed = false;
        IEnumerable<string?> Probes()
        {
            try
            {
                for (int i = 0; i < misses; i++) yield return "missing";
                yield return null;
                throw new InvalidOperationException("Read past the match.");
            }
            finally { disposed = true; }
        }

        var value = new ValueSortedSet<string?>(Enumerable.Range(0, 15).Select(i => i.ToString()).Append(null));
        Assert.Throws<ArgumentNullException>("other", () => value.Overlaps(null!));
        var probes = new SinglePass(Probes());
        Assert.True(((IImmutableSet<string?>)value).Overlaps(probes));
        Assert.True(disposed);
        Assert.Equal(1, probes.EnumerationCount);
    }

    [Fact]
    public void Sorted_overlap_keeps_user_defined_default_ordering_out_of_membership_checks()
    {
        var value = new ValueSortedSet<NonNegative>(Enumerable.Range(0, 128).Select(i => new NonNegative(i)));
        Assert.False(value.Overlaps([new NonNegative(-1)]));
    }

    private readonly struct NonNegative(int value) : IComparable<NonNegative>
    {
        private int Value { get; } = value;
        public int CompareTo(NonNegative other) =>
            Value < 0 || other.Value < 0 ? throw new InvalidOperationException() : Value.CompareTo(other.Value);
    }

    [Fact]
    public void Sorted_overlap_keeps_platform_hash_semantics_for_distinct_nan_payloads()
    {
        var a = BitConverter.Int64BitsToDouble(0x7ff8000000000001);
        var b = BitConverter.Int64BitsToDouble(0x7ff8000000000002);
        var items = Enumerable.Range(0, 15).Select(i => (double)i).Append(a).ToArray();
        var value = new ValueSortedSet<double>(items);
        var reference = new HashSet<double>(items);
        foreach (var probes in new[] { new[] { b }, new[] { -1.0, -2.0, b } })
            Assert.Equal(reference.Overlaps(probes), value.Overlaps(probes));
    }

    private sealed class RejectNegativeHash : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x == y;
        public int GetHashCode(int value) => value < 0 ? throw new InvalidOperationException() : value;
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
