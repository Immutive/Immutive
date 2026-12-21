using Xunit;

namespace Immutive.StructuralView.Checks;

// The verified Dafny programs supply independent vectors in the formal job.
// Local dotnet test still checks the public API against a finite reference.
public sealed class OracleChecks
{
    private static IEnumerable<int[]> Words(int[] keys)
    {
        yield return [];
        foreach (var k in keys)
        foreach (var tail in Words(keys.Where(x => x != k).ToArray()))
            yield return [k, .. tail];
    }

    private static Dictionary<string, string> Reference(string table, Dictionary<string, string> expected)
    {
        if (Environment.GetEnvironmentVariable("SV_ORACLE_DIR") is not { } directory) return expected;
        var actual = File.ReadLines(Path.Combine(directory, table + ".txt"))
            .Select(line => line.Split('|'))
            .ToDictionary(fields => string.Join('|', fields[1..^1]), fields => fields[^1]);
        Assert.Equal(expected.Count, actual.Count);
        foreach (var (key, value) in expected) Assert.Equal(value, actual[key]);
        return actual;
    }

    [Fact]
    public void ReorderedComparesOnlySurvivingKeys()
    {
        var words = Words([0, 1, 2, 3]).ToArray();
        Assert.Equal(65, words.Length);
        var oracle = Reference("order", words.ToDictionary(word => string.Concat(word),
            word => word.SequenceEqual(word.Order()) ? "false" : "true"));
        var before = Order.Create([0, 1, 2, 3, 8]);
        foreach (var source in Order.Schemas())
        {
            var lines = source.GetRepeat<Line>("Lines");
            var selected = source.Select(lines.All().Get(lines.Element.GetField<int>("Price")));
            foreach (var schema in new[] { source, selected })
            foreach (var word in words)
            {
                var after = Order.Create([9, .. word], 10);
                foreach (var result in new[] { schema.Compare(before, after), schema.CompareTrees(schema.Read(before), schema.Read(after)) })
                {
                    var moves = result.Changes.Where(c => c.Kind == StructureChangeKind.Reordered);
                    if (oracle[string.Concat(word)] == "false") Assert.Empty(moves);
                    else
                    {
                        var move = Assert.Single(moves);
                        Assert.Equal(word.Order(), move.BeforeOrder.Cast<int>());
                        Assert.Equal(word, move.AfterOrder.Cast<int>());
                    }
                }
            }
        }
    }

    [Fact]
    public void EveryKeyIsRemovedMatchedAddedOrAbsent()
    {
        var words = Words([0, 1, 2]).ToArray();
        var pairs = (from b in words from a in words select (b, a)).ToArray();
        Assert.Equal(256, pairs.Length);
        var oracle = Reference("match", pairs.ToDictionary(p => string.Concat(p.b) + "|" + string.Concat(p.a),
            p => string.Concat(Enumerable.Range(0, 3).Select(k =>
                p.b.Contains(k) ? p.a.Contains(k) ? 2 : 1 : p.a.Contains(k) ? 3 : 0))));
        foreach (var schema in Order.Schemas())
        foreach (var (before, after) in pairs)
        {
            // Every surviving price changes, so one event per present key must be observable.
            var result = schema.Compare(Order.Create(before, 10), Order.Create(after, 20));
            var changes = result.Changes.Where(c => c.Kind != StructureChangeKind.Reordered).ToArray();
            var actual = new Dictionary<int, int>();
            foreach (var change in changes)
            {
                var key = Assert.IsType<int>(change.Path[1].Key);
                switch (change.Kind)
                {
                    case StructureChangeKind.Removed:
                        Assert.Equal(Array.IndexOf(before, key), change.BeforeIndex);
                        actual.Add(key, 1);
                        break;
                    case StructureChangeKind.Modified:
                        Assert.Equal(10 + key, change.Before!.Value);
                        Assert.Equal(20 + key, change.After!.Value);
                        actual.Add(key, 2);
                        break;
                    case StructureChangeKind.Added:
                        Assert.Equal(Array.IndexOf(after, key), change.AfterIndex);
                        actual.Add(key, 3);
                        break;
                    default: throw new InvalidOperationException();
                }
            }
            Assert.Equal(before.Except(after).Concat(after), actual.Keys);
            Assert.Equal(oracle[string.Concat(before) + "|" + string.Concat(after)],
                string.Concat(Enumerable.Range(0, 3).Select(k => actual.GetValueOrDefault(k))));
            foreach (var pair in result.ForDisplay(new() { DifferencesOnly = false }).EnumeratePairs())
            {
                var node = pair.Before ?? pair.After!;
                if (node.Depth != 2) continue;
                var id = Assert.IsType<int>(node.GetSourcePath()[1].Key);
                Assert.Equal(Array.IndexOf(before, id), pair.Before?.SourceIndex ?? -1);
                Assert.Equal(Array.IndexOf(after, id), pair.After?.SourceIndex ?? -1);
            }
        }
    }

    [Fact]
    public void ReorderVisibilityUnderAsymmetricFilters()
    {
        var lengths = new[] { 3, 4 };
        var expected = lengths.SelectMany(n => Words(Enumerable.Range(0, n).ToArray()).Select(w => (n, w)))
            .ToDictionary(p => p.n + "|" + string.Concat(p.w),
                p => p.w.SequenceEqual(p.w.Order()) ? "0" : p.w.Length == p.n ? "2" : "1");
        Assert.Equal(81, expected.Count);
        var oracle = Reference("vis", expected);
        foreach (int n in lengths)
        {
            var original = Enumerable.Range(0, n).ToArray();
            var styles = Enumerable.Range(0, 1 << n).Select(mask => Order.Visible(n, mask)).ToArray();
            foreach (var after in Words(original).Where(w => w.Length == n && !original.SequenceEqual(w)))
            {
                var result = Order.StructureSchema.Compare(Order.Create(original), Order.Create(after));
                Assert.Equal(StructureChangeKind.Reordered, Assert.Single(result.Changes).Kind);
                for (int l = 0; l < styles.Length; l++)
                for (int r = 0; r < styles.Length; r++)
                {
                    var view = result.ForDisplay(styles[l], styles[r]);
                    var key = n + "|" + string.Concat(after.Where(k => (l & r & 1 << k) != 0));
                    var visibility = oracle[key] switch
                    {
                        "0" => StructureChangeVisibility.Hidden,
                        "1" => StructureChangeVisibility.PartiallyVisible,
                        "2" => StructureChangeVisibility.Visible,
                        _ => throw new InvalidOperationException()
                    };
                    Assert.Equal(visibility, Assert.Single(view.Changes).Visibility);
                }
            }
        }
    }
}
