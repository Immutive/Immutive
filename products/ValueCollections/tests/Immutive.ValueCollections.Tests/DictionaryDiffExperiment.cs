using System.Diagnostics;
using Xunit;
using static Immutive.ValueCollections.Benchmarks.DictionaryDiffModel;
using Bucket = Immutive.ValueCollections.ValueDictionary<int, int>;

namespace Immutive.ValueCollections.Tests;

// 実験専用。既存の辞書内部を推測せず、外側の固定分割で共有を明示する。
public class DictionaryDiffExperiment(Xunit.Abstractions.ITestOutputHelper output)
{
    private sealed class Magnitude : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => Math.Abs((long)x) == Math.Abs((long)y);
        public int GetHashCode(int value) => Math.Abs((long)value).GetHashCode();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    public void RepresentativesAndLogicalChangesAreDistinct(int width)
    {
        var comparer = new Magnitude();
        var before = Build([new(1, 2), new(3, 4), new(5, 7), new(8, 0)], width, comparer, comparer);
        var after = Build([new(-1, 2), new(3, -4), new(-5, 8), new(9, 0)], width, comparer, comparer);
        Change[] expected =
        [
            new(1, 2, 2, -1, true), new(3, 4, -4, null, true), new(5, 7, 8, -5),
            new(8, 0, null), new(9, null, 0)
        ];
        Assert.Equal(expected, Diff(before, after).Changes);
    }

    [Fact]
    public void RemovingAndReinsertingAnEquivalentKeyPreservesTheNewRepresentative()
    {
        var comparer = new Magnitude();
        var before = Build([new(1, 2), new(3, 4)], 64, comparer, comparer);
        var after = Update(before, [new(-1, null), new(-1, -2)]);

        Assert.Equal(1, Assert.Single(before[1]).Key);
        Assert.Equal(-1, Assert.Single(after[1]).Key);
        Assert.Same(before[3], after[3]);

        var full = Diff(before, after, skipShared: false);
        var skipped = Diff(before, after);
        var expected = new Change(1, 2, -2, -1, RepresentativeOnly: true);
        Assert.Equal(expected, Assert.Single(full.Changes));
        Assert.Equal(expected, Assert.Single(skipped.Changes));
        Assert.Equal(4, full.Visits);
        Assert.Equal(2, skipped.Visits);
    }

    [Fact]
    public void MixedRepresentativesMatchAnIndependentFullJoin()
    {
        var comparer = new Magnitude();
        var random = new Random(17);
        int Signed(int value) => random.Next(2) == 0 ? value : -value;
        KeyValuePair<int, int>[] Snapshot() => Enumerable.Range(0, 257)
            .Where(_ => random.Next(4) != 0)
            .Select(k => new KeyValuePair<int, int>(Signed(k), Signed(random.Next(3)))).ToArray();

        for (int iteration = 0; iteration < 8; iteration++)
        {
            var left = Snapshot();
            var right = Snapshot();
            // Canonical integer keys, independent of the experiment's comparer and partitioning.
            var a = left.ToDictionary(p => Math.Abs(p.Key));
            var b = right.ToDictionary(p => Math.Abs(p.Key));
            var expected = new List<Change>();
            foreach (int id in a.Keys.Union(b.Keys))
            {
                bool existed = a.TryGetValue(id, out var old);
                bool exists = b.TryGetValue(id, out var next);
                if (!existed) expected.Add(new(next.Key, null, next.Value));
                else if (!exists) expected.Add(new(old.Key, old.Value, null));
                else if (!old.Equals(next))
                    expected.Add(new(old.Key, old.Value, next.Value, old.Key == next.Key ? null : next.Key,
                        Math.Abs(old.Value) == Math.Abs(next.Value)));
            }
            var actual = Diff(Build(left, 64, comparer, comparer), Build(right, 64, comparer, comparer));
            Assert.Equal(expected.OrderBy(c => c.Key), actual.Changes);
            Assert.Equal(left.Length + right.Length, actual.Visits);
        }
    }

    [Fact]
    public void IncompatiblePoliciesOrPartitionsAreNotAnEmptyDiff()
    {
        var comparer = new Magnitude();
        var before = Build([new(1, 2)], 1, comparer, comparer);
        Assert.Throws<ArgumentException>(() => Diff(before, Build([new(1, 2)], 1, new Magnitude(), comparer)));
        Assert.Throws<ArgumentException>(() => Diff(before, Build([new(1, 2)], 1, comparer, new Magnitude())));
        Assert.Throws<ArgumentException>(() => Diff(before, Build([new(1, 2)], 64, comparer, comparer)));
    }

    [Theory]
    [InlineData(0, false, 0)]
    [InlineData(1, false, 128)]
    [InlineData(64, false, 8192)]
    [InlineData(1, true, 8192)]
    [InlineData(0, true, 8192)]
    public void CompareWithFlatModel(int modifiedBuckets, bool rebuild, int expectedVisits)
    {
        const int width = 64;
        var original = Enumerable.Range(0, 4096).ToDictionary(k => k);
        var target = new Dictionary<int, int>(original);
        var before = original.GroupBy(p => p.Key % width).OrderBy(g => g.Key).Select(g => new Bucket(g)).ToArray();
        var edits = new List<Edit>();
        for (int key = 0; key < modifiedBuckets; key++)
        {
            target[key] = -1;
            target.Remove(key + width);
            target.Add(key + 4096, 0);
            edits.Add(new(key, -1));
            edits.Add(new(key + width, null));
            edits.Add(new(key + 4096, 0));
        }
        var after = rebuild ? Build(target.ToArray(), width) : Update(before, edits.ToArray());

        var expected = original.Keys.Union(target.Keys).OrderBy(k => k)
            .Select(k => new Change(k, original.TryGetValue(k, out var a) ? a : null,
                target.TryGetValue(k, out var b) ? b : null))
            .Where(c => c.Before != c.After).ToArray();
        var result = Diff(before, after);
        Assert.Equal(expected, result.Changes);
        Assert.Equal(expectedVisits, result.Visits);
    }

    // 工程ごとの測定値はテスト出力に残し、経過時間を合否条件にしない。
    private TResult Measure<TResult>(string phase, Func<TResult> action)
    {
        var start = Stopwatch.GetTimestamp();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        var result = action();
        long delta = GC.GetAllocatedBytesForCurrentThread() - bytes;
        double microseconds = (Stopwatch.GetTimestamp() - start) * 1_000_000d / Stopwatch.Frequency;
        output.WriteLine($"{phase}: {microseconds:F1} us, {delta} B");
        return result;
    }

    [Theory]
    [InlineData(1, 1, 8192)]
    [InlineData(64, 1, 128)]
    [InlineData(64, 8, 1024)]
    [InlineData(64, 64, 8192)]
    public void SameEditCountDifferentLocality(int partitions, int touched, int visits)
    {
        const int size = 4096;
        var input = Enumerable.Range(0, size).Select(k => new KeyValuePair<int, int>(k, k)).ToArray();
        var keys = Enumerable.Range(0, 64).Select(i => i % touched + partitions * (i / touched)).ToArray();
        var edits = keys.Select(k => new Edit(k, ~k)).ToArray();
        var expected = keys.OrderBy(k => k).Select(k => new Change(k, k, ~k)).ToArray();

        var flat = Measure("flat build", () => Build(input, 1));
        var flatNext = Measure("flat update", () => Update(flat, edits));
        var baseline = Measure("flat diff", () => Diff(flat, flatNext));
        Assert.Equal(expected, baseline.Changes);
        Assert.Equal(2 * size, baseline.Visits);

        var before = Measure("partition build", () => Build(input, partitions));
        var after = Measure("partition update", () => Update(before, edits));
        var result = Measure("partition diff", () => Diff(before, after));
        Assert.Equal(expected, result.Changes);
        Assert.Equal(visits, result.Visits);
        var full = Diff(before, after, skipShared: false);
        Assert.Equal(expected, full.Changes);
        Assert.Equal(2 * size, full.Visits);
        Assert.Equal(touched, before.Zip(after, (a, b) => !ReferenceEquals(a, b)).Count(changed => changed));

        var rebuilt = Measure("rebuild", () => after.Select(b => new Bucket(b.ToArray())).ToArray());
        var again = Measure("rebuilt diff", () => Diff(before, rebuilt));
        Assert.Equal(expected, again.Changes);
        Assert.Equal(2 * size, again.Visits);
    }
}
