using System.Diagnostics;
using Xunit;
using Bucket = Immutive.ValueCollections.ValueDictionary<int, int>;

namespace Immutive.ValueCollections.Tests;

// 実験専用。既存の辞書内部を推測せず、外側の固定分割で共有を明示する。
public class DictionaryDiffExperiment(Xunit.Abstractions.ITestOutputHelper output)
{
    private readonly record struct Change(int Key, int? Before, int? After);

    private static (Change[] Changes, int Visits) Diff(Bucket[] before, Bucket[] after)
    {
        int visits = 0;
        var changes = new List<Change>();
        if (!ReferenceEquals(before, after))
        {
            for (int i = 0; i < before.Length; i++)
            {
                var left = before[i];
                var right = after[i];
                if (ReferenceEquals(left, right)) continue;
                foreach (var pair in left)
                {
                    visits++;
                    if (!right.TryGetValue(pair.Key, out var value)) changes.Add(new(pair.Key, pair.Value, null));
                    else if (pair.Value != value) changes.Add(new(pair.Key, pair.Value, value));
                }
                foreach (var pair in right)
                {
                    visits++;
                    if (!left.ContainsKey(pair.Key)) changes.Add(new(pair.Key, null, pair.Value));
                }
            }
        }
        return (changes.OrderBy(c => c.Key).ToArray(), visits);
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
        var after = modifiedBuckets == 0 && !rebuild ? before : before.ToArray();
        for (int key = 0; key < modifiedBuckets; key++)
        {
            target[key] = -1;
            target.Remove(key + width);
            target.Add(key + 4096, 0);
            after[key] = before[key].SetItem(key, -1).Remove(key + width).Add(key + 4096, 0);
        }
        if (rebuild)
            after = target.GroupBy(p => p.Key % width).OrderBy(g => g.Key).Select(g => new Bucket(g)).ToArray();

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
        var input = Enumerable.Range(0, size).ToDictionary(k => k);
        var keys = Enumerable.Range(0, 64).Select(i => i % touched + partitions * (i / touched)).ToArray();
        var expected = keys.OrderBy(k => k).Select(k => new Change(k, k, ~k)).ToArray();

        Bucket[] Build(int count) => input.GroupBy(p => p.Key % count).OrderBy(g => g.Key)
            .Select(g => new Bucket(g)).ToArray();
        Bucket[] Update(Bucket[] source)
        {
            var next = source.ToArray();
            foreach (int key in keys)
            {
                int slot = key % next.Length;
                next[slot] = next[slot].SetItem(key, ~key);
            }
            return next;
        }

        var flat = Measure("flat build", () => new[] { new Bucket(input) });
        var flatNext = Measure("flat update", () => Update(flat));
        var baseline = Measure("flat diff", () => Diff(flat, flatNext));
        Assert.Equal(expected, baseline.Changes);
        Assert.Equal(2 * size, baseline.Visits);

        var before = Measure("partition build", () => Build(partitions));
        var after = Measure("partition update", () => Update(before));
        var result = Measure("partition diff", () => Diff(before, after));
        Assert.Equal(expected, result.Changes);
        Assert.Equal(visits, result.Visits);
        Assert.Equal(touched, before.Zip(after, (a, b) => !ReferenceEquals(a, b)).Count(changed => changed));

        var rebuilt = Measure("rebuild", () => after.Select(b => new Bucket(b.ToArray())).ToArray());
        var again = Measure("rebuilt diff", () => Diff(before, rebuilt));
        Assert.Equal(expected, again.Changes);
        Assert.Equal(2 * size, again.Visits);
    }
}
