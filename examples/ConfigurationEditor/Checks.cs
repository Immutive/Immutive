using System.Text;

namespace ConfigurationEditor;

internal static class Checks
{
    public static async Task Run()
    {
        int passed = 0;
        void Require(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException(description);
            passed++;
        }

        var book = new Revisions();
        var original = book.Current;
        const string old = """{"version":1,"capacity":5,"queues":[{"id":7,"name":"Jobs","slots":4}]}""";
        var migrated = Documents.Import(Encoding.UTF8.GetBytes(old))!;
        Require(migrated.Pool.Minimum == 1 && migrated.Pool.Capacity == 5 &&
            migrated.Queues.Single() == new QueueRule(7, "Jobs", 4), "Migration");
        var bytes = Documents.Export(migrated);
        Require(Documents.Import(bytes) == migrated && Encoding.UTF8.GetString(bytes).Contains("\"version\": 2"),
            "Canonical version and value equality");
        var largest = Settings.Accept(new(new(1, 64), [.. Enumerable.Range(1, 32)
            .Select(i => new QueueRule(int.MaxValue - i, new string('界', 40), 2))]))!;
        Require(Documents.Import(Documents.Export(largest)) == largest, "Maximum-size export fits import limit");

        foreach (var invalid in new[]
        {
            "null", "[]", "{}", "{", old + "{}", old.Replace(":1,", ":3,"),
            old.Replace(":1,", ":2,"), old.Replace(":1,", ":1,\"version\":1,"),
            old.Replace("\"id\":7", "\"id\":7,\"id\":8"), old.Replace("\"name\":", "\"extra\":"),
            old.Replace("\"Jobs\"", "null"), old.Replace("Jobs", "\\uD800"),
            old.Replace(":4}", ":6}"), old.Replace(":4}", ":0}"), old.Replace(":4}", ":2147483648}"),
            old.Replace("[{", "[null,{"), old.Replace("[{", "[{\"id\":7,\"name\":\"Other\",\"slots\":1},{"),
            old.PadRight(Documents.Limit + 1)
        })
            Require(Documents.Import(Encoding.UTF8.GetBytes(invalid)) is null, "Invalid JSON accepted");

        long revision = book.Revision;
        book.Move(-1);
        Require(book.Revision == revision, "No history movement");
        Require(book.Apply(migrated) && book.PlanRuns == 2 && book.DispatchOrder.SequenceEqual([7, 7, 7, 7]),
            "Recalculate the dispatch order");
        book.Move(-1);
        Require(ReferenceEquals(original, book.Current) && book.Revision == revision + 2, "Detect ABA during import");
        revision = book.Revision;
        Require(!book.Apply(Documents.Import(Documents.Export(original))!) && book.CanRedo && book.PlanRuns == 3,
            "No-op preserves redo");
        Require(book.Revision == revision, "Equal import keeps revision");
        var renamed = Settings.Accept(original.Edit() with
        {
            Queues = [original.Queues[0] with { Name = "同期" }, original.Queues[1]]
        })!;
        Require(book.Apply(renamed) && !book.CanRedo && book.PlanRuns == 3, "Rename preserves the plan only");
        for (int i = 0; i < 25; i++) book.Apply(i % 2 == 0 ? original : renamed);
        for (int i = 0; i < 20; i++)
        {
            Require(book.CanUndo, "Last 20 changes available");
            book.Move(-1);
        }
        Require(!book.CanUndo && book.PlanRuns == 3, "History capacity");

        var edit = Draft.StructureSchema.BeginEdit(original.Edit());
        edit.EnableHistory(10);
        int attempts = 0;
        Task<Draft?> Save(Draft draft, CancellationToken token)
        {
            attempts++;
            return Task.FromResult(Settings.Accept(draft) is null ? null : draft);
        }

        edit.Fields.Pool.Capacity.Set(5);
        Require(!await edit.CommitAsync(Save) && edit.HasChanges && edit.Original.Pool.Capacity == 10, "Rejected commit");
        edit.Batch(f =>
        {
            f.Queues.ByKey(1).Slots.Set(3);
            f.Queues.ByKey(2).Slots.Set(1);
        });
        Require(edit.Undo() && edit.Fields.Queues.ByKey(1).Slots.Value == 5 && edit.Redo(), "Atomic change");
        Require(!await edit.CommitAsync((_, _) => Task.FromResult<Draft?>(null)) &&
            edit.HasChanges && edit.Original.Pool.Capacity == 10, "Failed write retains draft");
        Require(await edit.CommitAsync(Save) && attempts == 2 && !edit.HasChanges &&
            Settings.Accept(edit.Original)?.Pool.Allocated == 4 && original.Pool.Allocated == 8, "Retry");
        Console.WriteLine($"Passed {passed} document, history and commit checks.");
    }
}
