using System.ComponentModel.DataAnnotations;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

[GenerateStructureSchema("catalog-tree"), GenerateStructureEdits]
internal sealed record CatalogTree(IReadOnlyList<Region> Regions);
internal sealed record Region([property: StructureSchemaKey] int Id, IReadOnlyList<Branch> Branches);
internal sealed record Branch([property: StructureSchemaKey] int Id, IReadOnlyList<Aisle> Aisles);
internal sealed record Aisle([property: StructureSchemaKey] int Id, IReadOnlyList<Shelf> Shelves);
internal sealed record Shelf([property: StructureSchemaKey] int Id, IReadOnlyList<Stock> Items);
internal sealed record Stock([property: StructureSchemaKey] int Id, [property: Range(1, 99)] int Count);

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

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    internal static async Task Check()
    {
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
        Require(!await edit.CommitAsync((_, _) => throw new Exception("Invalid candidate saved")),
            "Deep validation blocks commit");

        var view = edit.RowView(f => f.Regions.ByKey(1).Branches.ByKey(2).Aisles.ByKey(3).Shelves.ByKey(4).Items);
        view.Sort(count.Id, false);
        Require(view.Project(items)!.Select(x => x.Key).SequenceEqual([5, 6]), "Sorted child table");
        parents.Remove(1);
        Require(edit.Problems.Count == 0 && view.Project(sibling) == null && view.Project(parents) == null,
            "A removed parent does not break projection of other tables");
        try { count.Set(3); throw new Exception("Detached write succeeded"); }
        catch (InvalidOperationException) { }
        Require(edit.Undo(), "Restore parent");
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
        edit.ObserveExternal(new CatalogTree([original.Regions[1]]));
        Require(edit.ReloadExternal() && view.Project(edit.Fields.Regions) == null,
            "A reloaded snapshot need not contain the parent key");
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
        var regions = transfer.Fields.Regions;
        EditField<int> Item(int id) =>
            regions.ByKey(id).Branches.ByKey(2).Aisles.ByKey(3).Shelves.ByKey(4).Items.ByKey(5).Count;
        var left = Item(1);
        var right = Item(7);
        transfer.ValidateWith(_ => left.Value + right.Value > 20
            ? [left.Problem("Capacity"), right.Problem("Capacity")] : []);
        var range = new EditRange(new[] { new[] { left, right }.Select(field => field.Bind(
            () => new(EditMode.Editable), value => value.ToString(),
            text => (int.TryParse(text, out var value), value))) });
        left.Set(11);
        Require(transfer.Problems.Select(p => p.Target).ToHashSet().SetEquals(
            [left.Problem("").Target, right.Problem("").Target]), "Both endpoints of a capacity violation");
        transfer.Revert();
        Require(transfer.Paste(range, "11	10") == PasteResult.Invalid && !transfer.HasChanges &&
            transfer.Paste(range, "11	9") == PasteResult.Applied && transfer.Problems.Count == 0 &&
            left.Value == 11 && right.Value == 9 && transfer.Undo() && !transfer.HasChanges &&
            transfer.Redo() && left.Value == 11 && right.Value == 9, "Atomic transfer and one history step");
    }
}
