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
        // Snapshots from v0.2.0 omit the effective comparison ID for children.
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
        CheckReflected();
        CheckReference();
        CheckTwoBackEdges();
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

    private sealed record Fork(string Code, Fork? A, Fork? B);

    private static StructureSchema<Fork> Forks(StructureFieldContract contract)
    {
        StructureDeclaration<Fork> fork = null!;
        fork = new("fork", b =>
        {
            b.Scalar(nameof(Fork.Code), x => x.Code,
                comparer: contract == Fold ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal,
                contract: contract);
            b.GroupReference(nameof(Fork.A), x => x.A!, fork);
            b.GroupReference(nameof(Fork.B), x => x.B!, fork);
        });
        return fork.Schema;
    }

    private static void CheckTwoBackEdges()
    {
        var fold = Forks(Fold);
        var exact = Forks(Exact);
        var first = fold
            .WithComparer(fold.GetField<string>("Code"), StringComparer.Ordinal, "exact")
            .WithComparer(fold.GetField<string>("A", "Code"), StringComparer.Ordinal, "exact")
            .WithComparer(fold.GetField<string>("B", "Code"), StringComparer.Ordinal, "exact")
            .WithComparer(fold.GetField<string>("B", "A", "Code"), StringComparer.Ordinal, "exact");
        var second = exact
            .WithComparer(exact.GetField<string>("A", "A", "Code"), StringComparer.OrdinalIgnoreCase, "fold")
            .WithComparer(exact.GetField<string>("A", "B", "Code"), StringComparer.OrdinalIgnoreCase, "fold");
        // 片側ずつ見た代表経路が一致しても、左右で同じ宣言に戻る位置は異なる。
        // Matching representative paths can still return to the shared declaration at different points.
        static Fork Input(string value) => new("", null, new("", null, new(value, null, null)));
        if (first.Compare(Input("a"), Input("A")).HasChanges ||
            second.Compare(Input("a"), Input("A")).Changes.Single().Path is not
                [{ MemberId: "B" }, { MemberId: "B" }, { MemberId: "Code" }])
            throw new InvalidOperationException("二つの再帰経路の規則を取り違えました。");
        static Fork Other(string value) => new("", new("", new("", new(value, null, null), null), null), null);
        if (first.Compare(Other("a"), Other("A")).HasChanges ||
            second.Compare(Other("a"), Other("A")).Changes.Single().Path is not
                [{ MemberId: "A" }, { MemberId: "A" }, { MemberId: "A" }, { MemberId: "Code" }])
            throw new InvalidOperationException("別の再帰経路で有効な比較器を取り違えました。");
        var left = Save(first);
        var right = Save(second);
        foreach (var (before, after, oldId, newId) in new[]
            { (left, right, "fold", "exact"), (right, left, "exact", "fold") })
        {
            var changes = before.Compare(after);
            if (!changes.Select(c => c.FieldId).Order(StringComparer.Ordinal).SequenceEqual(
                    ["auto:m:A/m:A/m:A/m:Code", "auto:m:B/m:B/m:Code"]) ||
                changes.Any(c => c.Kind != StructureDefinitionChangeKind.Modified ||
                    c.Before?.ComparisonId != oldId || c.After?.ComparisonId != newId))
                throw new InvalidOperationException("二つの再帰経路で有効な契約の違いを記録できません。");
        }
    }

    private sealed record SharedLinks(Link Left, Link Right);

    private static void CheckReflected()
    {
        var link = StructureSchema.From<Link>("link",
            r => r.For<Link>().Member(x => x.Name).Equality(StringComparer.OrdinalIgnoreCase, "fold"));
        var shared = StructureSchema.Define<SharedLinks>("links", b =>
        {
            b.Group(nameof(SharedLinks.Left), x => x.Left, link);
            b.Group(nameof(SharedLinks.Right), x => x.Right, link);
        });
        var name = shared.GetField<string>("Left", "Next", "Name");
        var revised = shared.WithComparer(name, StringComparer.Ordinal, "exact")
            .WithContract(name, new(meaningId: "part"));
        var unnamed = shared.WithComparer(name, StringComparer.Ordinal);
        var fold = new StructureFieldContract(comparisonId: "fold");
        var exact = new StructureFieldContract(comparisonId: "exact", meaningId: "part");
        CheckDifference(Save(shared), Save(revised), name.Id, fold, exact);
        CheckDifference(Save(shared), Save(unnamed), name.Id, fold, null);

        static SharedLinks Input(string text)
        {
            var item = new Link(text, new(text, new(text, null)));
            return new(item, item);
        }
        var fields = revised.GetDescendants(maxDepth: 4).Where(f => f.MemberId == "Name").ToArray();
        if (fields.Length != 6 || fields.Any(f => f.Contract != (f.Id == name.Id ? exact : fold)) ||
            revised.Compare(Input("a"), Input("A")).Changes.Single().Path is not
                [{ MemberId: "Left" }, { MemberId: "Next" }, { MemberId: "Name" }])
            throw new InvalidOperationException("比較 ID の上書きが別の配置または再帰先に波及しました。");
    }

    private static StructureDeclaration<Link> Links(StructureFieldContract? contract)
    {
        StructureDeclaration<Link> link = null!;
        link = new("links", b =>
        {
            b.Scalar(nameof(Link.Name), x => x.Name, comparer: StringComparer.OrdinalIgnoreCase, contract: contract);
            b.GroupReference(nameof(Link.Next), x => x.Next!, link);
        });
        return link;
    }

    private static void CheckReference()
    {
        var original = Links(Fold).Schema;
        var child = original.GetField<string>(nameof(Link.Next), nameof(Link.Name));
        var revised = original.WithComparer(child, StringComparer.Ordinal, "exact");
        var grandchild = original.GetField<string>("Next", "Next", "Name");
        var unchanged = original.WithComparer(grandchild, StringComparer.OrdinalIgnoreCase, "fold");
        var before = new Link("a", new("a", new("a", null)));
        var after = new Link("A", new("A", new("A", null)));
        if (Save(original).Compare(Save(unchanged)).Count != 0 ||
            revised.Compare(before, after).Changes.Single().Path is not [{ MemberId: "Next" }, { MemberId: "Name" }] ||
            child.Info.Contract != Fold || revised.GetField<string>("Next", "Name").Info.Contract != Exact ||
            revised.GetField<string>("Next", "Next", "Name").Info.Contract != Fold)
            throw new InvalidOperationException("グループの再帰先で宣言の契約が失われました。");

        // 親と孫の規則は両側とも fold。子の上書きで孫が別の変更にならないこと。
        // Both sides use fold at the root and grandchild. The child's override should produce only one change.
        CheckDifference(Save(original), Save(revised), child.Info.Id, Fold, Exact);
        CheckDifference(Save(revised), Save(original), child.Info.Id, Exact, Fold);
        CheckPlacements(original, [["Next", "Name"], ["Next", "Next", "Name"],
            ["Next", "Next", "Next", "Next", "Next", "Name"]]);
        CheckPlacements(original.ExtendAll<Link>("labels", b => b.Scalar("Length", x => x.Name.Length,
            contract: new(meaningId: "length"))), [["Next", "Name"], ["Next", "Next", "Name"]]);

        var shared = Links(Fold);
        var pair = StructureSchema.Define<SharedLinks>("shared", b =>
        {
            b.GroupReference(nameof(SharedLinks.Left), x => x.Left, shared);
            b.GroupReference(nameof(SharedLinks.Right), x => x.Right, shared);
        });
        CheckPlacements(pair, [["Left", "Name"], ["Right", "Name"], ["Right", "Next", "Name"]]);
        CheckUnspecified();
    }

    private static void CheckDifference(StructureDefinitionSnapshot before, StructureDefinitionSnapshot after,
        string id, StructureFieldContract? expectedOld, StructureFieldContract? expectedNew)
    {
        var changes = before.Compare(after);
        if (changes is not [{ Kind: StructureDefinitionChangeKind.Modified } change] ||
            change.FieldId != id || change.Before is null || change.After is null ||
            Contract(change.Before) != expectedOld || Contract(change.After) != expectedNew)
            throw new InvalidOperationException($"契約の変更が {id} だけになりません。{string.Join(", ", changes.Select(d => d.FieldId))}");

        static StructureFieldContract? Contract(StructureDefinitionField field) =>
            field is { UnitId: null, CalculationId: null, ComparisonId: null, MeaningId: null }
                ? null : new(field.UnitId, field.CalculationId, field.ComparisonId, field.MeaningId);
    }

    private static void CheckPlacements<T>(StructureSchema<T> schema, string[][] paths)
    {
        // 毎回一か所だけ比較器を変え、ほかの上書きの有無にかかわらず両方向の変更を照合。
        // Vary one comparer at a time and check both directions under every combination of other overrides.
        var fields = paths.Select(p => schema.GetField<string>(p)).ToArray();
        var snapshots = new StructureDefinitionSnapshot[1 << fields.Length];
        for (int mask = 0; mask < snapshots.Length; mask++)
        {
            var configured = schema;
            for (int i = 0; i < fields.Length; i++)
                if ((mask & (1 << i)) != 0)
                    configured = configured.WithComparer(fields[i], StringComparer.Ordinal, "exact");
            snapshots[mask] = Save(configured);
        }
        for (int mask = 0; mask < snapshots.Length; mask++)
        for (int i = 0; i < fields.Length; i++)
        {
            if ((mask & (1 << i)) != 0) continue;
            var before = snapshots[mask];
            var after = snapshots[mask | (1 << i)];
            CheckDifference(before, after, fields[i].Info.Id, Fold, Exact);
            CheckDifference(after, before, fields[i].Info.Id, Exact, Fold);
        }
    }

    private static void CheckUnspecified()
    {
        foreach (var declared in new[] { Fold, new StructureFieldContract(comparisonId: "fold"),
            new StructureFieldContract("text", "label/v1") })
        {
            var given = Links(declared).Schema;
            var first = given.GetField<string>("Next", "Name");
            var second = given.GetField<string>("Next", "Next", "Name");
            var annotated = given.WithContract(first, new());
            if (annotated.GetField<string>("Next", "Name").Info.Contract != new StructureFieldContract(comparisonId: declared.ComparisonId))
                throw new InvalidOperationException("空の契約を指定しても比較 ID だけは維持します。");
            var cleared = annotated.WithComparer(first, StringComparer.OrdinalIgnoreCase);
            var clearedAgain = cleared.WithComparer(second, StringComparer.OrdinalIgnoreCase).WithContract(second, new());
            CheckDifference(Save(given), Save(cleared), first.Info.Id, declared, null);
            CheckDifference(Save(cleared), Save(given), first.Info.Id, null, declared);
            CheckDifference(Save(cleared), Save(clearedAgain), second.Info.Id, declared, null);
            var none = Links(null).Schema;
            var child = none.WithContract(none.GetField<string>("Next", "Name"), declared);
            var both = child.WithContract(none.GetField<string>("Next", "Next", "Name"), declared);
            CheckDifference(Save(child), Save(both), second.Info.Id, null, declared);
            CheckDifference(Save(both), Save(child), second.Info.Id, declared, null);
        }
    }
}
