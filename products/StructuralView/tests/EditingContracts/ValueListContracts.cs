using System.Collections.Immutable;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

[GenerateStructureSchema("values"), GenerateStructureEdits]
internal sealed record ValueDraft(ImmutableArray<int> Scores, IReadOnlyList<string?> Notes,
    ImmutableArray<ValueParent> Parents)
{
    [StructureRule(nameof(Scores))]
    private static bool NonNegative(ImmutableArray<int> scores) => scores.All(x => x >= 0);
}

internal sealed record ValueParent([property: StructureSchemaKey] int Id, IReadOnlyList<int?> Amounts);

internal static class ValueListContracts
{
    private static void Require(bool ok, string name)
    {
        if (!ok) throw new Exception("Value list: " + name);
    }

    private static void Reject<E>(Action action) where E : Exception
    {
        try { action(); }
        catch (E) { return; }
        throw new Exception("Expected " + typeof(E).Name);
    }

    internal static async Task Run()
    {
        var original = new ValueDraft([5, 5], [null, "x"], [new(7, [null, 4]), new(9, [4])]);
        var schema = ValueDraft.StructureSchema;
        var edit = schema.BeginEdit(original);
        edit.EnableHistory(16);
        var scores = edit.Fields.Scores;
        var second = scores.ByIndex(1);
        var address = second.Problem("test").Target;
        Require(second.Id == edit.FieldId(ValueDraft.StructureFields.Scores.All()), "element ID");
        Reject<ArgumentOutOfRangeException>(() => scores.ByIndex(-1));
        Reject<ArgumentOutOfRangeException>(() => scores.RemoveAt(2));
        Reject<ArgumentOutOfRangeException>(() => scores.Move(0, 2));
        Require(!edit.HasChanges, "range checks before writes");

        second.Set(6);
        Require(edit.TryBuild(out var changed, out _) && changed.Scores is [5, 6] &&
            ReferenceEquals(changed.Notes, original.Notes) && changed.Parents == original.Parents &&
            original.Scores is [5, 5] &&
            schema.Select(ValueDraft.StructureFields.Scores.ByIndex(1)).Compare(original, changed).Changes.Count() == 1,
            "only second duplicate changed");
        var positions = scores.Rows.Keys();
        scores.Move(1, 0);
        var moved = scores.Rows.Keys();
        Require(positions.SequenceEqual([0, 1]) && moved.SequenceEqual([1, 0]) &&
            scores.ByIndex(0).Problem("test").Target == address &&
            scores.ByIndex(0).Value == 6 && scores.ByIndex(1).Value == 5, "identity after move");
        var visitor = new InspectEditor();
        ((IEditFields)edit.Fields).Visit(visitor);
        Require(visitor.Editable.Where(f => f.Id == second.Id).Select(f => f.Address)
            .SequenceEqual([address, scores.ByIndex(1).Problem("test").Target]), "row order and visitor bindings");
        scores.RemoveAt(0);
        Require(moved.SequenceEqual([1, 0]) && scores.Count == 1, "order snapshot");
        Reject<InvalidOperationException>(() => second.Set(10));
        Require(edit.Undo() && second.Value == 6 && edit.Redo(), "undo/redo deletion");
        scores.RevertAll();
        Require(!edit.HasChanges && second.Value == 5, "collection revert");

        scores.Add(5);
        var added = scores.ByIndex(2);
        var addedId = scores.Rows.Keys()[2];
        Require(edit.Undo(), "undo addition");
        scores.Add(5);
        Reject<InvalidOperationException>(() => added.Set(7));
        Require(addedId < 0 && scores.Rows.Keys()[2] < addedId && !edit.CanRedo, "branching history");
        scores.RemoveAt(2);
        Require(!edit.HasChanges, "removing an addition clears its delta");

        EditField<int>? rolledBack = null;
        Reject<InvalidOperationException>(() => edit.Batch(f =>
        {
            f.Scores.Add(5);
            rolledBack = f.Scores.ByIndex(2);
            f.Scores.Move(2, 0);
            throw new InvalidOperationException();
        }));
        Require(!edit.HasChanges && scores.Count == 2 && rolledBack != null, "atomic rollback");
        scores.Add(5);
        Reject<InvalidOperationException>(() => rolledBack!.Set(7));
        scores.RevertAll();

        // Capture duplicate slots in display order, then move the second one.
        // Permission changes, paste and undo all refer to the captured targets.
        var mode = EditMode.ReadOnly;
        EditCell Cell(int index) => scores.ByIndex(index).Bind(
            () => new EditAccess(index == 0 ? EditMode.Editable : mode), x => x.ToString(),
            text => (int.TryParse(text, out var n), n));
        var range = new EditRange([[Cell(0)], [Cell(1)]]);
        Require(edit.Paste(range, "7\n8") == PasteResult.Denied && !edit.HasChanges, "read-only slot");
        mode = EditMode.Hidden;
        Require(range.Copy() == null, "hidden slot");
        mode = EditMode.Editable;
        scores.Move(1, 0);
        Require(edit.Paste(range, "7\n-1") == PasteResult.Invalid && range.Copy() == "5\r\n5",
            "invalid list rolls back the entire paste");
        Require(edit.Paste(range, "7\n8") == PasteResult.Applied && range.Copy() == "7\r\n8" &&
            scores.ByIndex(0).Value == 8 && scores.ByIndex(1).Value == 7 &&
            edit.Undo() && range.Copy() == "5\r\n5", "paste follows moves as a single undo");
        scores.RemoveAt(0);
        scores.Add(5);
        Require(edit.Paste(range, "7\n8") == PasteResult.Stale && range.Copy() == null, "stale range");
        scores.RevertAll();

        second.SetInput("bad", _ => (false, 0));
        Require(edit.HasInvalidInput && !edit.TryBuild(out _, out _), "unconverted text");
        second.Set(-1);
        Require(!await edit.CommitAsync((_, _) => throw new Exception("invalid list reached storage")) &&
            edit.Validation!.Issues.Single().Targets.SequenceEqual(["$/Scores"]), "model validation");
        second.Set(6);
        edit.Fields.Notes.ByIndex(0).Set("x");
        edit.Fields.Notes.ByIndex(1).Set(null);
        var nested = edit.Fields.Parents.ByKey(7).Amounts.ByIndex(0);
        nested.Set(3);
        edit.Fields.Parents.Move(7, 1);
        Require(await edit.CommitAsync((model, _) => Task.FromResult<ValueDraft?>(model)) &&
            edit.Original.Scores is [5, 6] && edit.Original.Notes is ["x", null] &&
            edit.Original.Parents[1].Amounts is [3, 4] && original.Parents[0].Amounts is [null, 4],
            "nullable and nested values survive commit");
        Reject<InvalidOperationException>(() => second.Set(8));
        Reject<InvalidOperationException>(() => nested.Set(8));

        var empty = schema.BeginEdit(new([], [], []));
        empty.Fields.Notes.Add(null);
        empty.Fields.Notes.Add("x");
        empty.Fields.Notes.ByIndex(0).Set("x");
        Require(empty.TryBuild(out var appended, out _) && appended.Notes is ["x", "x"],
            "new nullable rows in an empty list");
        empty.Fields.Notes.RemoveAt(0);
        empty.Fields.Notes.RemoveAt(0);
        Require(!empty.HasChanges, "remove all additions");

        // A null key cannot turn object rows into positional rows or change the element type.
        var manual = new EditSession<ValueDraft, EditScope<ValueDraft>>(schema, schema, original,
            source => source, source => source.Original);
        Reject<ArgumentException>(() => manual.Fields.Rows<int, ValueParent, ValueParent>(
            2, "Parents", original.Parents, null, s => s.Original, s => s.Original));
        Reject<ArgumentException>(() => manual.Fields.Rows<string, int, int>(
            0, "Scores", original.Scores, null, s => s.Original, s => s.Original));
        Reject<ArgumentException>(() => manual.Fields.Rows<int, decimal, decimal>(
            0, "Scores", [1m], null, s => s.Original, s => s.Original));
        // Positional rows have no key field. A declared key requires both its slot and member ID.
        Reject<ArgumentException>(() => manual.Fields.Rows<int, int, int>(
            0, "Scores", original.Scores, null, s => s.Original, s => s.Original, (0, "Id")));
        foreach (var invalid in new[] { (-1, "Id"), (0, " ") })
            Reject<ArgumentException>(() => manual.Fields.Rows<int, ValueParent, ValueParent>(
                2, "Parents", original.Parents, p => p.Id, s => s.Original, s => s.Original, invalid));
        Console.WriteLine("Value lists: duplicate positions, moves, validation, nested values and stale bindings passed.");
    }
}
