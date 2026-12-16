using Immutive.StructuralView;

internal static class RecursiveContracts
{
    private sealed record Item(int Id, string Name, Item[] Children);
    private sealed record Pair(Item Left, Item Right);
    private sealed record Link(string Name, Link? Next);

    private static readonly StructureFieldContract Fold = new("text", "label/v1", "fold", "label");
    private static readonly StructureFieldContract Exact = new("text", "label/v1", "exact", "label");

    private static StructureSchema<Item> Build(bool exact)
        => StructureSchema.Define<Item>("item", b =>
        {
            b.Scalar(nameof(Item.Name), x => x.Name,
                comparer: exact ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase,
                contract: exact ? Exact : Fold);
            b.RepeatSelf(nameof(Item.Children), x => x.Children, x => x.Id);
        });

    private static StructureDefinitionSnapshot Save<T>(StructureSchema<T> schema)
        => StructureDefinitionSnapshot.FromJson(schema.ExportStructure(t => t.Name).ToJson());

    internal static void Check()
    {
        var shared = Build(false);
        var name = shared.GetField<string>(nameof(Item.Name));
        var root = shared.WithComparer(name, StringComparer.Ordinal, "exact");
        var all = Build(true);
        var previous = Save(root);
        var current = Save(all);
        const string childName = "auto:m:Children/e/m:Name";
        // v0.2.0 で保存した定義には、子で有効な比較 ID が含まれない。
        static string Fixture(string name) =>
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", $"item-{name}.json")).TrimEnd();
        var legacy = StructureDefinitionSnapshot.FromJson(Fixture("definition"));
        if (legacy.Compare(previous) is not [{ Kind: StructureDefinitionChangeKind.Modified, FieldId: childName,
            Before.ComparisonId: null, After.ComparisonId: "fold" }] ||
            root.RestoreSelection(Fixture("selection")).SaveSelection() != Fixture("selection"))
            throw new InvalidOperationException("保存した定義の規則の不足と選択の復元を区別できません。");
        if (previous.Compare(current) is not [{ Kind: StructureDefinitionChangeKind.Modified,
            Before: { ComparisonId: "fold", MeaningId: "label", UnitId: "text", CalculationId: "label/v1" },
            After.ComparisonId: "exact" } change] || change.FieldId != childName ||
            current.Compare(previous) is not [{ Before.ComparisonId: "exact", After.ComparisonId: "fold" }])
            throw new InvalidOperationException("子孫に有効な比較規則の変更を一度だけ記録できません。");
        var same = Build(false);
        if (previous.Compare(Save(same.WithComparer(same.GetField<string>(nameof(Item.Name)),
            StringComparer.Ordinal, "exact"))).Count != 0 ||
            Save(shared).Compare(Save(shared.WithComparer(name, StringComparer.OrdinalIgnoreCase, "fold"))).Count != 0)
            throw new InvalidOperationException("同じ規則が別の契約になりました。");

        var children = shared.GetRepeat<Item>(nameof(Item.Children));
        var child = children.All();
        var grandchild = child.Repeat(children).All();
        var saved = root.Select(child.Get(name), grandchild.Get(name)).SaveSelection();
        var first = new Item(1, "a", [new(2, "a", [new(3, "a", [])])]);
        var second = new Item(1, "A", [new(2, "A", [new(3, "A", [])])]);
        foreach (var (schema, expectedRoot, expectedChild) in new[]
        {
            (shared, Fold, Fold), (root, Exact, Fold), (all, Exact, Exact),
            (root.ExtendAll<Item>("names", b => b.Scalar("Length", x => x.Name.Length,
                contract: new(meaningId: "length"))), Exact, Fold),
            (shared.ExtendRoot(b => b.Scalar("RootId", x => x.Id))
                .WithComparer(name, StringComparer.Ordinal, "exact"), Exact, Fold)
        })
        {
            var fields = schema.GetDescendants(maxDepth: 5).Where(f => f.MemberId == "Name")
                .OrderBy(f => f.Id.Length).ToArray();
            if (fields.Length != 3 || fields[0].Contract != expectedRoot || fields[1].Contract != expectedChild ||
                fields[2].Contract != expectedChild || !schema.TryGetField("item", childName, out var info) ||
                info.Contract != expectedChild || schema.GetField<string>(nameof(Item.Name)).Info.Contract != expectedRoot)
                throw new InvalidOperationException("親子の配置ごとに有効な契約を取得できません。");

            StructureSelection<Item> Select(StructureFieldInfo field) => schema.GetSelection(field,
                schema.GetAncestors(field).Reverse().Where(f => f.Kind == StructureFieldKind.Repeated)
                    .Select(StructureElementSelector.All).ToArray());
            var selected = schema.Select(Select(fields[1]), Select(fields[2]));
            var restored = schema.RestoreSelection(saved);
            int childChanges = expectedChild == Exact ? 2 : 0;
            if (selected.SaveSelection() != saved || restored.Compare(first, second).Changes.Count() != childChanges ||
                schema.Compare(first, second).Changes.Count() != childChanges + (expectedRoot == Exact ? 1 : 0) ||
                Save(schema).Compare(Save(schema)).Count != 0)
                throw new InvalidOperationException("選択を復元した親子に別の比較規則を適用しました。");
        }
        CheckSharedBranches(shared);
        CheckReference();
    }

    private static void CheckSharedBranches(StructureSchema<Item> item)
    {
        var pair = StructureSchema.Define<Pair>("pair", b =>
        {
            b.Group(nameof(Pair.Left), x => x.Left, item);
            b.Group(nameof(Pair.Right), x => x.Right, item);
        });
        var left = pair.GetField<string>(nameof(Pair.Left), nameof(Item.Name));
        var revised = pair.WithComparer(left, StringComparer.Ordinal, "exact");
        var fields = revised.GetDescendants(maxDepth: 6).Where(f => f.MemberId == "Name").ToArray();
        if (fields.Length != 6 || fields.Any(f => f.Contract != (f.Id == left.Info.Id ? Exact : Fold)) ||
            Save(pair).Compare(Save(revised)) is not [{ FieldId: "auto:m:Left/m:Name",
                Before.ComparisonId: "fold", After.ComparisonId: "exact" }])
            throw new InvalidOperationException("共有した別の枝や再帰先に親の上書きが伝わりました。");
    }

    private static void CheckReference()
    {
        StructureDeclaration<Link> link = null!;
        link = new("links", b =>
        {
            b.Scalar(nameof(Link.Name), x => x.Name, comparer: StringComparer.OrdinalIgnoreCase, contract: Fold);
            b.GroupReference(nameof(Link.Next), x => x.Next!, link);
        });
        var original = link.Schema;
        var child = original.GetField<string>(nameof(Link.Next), nameof(Link.Name));
        var revised = original.WithComparer(child, StringComparer.Ordinal, "exact");
        var grandchild = original.GetField<string>("Next", "Next", "Name");
        var unchanged = original.WithComparer(grandchild, StringComparer.OrdinalIgnoreCase, "fold");
        var before = new Link("a", new("a", new("a", null)));
        var after = new Link("A", new("A", new("A", null)));
        if (Save(original).Compare(Save(unchanged)).Count != 0 ||
            revised.Compare(before, after).Changes.Single().Path is not [{ MemberId: "Next" }, { MemberId: "Name" }] ||
            child.Info.Contract != Fold || revised.GetField<string>("Next", "Name").Info.Contract != Exact ||
            revised.GetField<string>("Next", "Next", "Name").Info.Contract != Fold ||
            !Save(original).Compare(Save(revised)).Any(d => d is { FieldId: "auto:m:Next/m:Name",
                Before.ComparisonId: "fold", After.ComparisonId: "exact" }))
            throw new InvalidOperationException("グループの再帰先で宣言の契約が失われました。");
    }
}
