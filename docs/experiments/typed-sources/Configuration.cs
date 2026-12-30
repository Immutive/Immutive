using ConfigurationEditor;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

namespace Trial;

internal static class Cases
{
    internal static void Run()
    {
        var original = new Draft(new(1, 64), [new(41, "A", 33), new(7, "B", 32)]);
        var edit = Draft.StructureSchema.BeginEdit(original);
        var pool = edit.Fields.Pool;
        var rows = edit.Fields.Queues;
        static string Target(EditField<int> field) => field.Problem("").Target;
        IEnumerable<EditField<int>> Slots(IEnumerable<int> keys) => keys.Select(k => rows.ByKey(k).Slots);

        Bound<Budget> Check(IEnumerable<int> keys) =>
            Bind.Budget(Minimum: Source.Read(pool.Minimum), Capacity: Source.Read(pool.Capacity),
                        Allocated: Source.Sum(Slots(keys)));

        // Compare all aggregate diagnoses before the UI hides redundant relative-limit messages.
        Bound<Budget> Full(params string[] codes)
        {
            if (!edit.TryBuild(out var draft, out var error)) throw new Exception("Draft missing", error);
            var (settings, issues) = Settings.Evaluate(draft);
            var result = Check(rows.Keys());
            if (result.Missing.Count != 0 || result.Value != settings?.Pool ||
                !result.Failures.Select(v => v.Code).SequenceEqual(codes) ||
                !issues.Select(i => i.Code).SequenceEqual(codes))
                throw new Exception("Unexpected parent decision");
            for (int i = 0; i < result.Failures.Count; i++)
            {
                var rule = result.Failures[i];
                var issue = issues[i];
                var fields = result.Sources(i);
                // Both limits affect ordering, but the app offers to correct the minimum only.
                if (rule.Code == "Order") fields = fields.Take(1);
                var expected = issue.Paths.Problems(edit.Fields, issue.Code, "").Select(p => p.Target);
                if (issue.Rule is null || !rule.Members.SequenceEqual(issue.Rule.Members) ||
                    !fields.Select(Target).Order().SequenceEqual(expected.Order()))
                    throw new Exception("Wrong queue identity or parent target");
            }
            return result;
        }

        // Time complete numeric inputs only. Observe the same model or all contributing addresses.
        static int Read(EditField<int> field) => field.TryGetInputValue(out int n)
            ? n : throw new InvalidOperationException("Timing requires complete inputs");

        int Hand()
        {
            int sum = 0;
            var keys = rows.Keys();
            foreach (var key in keys) sum = checked(sum + Read(rows.ByKey(key).Slots));
            if (Budget.TryCreate(Read(pool.Minimum), Read(pool.Capacity), sum, out var value, out var failures))
                return value.Allocated;
            int size = 0;
            foreach (var failure in failures)
                foreach (var member in failure.Members)
                    if (member == nameof(Budget.Allocated))
                    {
                        foreach (var key in keys) size += Target(rows.ByKey(key).Slots).Length;
                    }
                    else size += Target(member == nameof(Budget.Minimum) ? pool.Minimum : pool.Capacity).Length;
            return size;
        }

        // Retain typed fields once to avoid a second key lookup on the rejection path.
        int Remember()
        {
            var fields = Slots(rows.Keys()).ToArray();
            int sum = 0;
            foreach (var f in fields) sum = checked(sum + Read(f));
            if (Budget.TryCreate(Read(pool.Minimum), Read(pool.Capacity), sum, out var value, out var failures))
                return value.Allocated;
            int size = 0;
            foreach (var failure in failures)
                foreach (var member in failure.Members)
                    if (member == nameof(Budget.Allocated))
                    {
                        foreach (var f in fields) size += Target(f).Length;
                    }
                    else size += Target(member == nameof(Budget.Minimum) ? pool.Minimum : pool.Capacity).Length;
            return size;
        }

        int BoundResult()
        {
            var result = Check(rows.Keys());
            if (result.Value is { } value) return value.Allocated;
            int size = 0;
            for (int i = 0; i < result.Failures.Count; i++)
                foreach (var field in result.Sources(i)) size += Target(field).Length;
            return size;
        }

        void Compare(string name)
        {
            if (Hand() != BoundResult() || Remember() != BoundResult()) throw new Exception(name);
            if (!Measure.Reverse) Measure.Case(name + "-hand", Hand);
            if (!Measure.Reverse) Measure.Case(name + "-remember", Remember);
            Measure.Case(name + "-bound", BoundResult);
            if (Measure.Reverse) Measure.Case(name + "-remember", Remember);
            if (Measure.Reverse) Measure.Case(name + "-hand", Hand);
        }

        Full("RangeAttribute", "Total"); // #54, 33 + 32
        Compare("configuration-rejected");
        rows.ByKey(7).Slots.Set(31);
        Full();
        Compare("configuration-valid");
        edit.Batch(f =>
        {
            f.Pool.Capacity.Set(60);
            f.Queues.ByKey(41).Slots.Set(31);
            f.Queues.ByKey(7).Slots.Set(30);
        });
        Full("Total");
        rows.Move(7, 0);
        var moved = Full("Total");
        string allowed = Target(rows.ByKey(41).Slots);
        if (moved.Sources(0).Select(Target).Where(t => t == allowed).Single() != allowed)
            throw new Exception("An inaccessible contributor was exposed");
        rows.Remove(7);
        Full();
        rows.Add(new(8, "C", 30));
        Full("Total");
        rows.Add(new(9, "D", 1));
        Full("Total");
        var selected = Check(rows.Keys().Where(k => k != 9));
        if (!selected.Sources(0).Select(Target).SequenceEqual(
                [allowed, Target(rows.ByKey(8).Slots), Target(pool.Capacity)]))
            throw new Exception("A filtered row still contributes to the total");

        var slots = rows.ByKey(8).Slots;
        slots.SetInput("?", _ => (false, 0));
        pool.Minimum.Set(63);
        var pending = Check(rows.Keys());
        if (pending.Value != null || pending.Failures is not [{ Code: "Order" }] ||
            Target(pending.Missing.Single()) != Target(slots) || edit.TryBuild(out _, out _) ||
            DraftRules.Validate(edit.Fields, false).Single().Target != Target(pool.Minimum))
            throw new Exception("Pending total masked the independent order rule");
        slots.Set(28);
        Full("Order");
        pool.Minimum.Set(1);
        Full();
        // Counterexamples. An Int32 parameter accepts a swapped role. A typed row can still be invalid.
        var swapped = Bind.Budget(Minimum: Source.Read(pool.Capacity), Capacity: Source.Read(pool.Minimum),
                                  Allocated: Source.Sum(Slots(rows.Keys())));
        if (swapped.Failures is not [{ Code: "Order" }, { Code: "Total" }])
            throw new Exception("The wrong pair of limits must change the result");
        slots.Set(65);
        if (!edit.TryBuild(out var bad, out _) || Settings.Evaluate(bad).Issues is not [{ Code: "Slots" }] ||
            Check(rows.Keys()).Failures is not [{ Code: "RangeAttribute" }, { Code: "Total" }])
            throw new Exception("A row-domain error should suppress the parent total in the full app");
        slots.Set(int.MaxValue);
        if (!edit.TryBuild(out var huge, out _) || Settings.Evaluate(huge).Issues is not [{ Code: "Slots" }])
            throw new Exception("Full validation must still point to the child");
        try
        {
            Check(rows.Keys());
            throw new Exception("The unguarded trial should overflow");
        }
        catch (OverflowException) { }
        if (edit.Original != original) throw new Exception("The original was replaced");
    }
}
