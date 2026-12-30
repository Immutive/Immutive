using System.Text;
using Immutive.StructuralView;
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

        var committed = new Revisions();
        var initial = committed.Current;
        var draft = initial.Edit();
        Draft WithLimit(int limit) => draft with { Pool = draft.Pool with { Capacity = limit } };
        foreach (bool ja in new[] { false, true })
        {
            var denied = Revisions.Save.Step(initial, (WithLimit(7), ja));
            Require(!denied.Accepted && ReferenceEquals(denied.State, initial), "Rejected draft keeps saved settings");
            Require(denied.Error == (ja ? "上限は 7 枠です。8 枠以上にしてください。" :
                "Capacity is 7. The queues need at least 8 slots."), "Keep the localized diagnostic");
        }
        var corrected = Revisions.Save.Step(initial, (WithLimit(8), true));
        Require(corrected.Accepted && corrected.State.Pool.Capacity == 8 && corrected.State.Pool.Allocated == 8,
            "Corrected draft fits exactly");
        Require(ReferenceEquals(committed.Current, initial) && committed.Revision == 0, "Preview does not commit");
        Require(committed.Apply(corrected.State) && committed.Revision == 1, "Publish once");
        committed.Move(-1);
        Require(ReferenceEquals(committed.Current, initial) && committed.CanRedo, "Undo publication");
        var unchanged = Revisions.Save.Step(initial, (draft, false));
        Require(unchanged.Accepted && !committed.Apply(unchanged.State) && committed.CanRedo, "No-op keeps redo");
        committed.Move(1);
        Require(committed.Current == corrected.State && committed.Revision == 3, "Redo publication");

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

        QueueReasons(Require);
        DuplicateQueueKeys(Require);
        await Reallocate(Require);
        await ParentChanges(Require);
        Console.WriteLine($"Passed {passed} document, history, diagnostic and commit checks.");
    }

    private static void DuplicateQueueKeys(Action<bool, string> require)
    {
        var table = StructurePath.Root.AppendMember("Queues");
        var unique = table.AppendKey(9).AppendMember("Slots");
        const string bad = """{"id":7,"name":"","slots":65}""";
        const string other = """{"id":7,"name":"B","slots":1}""";
        const string independent = """{"id":9,"name":"C","slots":0}""";
        foreach (var header in new[] { """{"version":1,"capacity":5""",
                                       """{"version":2,"pool":{"minimum":1,"capacity":5}""" })
        foreach (var pair in new[] { $"{bad},{other}", $"{other},{bad}" })
        {
            var json = header + ",\"queues\":[" + pair + "," + independent + "]}";
            require(Documents.Import(Encoding.UTF8.GetBytes(json), out var issues) is null &&
                issues.Count == 4 && issues.Count(i => i.Code == "QueueId") == 1 &&
                issues.Count(i => i.Code == "QueueName") == 1 &&
                issues.Count(i => i is { Code: "Slots", Value: 65 }) == 1 &&
                issues.Take(3).All(i => i.Paths.SequenceEqual([table])) &&
                issues[3] is { Code: "Slots", Value: 0 } && issues[3].Paths.SequenceEqual([unique]),
                "Ambiguous queue numbers retain the causes without targeting a cell");
        }

        var fixedKeys = new Draft(new(1, 5), [new(7, "B", 1), new(8, "", 65), new(9, "C", 0)]);
        var (rejected, errors) = Settings.Evaluate(fixedKeys);
        var row = table.AppendKey(8);
        require(rejected is null && errors is [{ Code: "QueueName" } name, { Code: "Slots" } slots, { Code: "Slots" }] &&
            name.Paths.SequenceEqual([row.AppendMember("Name")]) &&
            slots.Paths.SequenceEqual([row.AppendMember("Slots")]) && errors[2].Paths.SequenceEqual([unique]),
            "Fixing only the number restores both cell targets");
        require(Settings.Evaluate(new(new(1, 5), [new(7, "A", 6), new(7, "B", 1)])).Issues is
            [{ Code: "QueueCapacity" } over, { Code: "QueueId" }] && over.Paths.SequenceEqual([table]),
            "A queue above capacity also needs a unique key");
        require(Settings.Accept(fixedKeys with { Queues = [new(7, "A", 1), new(8, "A", 4)] }) != null,
            "Different queues can share a name");
    }

    private static void QueueReasons(Action<bool, string> require)
    {
        var draft = new Draft(new(2, 7), [new(41, "A", 5), new(7, "B", 3)]);
        var limit = StructurePath.Root.AppendMember("Pool").AppendMember("Capacity");
        var queues = StructurePath.Root.AppendMember("Queues");
        var slotsA = queues.AppendKey(41).AppendMember("Slots");
        var slotsB = queues.AppendKey(7).AppendMember("Slots");
        var empty = Draft.StructureSchema.BeginEdit(draft with { Queues = [] });
        require(DraftRules.Validate(empty.Fields, false).Single().Code == "Shape", "Empty table has no slot target");
        var (rejected, issues) = Settings.Evaluate(draft);
        require(rejected is null && issues is [{ Code: "Total", Value: 8, Capacity: 7 } issue] &&
            issue.Rule?.Members is ["Allocated", "Capacity"] && issue.Paths.SequenceEqual([limit, slotsA, slotsB]),
            "One rejection relates the capacity to both queue keys");
        require(Documents.Import(Documents.Serialize(draft.Pool, draft.Queues), out var imported) is null &&
            imported is [{ Code: "Total", Value: 8, Capacity: 7 }] && imported[0].Paths.SequenceEqual(issues[0].Paths),
            "Import reports the same cause without publishing settings");

        var edit = Draft.StructureSchema.BeginEdit(draft);
        edit.EnableHistory(10);
        edit.ValidateWith(f => DraftRules.Validate(f, false));
        var pool = edit.Fields.Pool;
        var a = edit.Fields.Queues.ByKey(41).Slots;
        var b = edit.Fields.Queues.ByKey(7).Slots;
        string[] targets = [pool.Capacity.Problem("").Target, a.Problem("").Target, b.Problem("").Target];
        bool Total() => edit.Problems.Count == 3 && edit.Problems.All(p => p.Code == "Total") &&
            edit.Problems.Select(p => p.Target).Order().SequenceEqual(targets.Order());
        require(Total(), "A single total issue has three editable targets");
        var rows = edit.Fields.Queues;
        rows.Move(7, 0);
        var view = edit.RowView(f => f.Queues);
        var slots = edit.FieldId(Draft.StructureFields.Queues.All().Slots);
        view.Sort(slots, true);
        require(view.Rows().Select(r => r.Key).SequenceEqual([41, 7]) && Total() &&
            view.Filter(slots, "<5") && view.Rows() is [{ Key: 7 }] && Total(),
            "Moving, sorting and filtering keep both contributors");
        require(view.Project(rows, m => new(m.Address == targets[2] ? EditMode.Hidden : EditMode.Editable),
            key => key != 41) is [{ Key: 7 }] && !view.CanQuery(slots) && Total(),
            "Changing access clears the query without retargeting the problem");
        view.Clear();
        require(edit.Undo() && Total() && edit.Redo() && Total(), "Move and replay keep diagnostic identity");
        pool.Capacity.Set(8);
        require(edit.Problems.Count == 0 && edit.Undo() && Total() && edit.Redo() && edit.Problems.Count == 0,
            "Only the capacity changes during repair, undo and redo");
        pool.Capacity.Set(7);
        pool.Minimum.Set(9);
        b.SetInput("oops", _ => (false, 0));
        require(edit.HasInvalidInput && edit.Problems is [{ Code: "Order" } order] &&
            order.Target == pool.Minimum.Problem("").Target, "Unknown total leaves the minimum violation");
        b.Set(3);
        pool.Minimum.Set(2);
        require(Total(), "Repair to the same typed value restores the total");
        pool.Minimum.SetInput("oops", _ => (false, 0));
        require(Total(), "A missing minimum leaves the independent total");
        pool.Minimum.Set(65);
        require(edit.Problems.Count(p => p.Code == "RangeAttribute") == 1 &&
            edit.Problems.Count(p => p.Code == "Total") == 3 && edit.Problems.Count == 4,
            "An invalid minimum suppresses only the order check");
        pool.Capacity.SetInput("oops", _ => (false, 0));
        require(edit.Problems is [{ Code: "RangeAttribute" } range] && range.Target == pool.Minimum.Problem("").Target,
            "A missing capacity suppresses the related checks but not the minimum range");
        pool.Minimum.Set(2);
        pool.Capacity.Set(7);
        edit.Fields.Queues.Remove(7);
        require(edit.Problems.Count == 0, "Removing a contributor clears the total");
        edit.Fields.Queues.Add(new(32, "B", 4));
        require(edit.Problems.Count == 3 && edit.Problems.All(p => p.Target != targets[2]) &&
            edit.Problems.Any(p => p.Target == edit.Fields.Queues.ByKey(32).Slots.Problem("").Target),
            "A new contributor has a fresh diagnostic address");

        var oldAddress = rows.ByKey(32).Slots.Problem("").Target;
        rows.Remove(32);
        rows.Add(new(32, "Replacement", 1));
        require(edit.Problems.Count == 0, "Reusing the key cannot inherit a removed row's issue");
        rows.ByKey(32).Slots.Set(4);
        var replacement = rows.ByKey(32).Slots.Problem("").Target;
        require(replacement != oldAddress && edit.Problems.Any(p => p.Target == replacement) &&
            edit.Problems.All(p => p.Target != oldAddress), "Bind only to the replacement row");

        var both = draft with { Pool = new(1, 65), Queues = [new(41, "A", 62), new(7, "B", 3)] };
        var (invalid, ranges) = Settings.Evaluate(both);
        require(invalid is null && ranges is [{ Code: "RangeAttribute", Value: 65 } capacity,
            { Code: "RangeAttribute", Value: 65 } allocated] && capacity.Rule?.Members is ["Capacity"] &&
            capacity.Paths.SequenceEqual([limit]) && allocated.Rule?.Members is ["Allocated"] &&
            allocated.Paths.SequenceEqual([slotsA, slotsB]), "Distinct paths for two range errors at 65");
        var single = Settings.Evaluate(draft with { Queues = [new(41, "A", 65), new(7, "B", 3)] });
        require(single.Value is null && single.Issues is [{ Code: "Slots", Value: 65 } bad] &&
            bad.Paths.SequenceEqual([slotsA]), "Single invalid row has no total");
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
                edit.Problems.Select(p => p.Target).SequenceEqual(
                    [limit.Problem("").Target, first.Problem("").Target, second.Problem("").Target]), "Keep the previous draft and diagnostics");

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
            (5, ""), (4, "MCAB"), (5, ""), (2, "MCABB"), (1, "MCABAB"), (0, "C"), (64, ""), (65, "C"), (5, "")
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
        Cells("MCABB");
        ja = true;
        edit.Refresh();
        require(edit.Problems.Any(p => p.Message.Contains("5 枠")) &&
            edit.Problems.Any(p => p.Message.Contains("上限の 2 枠")), "Translate current diagnostics");
        edit.Fields.Queues.Move(7, 0);
        Cells("MCABB");
        edit.Batch(f =>
        {
            f.Queues.ByKey(7).Slots.Set(2);
            f.Queues.ByKey(41).Slots.Set(3);
        });
        Cells("MCAAB");
        require(edit.Undo(), "Undo swap");
        Cells("MCABB");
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
        Cells("AB");
        edit.Fields.Pool.Capacity.SetInput("bad", _ => (false, 0));
        Cells("AB");
        edit.Fields.Pool.Capacity.Set(64);
        require(edit.Problems.All(p => p.Message.Contains("65 枠")), "Absolute total above 64");
        edit.Fields.Queues.ByKey(7).Slots.Set(62);
        Cells("");
        require(await edit.CommitAsync((d, _) => Task.FromResult(Settings.Accept(d) is null ? null : d)) &&
            Settings.Accept(edit.Original)?.Pool.Allocated == 64, "Save after correction");
    }
}
