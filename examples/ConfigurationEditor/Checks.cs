using System.Text;
using Immutive.StructuralView.Editing;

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

        await Reallocate(Require);
        await ParentChanges(Require);
        Console.WriteLine($"Passed {passed} document, history, diagnostic and commit checks.");
    }

    private static async Task Reallocate(Action<bool, string> require)
    {
        var book = new Revisions();
        var original = book.Current;
        var edit = Draft.StructureSchema.BeginEdit(original.Edit());
        edit.EnableHistory(10);
        int attempts = 0;
        Task<Draft?> Save(Draft draft, CancellationToken token)
        {
            attempts++;
            if (Settings.Accept(draft) is not { } accepted) return Task.FromResult<Draft?>(null);
            if (attempts == 2) return Task.FromResult<Draft?>(null); // Simulate one failed write.
            book.Apply(accepted);
            return Task.FromResult<Draft?>(draft);
        }

        edit.Fields.Pool.Capacity.Set(5);
        require(!await edit.CommitAsync(Save) && attempts == 1 && edit.HasChanges && book.Revision == 0,
            "Publication rejects eight slots at a capacity of five");
        edit.ValidateWith(f => DraftRules.Validate(f, false));
        var limit = edit.Fields.Pool.Capacity;
        var first = edit.Fields.Queues.ByKey(1).Slots;
        var second = edit.Fields.Queues.ByKey(2).Slots;
        static EditCell Bind(EditField<int> field) => field.Bind(() => new(EditMode.Editable),
            value => value.ToString(), text => (int.TryParse(text, out int n), n));
        var range = new EditRange([[Bind(limit), Bind(first), Bind(second)]]);
        foreach (var text in new[] { "4\t3\t?", "4\t3\t2" })
            require(edit.Paste(range, text) == PasteResult.Invalid && !edit.HasInvalidInput &&
                (limit.Value, first.Value, second.Value) == (5, 5, 3) &&
                edit.Problems.Single().Target == limit.Problem("").Target, "Keep the previous draft and diagnostics");

        // After the first two cells, 3 + 3 still exceeds 4. The last cell restores validity.
        require(edit.Paste(range, "4\t3\t1") == PasteResult.Applied && edit.Problems.Count == 0 &&
            edit.Undo() && (limit.Value, first.Value, second.Value) == (5, 5, 3) &&
            edit.Redo() && (limit.Value, first.Value, second.Value) == (4, 3, 1), "One undo for all three fields");
        require(!await edit.CommitAsync(Save) && attempts == 2 &&
            edit.HasChanges && edit.Original.Pool.Capacity == 10 && book.Revision == 0 && book.PlanRuns == 1,
            "Failed write retains the draft without dispatching it");
        require(await edit.CommitAsync(Save) && attempts == 3 && !edit.HasChanges && !edit.CanUndo &&
            book.Revision == 1 && book.PlanRuns == 2 && book.DispatchOrder.SequenceEqual([1, 1, 1, 2]) &&
            book.Current.Pool is { Capacity: 4, Allocated: 4 } && original.Pool.Allocated == 8 &&
            Documents.Import(Documents.Export(book.Current)) == Settings.Accept(edit.Original),
            "Retry publishes one complete revision shared by the editor, dispatch plan and JSON");
    }

    private static async Task ParentChanges(Action<bool, string> require)
    {
        // Explicit expectations. Vary only the parent, retaining non-consecutive queue IDs.
        var original = new Draft(new(5, 6), [new(41, "A", 2), new(7, "B", 3)]);
        var edit = Draft.StructureSchema.BeginEdit(original);
        edit.EnableHistory(20);
        bool ja = false;
        edit.ValidateWith(f => DraftRules.Validate(f, ja));

        void Cells(string expected)
        {
            var f = edit.Fields;
            string[] targets = [f.Pool.Minimum.Problem("").Target, f.Pool.Capacity.Problem("").Target,
                f.Queues.ByKey(41).Slots.Problem("").Target, f.Queues.ByKey(7).Slots.Problem("").Target];
            var actual = edit.Problems.Select(p => "MCAB"[Array.IndexOf(targets, p.Target)]);
            require(actual.Order().SequenceEqual(expected.Order()), "Expected errors only on " + expected);
        }

        Cells("");
        foreach (var (limit, errors) in new[]
        {
            (5, ""), (4, "MC"), (5, ""), (2, "MCB"), (1, "MCAB"), (0, "C"), (64, ""), (65, "C"), (5, "")
        })
        {
            edit.Fields.Pool.Capacity.Set(limit);
            Cells(errors);
            var draft = original with { Pool = new(5, limit) };
            // Compare both publication paths even if the editor blocks the save callback.
            bool valid = errors.Length == 0;
            require((Settings.Accept(draft) is not null) == valid &&
                (PlainSettings.Accept(draft) is not null) == valid, $"Publication at {limit}");
            var attempt = Draft.StructureSchema.BeginEdit(original);
            attempt.ValidateWith(f => DraftRules.Validate(f, false));
            attempt.Fields.Pool.Capacity.Set(limit);
            int calls = 0;
            bool saved = await attempt.CommitAsync((candidate, _) =>
            {
                calls++;
                return Task.FromResult(Settings.Accept(candidate) is null ? null : candidate);
            });
            require(saved == valid && calls == (valid ? 1 : 0) && attempt.HasChanges != valid &&
                attempt.Original.Pool.Capacity == (valid ? limit : 6) &&
                attempt.Original.Queues.SequenceEqual(original.Queues), $"Save at {limit}");
        }

        edit.Fields.Pool.Capacity.Set(2);
        Cells("MCB");
        ja = true;
        edit.Refresh();
        require(edit.Problems.Any(p => p.Message.Contains("5 枠")) &&
            edit.Problems.Any(p => p.Message.Contains("上限の 2 枠")), "Translate current diagnostics");
        edit.Fields.Queues.Move(7, 0);
        Cells("MCB");
        edit.Batch(f =>
        {
            f.Queues.ByKey(7).Slots.Set(2);
            f.Queues.ByKey(41).Slots.Set(3);
        });
        Cells("MCA");
        require(edit.Undo(), "Undo swap");
        Cells("MCB");
        edit.Fields.Pool.Capacity.SetInput("bad", _ => (false, 0));
        Cells("");
        require(edit.HasInvalidInput && !await edit.CommitAsync((_, _) => throw new InvalidOperationException()),
            "Conversion failure blocks save without stale errors");
        edit.Fields.Pool.Capacity.Set(2);
        edit.Fields.Queues.ByKey(7).Slots.SetInput("?", _ => (false, 0));
        Cells("M");
        edit.Fields.Queues.ByKey(7).Slots.Set(65);
        Cells("MB");
        edit.Fields.Queues.ByKey(7).Slots.Set(62);
        edit.Fields.Pool.Capacity.Set(64);
        Cells("");
        edit.Fields.Queues.ByKey(7).Slots.Set(63);
        Cells("C");
        require(edit.Problems.Single().Message.Contains("65 枠"), "Absolute total above 64");
        edit.Fields.Queues.ByKey(7).Slots.Set(62);
        Cells("");
        require(await edit.CommitAsync((d, _) => Task.FromResult(Settings.Accept(d) is null ? null : d)) &&
            Settings.Accept(edit.Original)?.Pool.Allocated == 64, "Save after correction");
    }
}
