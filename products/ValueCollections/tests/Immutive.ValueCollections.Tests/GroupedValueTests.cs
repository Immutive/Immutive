using System.Linq;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public class GroupedValueTests
{
    private sealed class CollisionPolicy : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Equals(x, y);
        public int GetHashCode(string item) => 0;
    }

    [Fact]
    public void HashCollisionsDoNotMergeClassesOrDistinctPolicies()
    {
        var policy = new CollisionPolicy();
        string[] items = ["X", "x", "y"];
        var bag = items.ToValueMultiSet(policy);
        var other = Enumerable.Reverse(items).ToValueMultiSet(policy);
        Assert.True(bag.Equals(other));
        Assert.Equal(bag.GetHashCode(), other.GetHashCode());
        Assert.Equal(2, bag.CountOf("X"));
        Assert.False(bag.Equals(items.ToValueMultiSet(new CollisionPolicy())));
        var groups = items.ToValueLookup(x => x, policy, policy);
        Assert.True(groups.Equals(Enumerable.Reverse(items).ToValueLookup(x => x, policy, policy)));
        Assert.False(groups.Equals(items.ToValueLookup(x => x, policy, new CollisionPolicy())));
        Assert.Equal(2, groups.Count);
        Assert.True(ValueMultiSet<string>.Empty.Add("a").Remove("a").Equals(ValueMultiSet<string>.Empty));
        Assert.Empty(ValueLookup<int, string>.Empty);
    }

    [Fact]
    public void RepeatedGroupViewsAllocateNoManagedStorage()
    {
        var groups = Enumerable.Range(0, 32).ToValueLookup(i => i % 2);
        static int Read(ValueLookup<int, int> values)
        {
            int sum = 0;
            for (int i = 0; i < 1024; i++) sum += values[i % 2].AsSpan()[0];
            return sum;
        }
        Assert.Equal(512, Read(groups));
        long start = GC.GetAllocatedBytesForCurrentThread();
        int sum = Read(groups);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(512, sum);
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void GroupsPreserveDuplicatesAndNullKeysButIgnoreKeyOrder()
    {
        var input = new (string? Key, int N)[] { ("a", 1), (null, 2), ("A", 3), ("a", 3) };
        var policy = StringComparer.OrdinalIgnoreCase;
        IValueLookup<string?, int> x = input.ToValueLookup(p => p.Key, p => p.N, policy);
        ILookup<string?, int> standard = x;
        Assert.Equal(2, standard.Count);
        Assert.Equal(new[] { 1, 3, 3 }, standard["A"]);
        Assert.Equal(new[] { 2 }, standard[null]);
        Assert.Empty(x["missing"]);
        Assert.True(standard.Contains(null));
        Assert.Equal("a", standard.Single(g => g.Key != null).Key);
        var y = input.Skip(1).Take(1).Concat(input.Take(1)).Concat(input.Skip(2))
            .ToValueLookup(p => p.Key, p => p.N, policy);
        Assert.True(x.Equals(y));
        Assert.Equal(x.GetHashCode(), y.GetHashCode());
        Assert.False(x.Equals(Enumerable.Reverse(input).ToValueLookup(p => p.Key, p => p.N, policy)));
        Assert.False(x.Equals(input.ToValueLookup(p => p.Key, p => p.N)));
        Assert.False(x.Remove(null, 2).Contains(null));
        Assert.False(x.RemoveKey("A").Contains("a"));
        Assert.True(x.Remove("a", 3).Add("A", 3).Equals(x));
        Assert.Same(x, x.Remove("a", 7));
        Assert.Same(x, x.Remove("b", 1));
        Assert.Same(x, x.RemoveKey("b"));
        Assert.Same(x, x.AddRange("b", Array.Empty<int>()));
    }

    [Fact]
    public void InitialLookupProjectsEachItemOnceWithDistinctPolicies()
    {
        int reads = 0;
        IEnumerable<string?> Once()
        {
            Assert.Equal(1, ++reads);
            yield return "A";
            yield return null;
            yield return "a";
        }
        string[] values = ["first", "second", "third"];
        int projected = 0;
        var lookup = Once().ToValueLookup(key => key, _ => values[projected++],
            StringComparer.OrdinalIgnoreCase, StringComparer.Ordinal);
        Assert.Same(StringComparer.OrdinalIgnoreCase, lookup.KeyComparer);
        Assert.Same(StringComparer.Ordinal, lookup["a"].ElementComparer);
        Assert.Equal(new[] { "first", "third" }, lookup["a"]);
        Assert.Equal(new[] { "second" }, lookup[null]);
    }

    [Fact]
    public void FailedAppendBeforeFirstBuildKeepsPrefixAcrossCollidingUpdates()
    {
        static IEnumerable<int> Fail()
        {
            yield return 1;
            throw new FormatException();
        }

        var key = new string('X', 2);
        var builder = new ValueLookupBuilder<string, int>(new CollisionPolicy());
        builder.Add("Y", 7);
        Assert.Throws<FormatException>(() => builder.AddRange(key, Fail()));
        var first = builder.Build();
        builder.AddRange("xx", [2, 2]);
        builder.Add("Z", 3);
        var next = builder.Build();

        Assert.Equal(new[] { 1 }, first["xx"]);
        Assert.Empty(first["Z"]);
        Assert.Equal(new[] { 1, 2, 2 }, next[key]);
        Assert.Equal(new[] { 3 }, next["z"]);
        Assert.Same(key, Assert.Single(next, group => group.Key == "XX").Key);
        Assert.Equal(new[] { 7 }, first["Y"]);
        Assert.Same(first["Y"], next["y"]);
        Assert.Same(next, builder.Build());
    }

    [Fact]
    public void SnapshotsKeepSpansAndPolicies()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var b = new ValueLookupBuilder<int, string>(elementComparer: policy);
        b.Add(1, "A");
        var first = b.Build();
        var span = first[1].AsSpan();
        b.Add(1, "B");
        Assert.Equal("A", span[0]);
        Assert.True(span.Overlaps(first[1].AsSpan()));
        Assert.False(span.Overlaps(b.Build()[1].AsSpan()));
        Assert.Same(policy, first[0].ElementComparer);
        Assert.True(first.Remove(1, "a")[1].AsSpan().IsEmpty);
        Assert.True(first.AddRange(1, new[] { "b" }).Equals(b.Build()));
        Assert.True(first.Equals(new[] { "a" }.ToValueLookup(_ => 1, elementComparer: policy)));
        var source = new[] { 1, 2 };
        var array = new ValueArray<int>(source);
        source[0] = 42;
        Assert.Equal(1, array.AsSpan()[0]);
        Assert.Equal(2, array.AsSpan().Slice(1)[0]);
    }

    [Fact]
    public void CountsIncludeDuplicatesAndRetainFirstRepresentative()
    {
        IValueMultiSet<int> a = [1, 2, 1];
        Assert.True(a.Equals(new[] { 2, 1, 1 }.ToValueMultiSet()));
        Assert.False(a.Equals(new[] { 2, 1, 2 }.ToValueMultiSet()));
        Assert.False(a.Equals(a.Remove(1)));
        Assert.Same(a, a.Remove(3));
        var b = new ValueMultiSetBuilder<string?>(StringComparer.OrdinalIgnoreCase);
        b.Add(null);
        b.Add("a");
        var old = b.Build();
        b.Add("A");
        var next = b.Build();
        Assert.Equal(3, next.Count);
        Assert.Equal(2, next.DistinctCount);
        Assert.Equal(2, next.CountOf("A"));
        Assert.Equal(2, next.Count(x => x == "a"));
        Assert.Equal(1, old.CountOf("a"));
        Assert.True(next.Remove("a").Equals(old));
        Assert.False(next.Remove(null).Contains(null));
        Assert.True(next.Equals(next.ToValueMultiSet()));
        Assert.False(next.Equals(next.ToValueMultiSet(EqualityComparer<string?>.Default)));
    }

    [Fact]
    public void BulkCountsKeepFirstRepresentativesAcrossCollisions()
    {
        var policy = new CollisionPolicy();
        var first = new string('X', 2);
        string[] items = [first, "y", "xx", "Y", "XX", "z", "y", "xX"];
        int reads = 0;
        IEnumerable<string> Once()
        {
            Assert.Equal(1, ++reads);
            foreach (var item in items) yield return item;
        }
        var bag = Once().ToValueMultiSet(policy);
        var builder = new ValueMultiSetBuilder<string>(policy);
        builder.AddRange(items);
        Assert.True(bag.Equals(builder.Build()));
        Assert.Same(policy, bag.ElementComparer);
        Assert.Same(bag, bag.ToValueMultiSet());
        Assert.Equal(4, bag.CountOf("xx"));
        Assert.All(bag.Where(x => policy.Equals(x, "xx")), x => Assert.Same(first, x));
        Assert.Equal(3, bag.Count(x => x == "y"));
        Assert.Equal(1, bag.CountOf("z"));
        Assert.Equal(3, bag.Remove("xx").CountOf("XX"));
        Assert.Equal(items.Length, bag.Count);
    }

    [Fact]
    public void BulkCountsPreserveNullAndPropagateEnumerationFailure()
    {
        string?[] values = [null, "a", null, "A", null];
        var bag = new ValueArray<string?>(values, StringComparer.OrdinalIgnoreCase).ToValueMultiSet();
        Assert.Equal(3, bag.CountOf(null));
        Assert.Equal(2, bag.CountOf("a"));
        Assert.Same(StringComparer.OrdinalIgnoreCase, bag.ElementComparer);
        Assert.True(ValueMultiSet.Create<string?>(values).Equals(values.ToValueMultiSet()));
        bool disposed = false;
        IEnumerable<string?> Fail()
        {
            try
            {
                foreach (var item in values) yield return item;
                throw new FormatException();
            }
            finally { disposed = true; }
        }
        Assert.Throws<FormatException>(() => Fail().ToValueMultiSet());
        Assert.True(disposed);
    }

#if NET10_0_OR_GREATER
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatingOneClassDoesNotAllocatePerOccurrence(bool span)
    {
        long Measure(int[] source)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            var result = span ? ValueMultiSet.Create<int>(source) : source.ToValueMultiSet();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.Equal(source.Length, result.CountOf(0));
            return bytes;
        }
        int[] small = new int[16], large = new int[1024];
        Measure(small);
        Measure(large);
        Assert.Equal(Measure(small), Measure(large));
    }
#endif

    [Fact]
    public void SmallInputsMatchLinqAndFrequencyModel()
    {
        for (int code = 0; code < 729; code++)
        {
            int n = code;
            var data = Enumerable.Range(0, 6).Select(_ => { int item = n % 3; n /= 3; return item; }).ToArray();
            var lookup = data.ToValueLookup(i => i % 2);
            var bag = data.ToValueMultiSet();
            var reverse = Enumerable.Reverse(data).ToValueMultiSet();
            Assert.True(bag == reverse);
            Assert.True(bag == ValueMultiSet.Create<int>(data));
            Assert.Equal(reverse.GetHashCode(), bag.GetHashCode());
            Assert.Equal(data.OrderBy(i => i), bag.OrderBy(i => i));
            foreach (var key in Enumerable.Range(0, 4))
            {
                Assert.Equal(data.Where(i => i % 2 == key), lookup[key]);
                Assert.Equal(data.Count(i => i == key), bag.CountOf(key));
                Assert.True(bag.Add(key).Remove(key).Equals(bag));
            }
        }
    }
}
