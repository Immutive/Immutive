using ConfigurationEditor;

namespace Trial
{
    internal static class Cases
    {
        internal static void Run()
        {
            var draft = new Draft(new(2, 8), [new(41, "A", 5), new(7, "B", 3)]);
            var edit = Draft.StructureSchema.BeginEdit(draft);
            edit.ValidateWith(f => DraftRules.Validate(f, false));
            var pool = edit.Fields.Pool;
            var rows = edit.Fields.Queues;
            var name = rows.ByKey(41).Name;
            string first = rows.ByKey(41).Slots.Problem("").Target;
            string limit = pool.Capacity.Problem("").Target;
            void Total(int other)
            {
                var issues = edit.Problems;
                if (issues is not [{ Code: "Total" }, { Code: "Total" }, { Code: "Total" }] ||
                    issues[0].Target != limit || issues[1].Target != first ||
                    issues[2].Target != rows.ByKey(other).Slots.Problem("").Target)
                    throw new InvalidOperationException("Wrong allocation targets");
            }
            void Valid()
            {
                if (edit.HasInvalidInput || edit.Problems.Count != 0)
                    throw new InvalidOperationException("Expected valid settings");
            }

            Measure.Case("configuration-name", 512, () =>
            {
                name.Set("Updated");
                Valid();
                name.Set("A");
                Valid();
                return rows.Count;
            });
            Measure.Case("configuration-limit", 512, () =>
            {
                pool.Capacity.Set(7);
                Total(7);
                var repeated = edit.Problems;
                if (repeated.Count != 3 || repeated[0].Target != limit)
                    throw new InvalidOperationException("Wrong repeated preview");
                pool.Capacity.Set(8);
                Valid();
                return repeated.Count;
            });
            Measure.Case("configuration-pending", 256, () =>
            {
                var slots = rows.ByKey(7).Slots;
                slots.SetInput("?", _ => (false, 0));
                pool.Minimum.Set(9);
                if (!edit.HasInvalidInput || edit.Problems is not [{ Code: "Order" } item] ||
                    item.Target != pool.Minimum.Problem("").Target)
                    throw new InvalidOperationException("Independent rule was masked");
                slots.Set(4);
                pool.Minimum.Set(2);
                Total(7);
                slots.Set(3);
                Valid();
                return slots.Value;
            });
            Measure.Case("configuration-same-total", 128, () =>
            {
                pool.Capacity.Set(7);
                Total(7);
                rows.Remove(7);
                rows.Add(new(9, "C", 3));
                Total(9);
                rows.Remove(9);
                rows.Revert(7);
                Total(7);
                pool.Capacity.Set(8);
                Valid();
                return rows.Count;
            });

            edit.EnableHistory(10);
            Measure.Case("configuration-history", 128, () =>
            {
                // Read through fresh field handles after each history move.
                edit.Fields.Pool.Capacity.Set(7);
                if (edit.Problems.Count != 3 || !edit.Undo()) throw new InvalidOperationException("Undo");
                Valid();
                if (!edit.Redo() || edit.Problems.Count != 3 || !edit.Undo())
                    throw new InvalidOperationException("Redo");
                edit.Fields.Pool.Capacity.Set(9);
                if (edit.CanRedo) throw new InvalidOperationException("Branch did not replace redo");
                Valid();
                edit.Fields.Pool.Capacity.Set(8);
                Valid();
                return edit.Fields.Pool.Capacity.Value;
            });
        }
    }
}
