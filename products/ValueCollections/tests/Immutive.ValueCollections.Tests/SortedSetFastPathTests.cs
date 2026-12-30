using System.Collections.Immutable;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class SortedSetFastPathTests
{
#if !NETFRAMEWORK
    [Theory]
    [InlineData("array")]
    [InlineData("stream")]
    [InlineData("snapshot")]
    [InlineData("repeat")]
    [InlineData("list")]
    public void Same_order_first_comparison_does_not_copy_the_receiver(string input)
    {
        var values = Enumerable.Range(0, 128).Select(DateOnly.FromDayNumber).ToArray();
        IEnumerable<DateOnly> other = input switch
        {
            "array" => values,
            "repeat" => values.Append(values[0]).ToArray(),
            "list" => values.ToList(),
            "stream" => values.Where(_ => true),
            _ => new ValueSortedSet<DateOnly>(values.Reverse())
        };
        Assert.True(new ValueSortedSet<DateOnly>(values).SetEquals(other));

        // Warm the enumerators on a separate set. Measure the first call on each snapshot.
        var fresh = Enumerable.Range(0, 8).Select(_ => new ValueSortedSet<DateOnly>(values)).ToArray();
        int matches = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var set in fresh)
            if (set.SetEquals(other)) matches++;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(fresh.Length, matches);
        Assert.InRange(allocated, 0L, 256L * fresh.Length);
    }
#endif

    [Fact]
    public void Set_equality_matches_distinct_members_for_every_short_input()
    {
        // Every subset of {0,1,2} against every sequence of length 0..4.
        var domain = Enumerable.Range(0, 3);
        for (int mask = 0; mask < 8; mask++)
        {
            var set = new ValueSortedSet<int>(domain.Where(x => (mask & (1 << x)) != 0));
            IImmutableSet<int> standard = set;
            for (int length = 0, words = 1; length <= 4; length++, words *= 3)
            for (int code = 0; code < words; code++)
            {
                var input = new int[length];
                int bits = 0, digits = code;
                for (int i = 0; i < length; i++, digits /= 3)
                {
                    input[i] = digits % 3;
                    bits |= 1 << input[i];
                }
                Assert.Equal(mask == bits, set.SetEquals(input));
                Assert.Equal(mask == bits, standard.SetEquals(input.Where(_ => true)));
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(63)]
    [InlineData(128)]
    public void Repetitions_before_or_after_the_last_match_do_not_restart_input(int prefix)
    {
        int starts = 0, disposals = 0;
        IEnumerable<int> Input()
        {
            starts++;
            try
            {
                for (int i = 0; i < prefix; i++) yield return i;
                for (int i = 0; i < 4096; i++) yield return 127;
                for (int i = 126; i >= prefix; i--) yield return i;
            }
            finally { disposals++; }
        }
        Assert.True(new ValueSortedSet<int>(Enumerable.Range(0, 128)).SetEquals(Input()));
        Assert.Equal(1, starts);
        Assert.Equal(1, disposals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_an_unknown_member_can_short_circuit_the_throwing_tail(bool repeat)
    {
        var set = new ValueSortedSet<int>(Enumerable.Range(0, 128));
        bool disposed = false;
        IEnumerable<int> Input(bool outside)
        {
            try
            {
                for (int i = 0; i < 128; i++) yield return i;
                if (repeat) yield return 0;
                if (outside) yield return 128;
                throw new InvalidOperationException();
            }
            finally { disposed = true; }
        }
        Assert.False(set.SetEquals(Input(true)));
        Assert.True(disposed);
        disposed = false;
        Assert.Throws<InvalidOperationException>(() => set.SetEquals(Input(false)));
        Assert.True(disposed);
        Assert.Throws<ArgumentNullException>("other", () => set.SetEquals(null!));
    }

    [Fact]
    public void Receiver_policy_controls_membership_even_for_another_sorted_snapshot()
    {
        var exact = new ValueSortedSet<string?>([null, "A", "b"]);
        var folded = new ValueSortedSet<string?>([null, "a", "b"], StringComparer.OrdinalIgnoreCase, StringComparer.OrdinalIgnoreCase);
        Assert.False(exact.SetEquals(folded));
        Assert.True(folded.SetEquals(exact));
        Assert.True(exact.SetEquals([null, "b", null, "A"]));
        Assert.True(exact.SetEquals(new ValueSortedSet<string?>(exact, StringComparer.Ordinal, StringComparer.Ordinal)));
    }

    [Fact]
    public void Singleton_equality_does_not_require_native_integer_ordering()
    {
        Assert.False(new ValueSortedSet<IntPtr>([IntPtr.Zero]).SetEquals([new IntPtr(1)]));
        Assert.False(new ValueSortedSet<UIntPtr>([UIntPtr.Zero]).SetEquals([new UIntPtr(1u)]));
    }

    [Fact]
    public void Custom_hash_failures_are_preserved_even_for_identical_inputs()
    {
        var set = new ValueSortedSet<int>(Enumerable.Range(0, 128), Comparer<int>.Default, new ThrowingHash());
        Assert.Throws<InvalidOperationException>(() => set.SetEquals(set));
    }

    private sealed class ThrowingHash : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x == y;
        public int GetHashCode(int value) => throw new InvalidOperationException();
    }

    [Fact]
    public void Single_edits_keep_the_original_representative_and_snapshot()
    {
        var first = new string('a', 2);
        var equal = new string('a', 2);
        var set = ValueSortedSet<string>.Empty.Add(first);
        Assert.Same(first, Assert.Single(set.Add(equal)));
        Assert.Same(set, set.Remove("missing"));
        Assert.Empty(set.Remove(equal));
        Assert.Same(first, Assert.Single(set));

        var collision = new ValueSortedSet<string>([first], StringComparer.OrdinalIgnoreCase);
        Assert.Throws<ArgumentException>(() => collision.Add("AA"));
        Assert.Same(collision, collision.Remove("AA"));
        Assert.Same(first, Assert.Single(collision));
    }
}
