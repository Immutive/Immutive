using Xunit;
using Bucket = Immutive.ValueCollections.ValueDictionary<int, int>;

namespace Immutive.ValueCollections.Tests;

// 実験専用。既存の辞書内部を推測せず、外側の固定分割で共有を明示する。
public class DictionaryDiffExperiment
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
}
