using Immutive.StructuralView;

namespace StockTree;

[GenerateStructureSchema("branch")]
internal sealed record Branch(Dictionary<string, Branch> Children, int Stock);

// 期待する論理位置を、検証対象の探索 API を使わずに組み立てる。
// Build the expected paths independently of the navigation API under test.
internal static class RecursiveMap
{
    private const int Limit = 10;
    private sealed record Entry(string Id, string? Parent, int Depth, StructureFieldKind Kind,
        bool IsKey = false, string Owner = "branch");

    internal static void Check()
    {
        foreach (var original in new[] { Branch.StructureSchema, StructureSchema.From<Branch>("branch") })
        foreach (bool extend in new[] { false, true })
        {
            var schema = extend ? original.Extend(original.GetRepeat<Branch>(nameof(Branch.Children)), "extra",
                b => b.Scalar<int>("Value", _ => throw new InvalidOperationException("探索中に在庫を取得しました。")))
                : original;
            if (!schema.IsRecursive) throw new InvalidOperationException("自己参照を見逃しました。");
            var expected = new List<Entry>();
            Visit(null, "auto:", 0);
            void Visit(string? parent, string prefix, int depth)
            {
                if (depth >= Limit) return;
                string map = prefix + "m:Children";
                expected.Add(new(map, parent, depth + 1, StructureFieldKind.Repeated));
                expected.Add(new(map + "/k", map, depth + 2, StructureFieldKind.Scalar, IsKey: true));
                expected.Add(new(map + "/e", map, depth + 2, StructureFieldKind.Group));
                Visit(map + "/e", map + "/e/", depth + 2);
                expected.Add(new(prefix + "m:Stock", parent, depth + 1, StructureFieldKind.Scalar));
                if (extend && depth == 2)
                    expected.Add(new("auto:m:Value", parent, 3, StructureFieldKind.Scalar, Owner: "extra"));
            }
            foreach (var start in expected.Prepend(new("", null, 0, StructureFieldKind.Group)))
            {
                string? id = start.Depth == 0 ? null : start.Id;
                StructureFieldInfo? item = null;
                if (id is not null)
                {
                    if (!schema.TryGetField(start.Owner, id, out item) || schema.GetParent(item)?.Id != start.Parent)
                        throw new InvalidOperationException($"親の位置が異なります。{id}");
                    var ancestors = new List<string>();
                    for (var p = start.Parent; p != null; p = expected.Single(e => e.Id == p).Parent)
                        ancestors.Add(p);
                    if (!schema.GetAncestors(item).Select(f => f.Id).SequenceEqual(ancestors))
                        throw new InvalidOperationException($"祖先の順序が異なります。{id}");
                }
                if (start.Depth < Limit)
                    Match(schema.GetFields(item), expected.Where(e => e.Parent == id));
                var below = expected.Skip(expected.IndexOf(start) + 1).TakeWhile(e => e.Depth > start.Depth);
                for (int limit = 0; limit <= Limit - start.Depth; limit++)
                    Match(schema.GetDescendants(item, limit), below.Where(e => e.Depth <= start.Depth + limit));
                if (start.Kind == StructureFieldKind.Scalar) Match(schema.GetDescendants(item), []);
                else
                {
                    try { _ = schema.GetDescendants(item); }
                    catch (InvalidOperationException) { continue; }
                    throw new InvalidOperationException("再帰する枝で深さの上限を省略できました。");
                }
            }
        }
    }

    private static void Match(IEnumerable<StructureFieldInfo> actual, IEnumerable<Entry> expected)
    {
        if (!actual.Select(f => (f.Id, f.SchemaId, f.Kind, f.IsMapKey))
            .SequenceEqual(expected.Select(e => (e.Id, e.Owner, e.Kind, e.IsKey))))
            throw new InvalidOperationException("辞書のキー・要素・追加項目の位置が異なります。");
    }
}
