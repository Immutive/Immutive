using Immutive.StructuralView;
using Kind = Immutive.StructuralView.StructureChangeKind;

namespace PriceChanges;

[GenerateStructureSchema("prices")]
internal sealed record Prices(Item[] Items);
internal sealed record Item([property: StructureSchemaKey] int Id, int Price);

internal static class SparseKeys
{
    private static readonly int[][] Samples =
    [
        [], [0], [-1, 0, 1], [-1, 0, 2], [2, 0, -1], [int.MinValue, int.MinValue + 1],
        [int.MaxValue - 1, int.MaxValue], [int.MaxValue, int.MinValue], [int.MinValue, int.MaxValue],
        [int.MinValue, int.MinValue + 1, int.MaxValue],
        [1, 4, 7, 10], [1, 4, 6, 10], [1, 6, 4, 10], [10, 7, 4, 1]
    ];

    internal static void Check()
    {
        var item = StructureSchema.Define<Item>("item", b =>
        {
            b.Scalar("Id", x => x.Id);
            b.Scalar("Price", x => x.Price);
        });
        var manual = StructureSchema.Define<Prices>("prices", b => b.Repeat("Items", x => x.Items, i => i.Id, item));
        foreach (var full in new[] { Prices.StructureSchema, manual, StructureSchema.From<Prices>("prices") })
        {
            var items = full.GetRepeat<Item>("Items");
            var price = items.Element.GetField<int>("Price");
            foreach (int key in Samples.SelectMany(x => x).Distinct())
            {
                var saved = full.Select(items.ByKey(key).Get(price)).SaveSelection();
                var chosen = full.RestoreSelection(saved);
                foreach (var values in Samples)
                {
                    var result = chosen.Read(Build(values)).Values.Single();
                    if (values.Contains(key)
                        ? result.Status != StructureValueStatus.Present || !Equals(key, result.Path[^2].Key) || result.Value is not 42
                        : result.Status != StructureValueStatus.Missing)
                        throw new InvalidOperationException($"キー {key} の復元後の取得結果が不正です。");
                }
            }
            foreach (var schema in new[] { full, full.Select(items.All().Get(price)) })
            foreach (var before in Samples)
            foreach (var after in Samples)
                Verify(schema, before, after);
        }
    }

    private static Prices Build(int[] keys) => new(keys.Select(i => new Item(i, 42)).ToArray());

    private static void Verify(StructureSchema<Prices> schema, int[] before, int[] after)
    {
        // 位置順で削除と追加を数える。残存キーの相対順は入力の部分列から直接求める。
        // Count additions and removals by position. Derive the relative order of surviving keys from the input subsequences.
        var expected = before.Except(after).Select(k => (Kind.Removed, k, Array.IndexOf(before, k)))
            .Concat(after.Except(before).Select(k => (Kind.Added, k, Array.IndexOf(after, k)))).ToList();
        var oldOrder = before.Intersect(after).ToArray();
        var newOrder = after.Intersect(before).ToArray();
        if (!oldOrder.SequenceEqual(newOrder)) expected.Add((Kind.Reordered, 0, -1));
        var left = Build(before);
        var right = Build(after);
        foreach (var result in new[] { schema.Compare(left, right), schema.CompareTrees(schema.Read(left), schema.Read(right)) })
        {
            var changes = result.Changes.ToArray();
            var actual = changes.Select(c => (c.Kind, (int)(c.Path[^1].Key ?? 0), c.BeforeIndex ?? c.AfterIndex ?? -1));
            if (!expected.SequenceEqual(actual))
                throw new InvalidOperationException($"変更の順序または位置が不正です。{string.Join(",", before)} → {string.Join(",", after)}");
            foreach (var change in changes.Where(c => c.Kind == Kind.Reordered))
                if (!oldOrder.SequenceEqual(change.BeforeOrder.Cast<int>()) || !newOrder.SequenceEqual(change.AfterOrder.Cast<int>()))
                    throw new InvalidOperationException("残存するキーの順序が不正です。");
        }
    }
}
