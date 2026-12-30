using Trial;

namespace Trial
{
    internal static class Cases
    {
        internal static void Run() => BusinessDataManagement.Workspace.CheckOrderEdits();
    }
}

namespace BusinessDataManagement
{
    // Added only in the copied test project to call the existing private Razor validator.
    public partial class Workspace
    {
        internal static void CheckOrderEdits()
        {
            using var file = new TestFile();
            var store = new Store(file.Path);
            var available = new Ledger(store);
            var reserved = new Ledger(store);
            // A real reservation gives two different immutable stock snapshots. No timed database I/O.
            if (reserved.SaveAsync(0, new Draft("Other", [new(1, 1, 1)])).AsTask().GetAwaiter().GetResult() != null ||
                store.Catalog.Get(1)?.OnHand != 40 || store.Catalog.Get(2)?.OnHand != 71 ||
                available.Current.Reserved.Count != 0 || reserved.Current.Reserved[1] != 1)
                throw new InvalidOperationException("Unexpected inventory");

            Workspace Start(Ledger basis)
            {
                var w = new Workspace { Data = store, ledger = basis };
                w.Open(0);
                w.edit.Changed -= w.Refresh; // No renderer. Keep Open's actual ValidateWith callback.
                w.edit.Fields.Lines.Add(new(11, 1, 13));
                w.edit.Fields.Lines.Add(new(33, 1, 27));
                return w;
            }
            using var editor = Start(available);
            using var other = Start(reserved);
            var edit = editor.edit;
            var rows = edit.Fields.Lines;
            var last = rows.ByKey(33);
            var firstTarget = rows.ByKey(11).Quantity.Problem("").Target;
            var lastTarget = last.Quantity.Problem("").Target;
            void Stock(Workspace w)
            {
                var problems = w.edit.Problems;
                if (problems is not [{ Code: "Stock" }, { Code: "Stock" }] ||
                    problems[0].Target != firstTarget || problems[1].Target != lastTarget ||
                    problems[0].Message != problems[1].Message)
                    throw new InvalidOperationException("Wrong stock error or contributor");
            }
            void Valid()
            {
                if (edit.HasInvalidInput || edit.Problems.Count != 0)
                    throw new InvalidOperationException("Unexpected rejection");
            }

            Measure.Case("business-customer", 512, () =>
            {
                edit.Fields.Customer.Set("North");
                Valid();
                edit.Fields.Customer.Set("Walk-in");
                Valid();
                return rows.Count;
            });
            Measure.Case("business-repair", 512, () =>
            {
                last.Quantity.Set(28);
                Stock(editor);
                last.Quantity.Set(27);
                Valid();
                return last.Quantity.Value;
            });
            Measure.Case("business-sessions", 512, () =>
            {
                Valid();
                Stock(other);
                Valid();
                return other.ledger.Current.Reserved[1];
            });
            Measure.Case("business-refresh", 256, () =>
            {
                editor.ledger = reserved;
                edit.Refresh();
                Stock(editor);
                editor.ledger = available;
                edit.Refresh();
                Valid();
                return last.Quantity.Value;
            });

            rows.Add(new(22, 2, 1));
            var second = rows.ByKey(22).Quantity;
            Measure.Case("business-pending-sku", 256, () =>
            {
                second.SetInput("?", _ => (false, 0));
                last.Quantity.Set(28);
                if (!edit.HasInvalidInput) throw new InvalidOperationException("Expected pending quantity");
                Stock(editor);
                second.Set(1);
                Stock(editor);
                last.Product.Set(2);
                Valid();
                last.Product.Set(1);
                Stock(editor);
                last.Quantity.Set(27);
                Valid();
                return rows.Count;
            });

            // Successful previews must not mask external changes, invalid customers, a
            // different contributor order, simultaneous writes, or a history branch.
            using (var probe = Start(available))
            {
                var test = probe.edit;
                var fields = test.Fields;
                var quantity = fields.Lines.ByKey(33).Quantity;
                void Accept()
                {
                    if (test.HasInvalidInput || test.Problems.Count != 0)
                        throw new InvalidOperationException("Expected clean probe");
                }
                Accept();
                probe.ledger = reserved; // External state changes without any edit or Refresh.
                Stock(probe);
                probe.order = reserved.Selected; // Book.Without(order) releases this reservation.
                Accept();
                probe.order = 0;
                Stock(probe);
                probe.ledger = available;
                Accept();
                fields.Customer.Set(" Bad ");
                if (test.Problems is not [var name] || name.Target != fields.Customer.Problem("").Target)
                    throw new InvalidOperationException("Customer validation omitted");
                fields.Customer.Set("Good");
                Accept();
                quantity.Set(28);
                fields.Customer.Set("Next");
                Stock(probe); // Two edits since the last result.
                fields.Lines.Move(33, 0);
                if (test.Problems is not [{ Code: "Stock" } a, { Code: "Stock" } b] ||
                    a.Target != lastTarget || b.Target != firstTarget)
                    throw new InvalidOperationException("Reordered errors");
                fields.Lines.Move(33, 1);
                Stock(probe);
                quantity.Set(27);
                Accept();
                if (!test.Undo()) throw new InvalidOperationException("Expected undo");
                Stock(probe);
                if (!test.Redo()) throw new InvalidOperationException("Expected redo");
                Accept();
                if (!test.Undo()) throw new InvalidOperationException("Expected undo branch");
                test.Fields.Customer.Set("Branch");
                if (test.CanRedo) throw new InvalidOperationException("Old branch");
                Stock(probe);
                test.Batch(f =>
                {
                    f.Lines.ByKey(33).Quantity.Set(27);
                    f.Customer.Set("Restored");
                });
                Accept();
                try
                {
                    test.Batch(f =>
                    {
                        f.Lines.ByKey(33).Quantity.Set(28);
                        Stock(probe);
                        throw new OperationCanceledException();
                    });
                }
                catch (OperationCanceledException) { }
                Accept();
                test.Fields.Lines.Remove(33);
                Accept();
                test.Fields.Lines.Add(new(44, 1, 28));
                if (test.Problems is not [{ Code: "Stock" }, { Code: "Stock" } added] ||
                    added.Target != test.Fields.Lines.ByKey(44).Quantity.Problem("").Target)
                    throw new InvalidOperationException("New contributor");
            }

            // Use the application's own limit, with one distinct well-stocked SKU per line.
            using var large = new Workspace { Data = store, ledger = available };
            large.Open(0);
            large.edit.Changed -= large.Refresh;
            var many = large.edit;
            var items = many.Fields.Lines;
            int key = 0;
            for (int sku = 1; key < Book.Limit && sku <= Catalog.Size; sku++)
                if (store.Catalog.Get(sku)!.OnHand >= 5)
                    items.Add(new(++key, sku, 1));
            void ExpectMany()
            {
                if (items.Count != Book.Limit || many.HasInvalidInput || many.Problems.Count != 0)
                    throw new InvalidOperationException("Expected a valid full order");
            }
            ExpectMany();
            Measure.Case("business-customer-100", 64, () =>
            {
                many.Fields.Customer.Set("North");
                ExpectMany();
                many.Fields.Customer.Set("Walk-in");
                ExpectMany();
                return items.Count;
            });
            var unit = items.ByKey(Book.Limit).Quantity;
            Measure.Case("business-quantity-100", 64, () =>
            {
                unit.Set(2);
                ExpectMany();
                unit.Set(1);
                ExpectMany();
                return unit.Value;
            });
        }
    }
}
