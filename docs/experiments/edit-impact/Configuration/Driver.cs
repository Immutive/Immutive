using ConfigurationEditor;

namespace Trial
{
    internal static class Cases
    {
        internal static void Run()
        {
            Crosscheck();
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

            Scale();
        }

        // Force the ordinary path via a custom callback. It must run even on identical inputs.
        private static void Crosscheck()
        {
            var draft = new Draft(new(2, 8), [new(41, "A", 5), new(7, "B", 3)]);
            var edit = Draft.StructureSchema.BeginEdit(draft);
            var other = Draft.StructureSchema.BeginEdit(draft);
            bool ja = false;
            edit.ValidateWith(f => DraftRules.Validate(f, ja));
            other.ValidateWith(f => DraftRules.Validate(f, ja));
            int calls = 0;
            void Check(DraftEditSession current)
            {
                var actual = current.Problems;
                var expected = DraftRules.Validate(current.Fields, ja, x => { calls++; return x.Check(); }).ToArray();
                if (actual.Count != expected.Length || actual.Where((x, i) =>
                    x.Code != expected[i].Code || x.Target != expected[i].Target ||
                    x.Message != expected[i].Message || x.Warning != expected[i].Warning).Any())
                    throw new InvalidOperationException("Preview differs from a fresh queue scan");
            }
            Check(edit);
            Check(edit);
            if (calls != 2) throw new InvalidOperationException("Custom validation skipped");
            var queues = edit.Fields.Queues;
            var name = queues.ByKey(41).Name;
            var slots = queues.ByKey(7).Slots;
            var pool = edit.Fields.Pool;
            other.Fields.Pool.Capacity.Set(4);
            Check(other);
            name.Set("Rename");
            Check(edit);
            name.Set(" ");
            Check(edit);
            ja = true;
            Check(edit);
            name.Revert();
            Check(edit);
            pool.Capacity.Set(4);
            Check(edit);
            pool.Capacity.Set(8);
            Check(edit);
            // Only looking at the last path would incorrectly accept these edits.
            slots.Set(4);
            name.Set("Other");
            Check(edit);
            slots.Revert();
            Check(edit);
            slots.SetInput("?", _ => (false, 0));
            Check(edit);
            pool.Minimum.Set(11);
            name.Set("Repaired");
            Check(edit);
            slots.Set(4);
            Check(edit);
            pool.Minimum.Revert();
            slots.Revert();
            Check(edit);
            try
            {
                edit.Batch(f =>
                {
                    f.Queues.ByKey(7).Slots.Set(7);
                    Check(edit);
                    throw new ApplicationException("abort");
                });
            }
            catch (ApplicationException ex) when (ex.Message == "abort") { }
            Check(edit);
            edit.Batch(f =>
            {
                f.Pool.Minimum.Set(9);
                f.Queues.ByKey(41).Name.Set("Batch");
            });
            Check(edit);
            edit.Revert();
            Check(edit);
            Check(other);
            other.Fields.Pool.Capacity.Revert();
            Check(other);
        }

        private static void Scale()
        {
            // Maximum supported document size. Every operation ends in the original state.
            var draft = new Draft(new(1, 40), [.. Enumerable.Range(1, Settings.MaxRows)
                .Select(id => new QueueRule(id, "Queue", 1))]);
            var edit = Draft.StructureSchema.BeginEdit(draft);
            edit.ValidateWith(f => DraftRules.Validate(f, false));
            var row = edit.Fields.Queues.ByKey(Settings.MaxRows);
            var name = row.Name;
            var minimum = edit.Fields.Pool.Minimum;
            var capacity = edit.Fields.Pool.Capacity;
            var slots = row.Slots;
            void Valid()
            {
                if (edit.HasInvalidInput || edit.Problems.Count != 0)
                    throw new InvalidOperationException("Valid edit rejected");
            }
            Valid();
            Measure.Case("configuration-name-32", 64, () =>
            {
                name.Set("Changed");
                Valid();
                name.Revert();
                Valid();
                return name.Value.Length;
            });
            Measure.Case("configuration-minimum-32", 64, () =>
            {
                minimum.Set(2);
                Valid();
                minimum.Revert();
                Valid();
                return minimum.Value;
            });
            Measure.Case("configuration-capacity-32", 64, () =>
            {
                capacity.Set(32);
                Valid();
                capacity.Revert();
                Valid();
                return capacity.Value;
            });
            Measure.Case("configuration-slots-32", 64, () =>
            {
                slots.Set(2);
                Valid();
                slots.Revert();
                Valid();
                return slots.Value;
            });
        }
    }
}
