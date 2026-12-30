using BusinessDataManagement;
using Trial;

namespace Trial
{
    internal static class Workload
    {
        internal static void Run()
        {
            var directory = Directory.CreateTempSubdirectory();
            try
            {
                var store = new Store(Path.Combine(directory.FullName, "orders.db"));
                foreach (int count in new[] { 1, 16, Book.Limit })
                    Workspace.MeasureDraft(store, count);
            }
            finally { directory.Delete(recursive: true); }
        }
    }
}

namespace BusinessDataManagement
{
    // Join the generated Razor component only in the experiment. Exercise its real manual
    // validator and total without rendering, subscribing to UI events or committing an order.
    public partial class Workspace
    {
        internal static void MeasureDraft(Store store, int count)
        {
            using var page = new Workspace { Data = store, ledger = new Ledger(store) };
            var products = Enumerable.Range(1, Catalog.Size).Select(id => store.Catalog.Get(id)!)
                .Where(p => p.OnHand >= 2).Take(count).ToArray();
            var draft = new Draft("North", [.. products.Select((p, i) => new Line(3 * i + 11, p.Id, 1))]);
            int key = draft.Lines[^1].Id;
            int cents = products.Sum(p => p.Price);
            string expected = Money(cents);
            int iterations = count == 1 ? 1000 : count == 16 ? 400 : 100;

            void Begin()
            {
                page.edit = Draft.StructureSchema.BeginEdit(draft);
                page.edit.EnableHistory(30);
                page.edit.ValidateWith(page.Validate);
            }

            int ValidateDraft()
            {
                if (page.edit.Problems.Count != 0)
                    throw new InvalidOperationException("Valid order rejected.");
                return count;
            }

            int CheckTotal()
            {
                if (page.Total() != expected)
                    throw new InvalidOperationException("Wrong order total.");
                return cents;
            }

            Begin();
            ValidateDraft();
            CheckTotal();
            Measure.Case($"business.validate.same.{count}", iterations, ValidateDraft);
            Measure.Case($"business.total.same.{count}", iterations, CheckTotal);
            Measure.Case($"business.validate.fresh.{count}", iterations, () =>
            {
                Begin();
                return ValidateDraft();
            });

            // One timed round includes both the invalid edit and the correction.
            string target = page.edit.Fields.Lines.ByKey(key).Quantity.Problem("").Target;
            Measure.Case($"business.correct.{count}", iterations, () =>
            {
                page.edit.Fields.Lines.ByKey(key).Quantity.Set(0);
                var problems = page.edit.Problems;
                if (problems.Count != 1 || problems[0].Target != target ||
                    problems[0].Message != "Use 1–100 units." || page.Total() != "—")
                    throw new InvalidOperationException("Wrong quantity diagnostic.");
                page.edit.Fields.Lines.ByKey(key).Quantity.Set(1);
                return ValidateDraft() + CheckTotal();
            });
        }
    }
}
