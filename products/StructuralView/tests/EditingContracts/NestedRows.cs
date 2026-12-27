using System.ComponentModel.DataAnnotations;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

[GenerateStructureSchema("catalog-tree"), GenerateStructureEdits]
internal sealed record CatalogTree(IReadOnlyList<Region> Regions, int Capacity = 20);
internal sealed record Region([property: StructureSchemaKey] int Id, IReadOnlyList<Branch> Branches);
internal sealed record Branch([property: StructureSchemaKey] int Id, IReadOnlyList<Aisle> Aisles);
internal sealed record Aisle([property: StructureSchemaKey] int Id, IReadOnlyList<Shelf> Shelves);
internal sealed record Shelf([property: StructureSchemaKey] int Id, IReadOnlyList<Stock> Items);
internal sealed record Stock([property: StructureSchemaKey] int Id, [property: Range(1, 99)] int Count);

[GenerateStructureSchema("recursive-stock"), GenerateStructureEdits]
internal sealed record StockTree([property: StructureSchemaKey] int Id, int Amount, IReadOnlyList<StockTree> Children);

internal static class NestedRows
{
    // Count source reads rather than timing a traversal on a shared CI runner.
    private sealed class Counted<T>(T[] rows, Action read) : IReadOnlyList<T>
    {
        public int Count { get { read(); return rows.Length; } }
        public T this[int index] => rows[index];
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)rows).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class VariableRow(EditScope<StockTree> scope) : IEditFields
    {
        private int AmountSlot => scope.Original.Id + 10;
        internal EditField<int> Amount => scope.Field(AmountSlot, "Amount", scope.Original.Amount);
        internal EditRows<int, StockTree, VariableRow> Children => scope.Rows(2, "Children", scope.Original.Children,
            static row => row.Id, static child => new VariableRow(child), static child => child.Original);

        public void Visit(IEditVisitor visitor)
        {
            if (scope.Describe(visitor, 2, "Children") is { } table)
                visitor.Table(table, Children, false);
            if (scope.Describe(visitor, AmountSlot, "Amount") is not { } amount) return;
            if (scope.Original.Id == 4) visitor.Display(amount, () => scope.Original.Amount);
            else visitor.Field(amount, Amount, false);
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    internal static async Task Check()
    {
        var tree = new StockTree(1, 3, [new(2, 4, [])]);
        var child = EditTargets.Rows(StructurePath.Root.AppendMember("Children"), [2], "Amount");
        var complete = StockTree.StructureSchema.BeginEdit(tree);
        Require(child.Problems(complete.Fields, "Sum", "check").Single().Target ==
            complete.Fields.Children.ByKey(2).Amount.Problem("").Target, "Resolve a recursive child");
        var reduced = StockTree.StructureSchema.Without(StockTree.StructureFields.Amount).BeginEdit(tree);
        Require(child.Problems(reduced.Fields, "Sum", "secret") is [{ Target: "?", Message: "" }],
            "An excluded scalar must stay excluded down a recursive edge");

        var schema = StockTree.StructureSchema;
        var mixed = new EditSession<StockTree, VariableRow>(schema, schema,
            new StockTree(1, 3, [new(2, 4, []), new(3, 5, []), new(4, 6, [])]),
            static scope => new VariableRow(scope), static scope => scope.Original);
        var children = StructurePath.Root.AppendMember("Children");
        var editable = EditTargets.Rows(children, [2, 3], "Amount").Problems(mixed.Fields, "Sum", "check");
        Require(editable.Select(problem => problem.Target).SequenceEqual(
            [mixed.Fields.Children.ByKey(2).Amount.Problem("").Target, mixed.Fields.Children.ByKey(3).Amount.Problem("").Target]),
            "Each hand-written row can bind the same member to a different slot");
        Require(EditTargets.Rows(children, [2, 4], "Amount").Problems(mixed.Fields, "Sum", "secret")
            is [{ Target: "?", Message: "" }], "A later hand-written row can expose the member as display-only");

        int reads = 0;
        Counted<T> Rows<T>(params T[] rows) => new(rows, () => reads++);
        var stock = Rows(new Stock(5, 10), new Stock(6, 12));
        var shelves = Rows(new Shelf(4, stock));
        var aisles = Rows(new Aisle(3, shelves));
        var branches = Rows(new Branch(2, aisles));
        var original = new CatalogTree(Rows(new Region(1, branches), new Region(7, branches)));
        var edit = CatalogTree.StructureSchema.BeginEdit(original);
        edit.EnableHistory(10);
        var parents = edit.Fields.Regions;
        var items = parents.ByKey(1).Branches.ByKey(2).Aisles.ByKey(3).Shelves.ByKey(4).Items;
        var sibling = parents.ByKey(7).Branches.ByKey(2).Aisles.ByKey(3).Shelves.ByKey(4).Items;
        var count = items.ByKey(5).Count;
        var table = StructurePath.Root.AppendMember("Regions").AppendKey(1)
            .AppendMember("Branches").AppendKey(2).AppendMember("Aisles").AppendKey(3)
            .AppendMember("Shelves").AppendKey(4).AppendMember("Items");
        var limit = StructurePath.Root.AppendMember("Capacity");
        int[] keys = [6, 5];
        var targets = EditTargets.Rows(table, keys, "Count", limit);
        keys[0] = 5;
        Require(targets.Count == 3 && targets.SequenceEqual([limit, table.AppendKey(6).AppendMember("Count"),
            table.AppendKey(5).AppendMember("Count")]), "Snapshot keys and preserve the declared order");
        var first = items.ByKey(6).Count.Problem("total").Target;
        void VerifyTargets()
        {
            var errors = targets.Problems(edit.Fields, "Capacity", "total", warning: true);
            Require(errors.Count == 3 && errors.All(e => e.Code == "Capacity" && e.Warning && e.Message == "total") &&
                errors.Select(e => e.Target).SequenceEqual([edit.Fields.Capacity.Problem("").Target, first,
                    count.Problem("").Target]) && errors.All(e => e.Target != sibling.ByKey(5).Count.Problem("").Target),
                "Same child keys in a different parent cannot receive this aggregate");
            Require(EditTargets.At(targets[2]).Problems(edit.Fields, "Single", "item").Single().Target == errors[2].Target,
                "Same cell through its full path");
        }
        VerifyTargets();
        void Restricted(EditTargets locations)
        {
            var result = locations.Problems(edit.Fields, "Private", "secret");
            Require(result is [{ Target: "?", Code: "Private", Message: "" }],
                "An unresolved diagnostic must not reveal text or guess another cell");
        }
        Restricted(EditTargets.Rows(StructurePath.Root, [42], "Capacity"));
        Restricted(EditTargets.Rows(table, [6L], "Count"));
        Restricted(EditTargets.Rows(table, [5, 404], "Count", limit));
        Restricted(EditTargets.Rows(table, [6], "Id")); // The key is display-only.
        Restricted(EditTargets.Rows(table, [6], "Capacity"));
        Restricted(EditTargets.At(table.AppendIndex(0).AppendMember("Count")));
        Restricted(EditTargets.At(table.AppendKey(5, EqualityComparer<int>.Default, "other").AppendMember("Count")));
        reads = 0;
        Require(count.Value == 10 && reads <= 5, $"Five row guards read {reads} source counts");
        Console.WriteLine($"Five nested rows: {reads} source counts for one attached scalar read");
        Require(edit.Validation!.IsValid, "Original catalog");
        count.Set(0);
        var target = count.Problem("invalid").Target;
        var path = "$/Regions/1/Branches/2/Aisles/3/Shelves/4/Items/5/Count";
        void Invalid()
        {
            Require(edit.Validation!.Issues.Single().Targets.Single() == path &&
                edit.Problems.Single().Target == target && sibling.ByKey(5).Count.Value == 10,
                "Only one placement of a shared branch is invalid");
        }
        Invalid();
        edit.Batch(_ => { parents.Move(1, 1); items.Move(5, 1); });
        Invalid();
        VerifyTargets();
        Require(!await edit.CommitAsync((_, _) => throw new Exception("Invalid candidate saved")),
            "Deep validation blocks commit");

        var view = edit.RowView(f => f.Regions.ByKey(1).Branches.ByKey(2).Aisles.ByKey(3).Shelves.ByKey(4).Items);
        view.Sort(count.Id, false);
        Require(view.Project(items)!.Select(x => x.Key).SequenceEqual([5, 6]), "Sorted child table");
        parents.Remove(1);
        Restricted(targets);
        Require(edit.Problems.Count == 0 && view.Project(sibling) == null && view.Project(parents) == null,
            "A removed parent does not break projection of other tables");
        try { count.Set(3); throw new Exception("Detached write succeeded"); }
        catch (InvalidOperationException) { }
        Require(edit.Undo(), "Restore parent");
        VerifyTargets();
        Invalid();
        Require(view.Project(items)!.Select(x => x.Key).SequenceEqual([5, 6]), "Restored child table");
        Require(edit.Redo() && edit.Problems.Count == 0 && edit.Undo(), "History tracks the parent");
        var limited = view.Project(items, m => new(m.Address == target ? EditMode.Hidden : EditMode.ReadOnly));
        Require(limited!.Select(x => x.Key).SequenceEqual([6, 5]) && !view.CanQuery(count.Id) &&
            view.SortPriority(count.Id) == 0, "Restored rows must recheck column permissions");
        count.Set(11);
        Require(edit.Problems.Count == 0 && edit.TryBuild(out var result, out _) &&
            result.Regions[1].Branches[0].Aisles[0].Shelves[0].Items[1].Count == 11 &&
            ReferenceEquals(result.Regions[0], original.Regions[1]) && stock[0].Count == 10,
            "Update the moved row and preserve its sibling");
        items.Add(new Stock(9, 3));
        string CurrentTarget() => EditTargets.Rows(table, [9], "Count")
            .Problems(edit.Fields, "Total", "total").Single().Target;
        var removed = CurrentTarget();
        items.Remove(9);
        items.Add(new Stock(9, 3));
        Require(removed != CurrentTarget() && CurrentTarget() == items.ByKey(9).Count.Problem("").Target,
            "Revalidation must use the new row identity for a reused key");
        var expired = edit.Fields;
        edit.ObserveExternal(new CatalogTree([original.Regions[1]]));
        Require(edit.ReloadExternal() && view.Project(edit.Fields.Regions) == null,
            "A reloaded snapshot need not contain the parent key");
        try { targets.Problems(expired, "Total", "total"); throw new Exception("Expired diagnostic succeeded"); }
        catch (InvalidOperationException) { }
        try { _ = count.Value; throw new Exception("Expired read succeeded"); }
        catch (InvalidOperationException) { }
        var missingInHost = edit.RowView(f => f.Regions.ByKey(7).Branches.ByKey(2).Aisles.ByKey(3)
            .Shelves.ByKey(4).Items, filter: _ => throw new KeyNotFoundException("Host"));
        try
        {
            missingInHost.Project(edit.Fields.Regions.ByKey(7).Branches.ByKey(2).Aisles.ByKey(3).Shelves.ByKey(4).Items);
            throw new Exception("Host query failure was ignored");
        }
        catch (KeyNotFoundException e) when (e.Message == "Host") { }

        // Two branches may share the same original objects. The application
        // constrains their combined stock without binding to display indexes.
        var transfer = CatalogTree.StructureSchema.BeginEdit(original);
        transfer.EnableHistory(5);
        EditField<int> Item(int id) =>
            transfer.Fields.Regions.ByKey(id).Branches.ByKey(2).Aisles.ByKey(3).Shelves.ByKey(4).Items.ByKey(5).Count;
        var left = Item(1);
        var right = Item(7);
        transfer.ValidateWith(f => Item(1).Value + Item(7).Value > f.Capacity.Value
            ? [Item(1).Problem("Capacity"), Item(7).Problem("Capacity")] : []);
        static EditCell Bind(EditField<int> field) => field.Bind(
            () => new(EditMode.Editable), value => value.ToString(),
            text => (int.TryParse(text, out var value), value));
        var range = new EditRange([[Bind(left), Bind(right)]]);
        left.Set(11);
        Require(transfer.Problems.Select(p => p.Target).ToHashSet().SetEquals(
            [left.Problem("").Target, right.Problem("").Target]), "Both endpoints of a capacity violation");
        transfer.Revert();
        Require(transfer.Paste(range, "11	10") == PasteResult.Invalid && !transfer.HasChanges &&
            transfer.Paste(range, "11	9") == PasteResult.Applied && transfer.Problems.Count == 0 &&
            left.Value == 11 && right.Value == 9 && transfer.Undo() && !transfer.HasChanges &&
            transfer.Redo() && left.Value == 11 && right.Value == 9, "Atomic transfer and one history step");

        // A new parent limit and two line edits form one operation. The last
        // write makes the candidate valid. Undo and redo must move all three.
        var all = new EditRange([[Bind(left), Bind(right), Bind(transfer.Fields.Capacity)]]);
        Require(transfer.Paste(all, "12\t10\t21") == PasteResult.Invalid &&
            left.Value == 11 && right.Value == 9 && transfer.Fields.Capacity.Value == 20,
            "A rejected paste restores the previous transfer and limit");
        transfer.Batch(f =>
        {
            left.Set(12);
            right.Set(10);
            f.Capacity.Set(22);
        });
        Require(transfer.Problems.Count == 0 && transfer.Undo() && transfer.Fields.Capacity.Value == 20 &&
            left.Value == 11 && right.Value == 9 && transfer.Redo() && transfer.Fields.Capacity.Value == 22 &&
            left.Value == 12 && right.Value == 10, "Adjust the limit and both branches together");
        await CheckExternalApproval(original, transfer);
    }

    private static async Task CheckExternalApproval<F>(CatalogTree original, EditSession<CatalogTree, F> edit)
    {
        static int Quantity(CatalogTree tree, int region) =>
            tree.Regions[region].Branches[0].Aisles[0].Shelves[0].Items[0].Count;
        static bool Updated(CatalogTree tree) => tree.Capacity == 22 && Quantity(tree, 0) == 12 && Quantity(tree, 1) == 10;
        int calls = 0;
        Task<CatalogTree?> Save(CatalogTree tree, CancellationToken token)
        {
            Require(Updated(tree), "Save only the complete transfer");
            calls++;
            return Task.FromResult<CatalogTree?>(calls == 1 ? null : tree);
        }
        bool refresh = false;
        edit.Changed += (_, _) =>
        {
            if (!edit.IsSaving || !refresh) return;
            refresh = false;
            edit.Refresh(); // External availability changed before the write.
        };
        foreach (bool warn in new[] { false, true })
        {
            edit.ValidateWithAsync((tree, _) => Updated(tree)
                ? Task.FromResult<IReadOnlyList<EditProblem>>(warn ? [new("", "Low stock", true)] : [])
                : throw new Exception("Checked an intermediate candidate"));
            await edit.ValidateAsync();
            refresh = true;
            bool saved = warn ? await edit.CommitConfirmedAsync(Save) : await edit.CommitAsync(Save);
            Require(!saved && calls == 0 && edit.AsyncState == EditCheckState.Required &&
                ReferenceEquals(edit.Original, original) && edit.CanUndo && !edit.IsSaving &&
                edit.TryBuild(out var pending, out _) && Updated(pending),
                "Refresh during save notification invalidates approval for the entire transfer");
        }
        await edit.ValidateAsync();
        Require(!await edit.CommitConfirmedAsync(Save) && calls == 1 && edit.CanUndo &&
            ReferenceEquals(edit.Original, original), "Storage rejection keeps the transfer");
        Require(await edit.CommitConfirmedAsync(Save) && calls == 2 && !edit.CanUndo && !edit.HasChanges &&
            Updated(edit.Original) && original.Capacity == 20 && Quantity(original, 0) == 10 &&
            Quantity(original, 1) == 10, "Retry saves both branches and the parent together");
    }
}
