using BusinessDataManagement;

namespace Trial;

internal static class Workload
{
    internal static void Run()
    {
        using var file = new TestFile();
        var products = new Store(file.Path).Catalog;
        if (products.Get(1)?.OnHand != 40) throw new InvalidOperationException("Unexpected inventory");

        int Check(int first, int last, int expected, bool pending = false)
        {
            var totals = new Book.LineTotals();
            totals.Include(31, 1, first);
            totals.Include(7, 2, pending ? null : 1);
            totals.Include(8, 1, last);
            if (pending)
            {
                totals.Include(9, 2, 100);
                totals.Include(10, null, 1);
            }
            using var issues = totals.Check(products, Book.Empty).GetEnumerator();
            if (!issues.MoveNext())
                return expected == 0 ? 0 : throw new InvalidOperationException("Stock error missing");
            var issue = issues.Current;
            bool matched = expected switch
            {
                1 => issue.Rules is [{ Code: "Stock", Members: ["Reserved", "Quantity", "OnHand"] }],
                2 => issue.Rules is [{ Code: "RangeAttribute", Members: ["Quantity"] },
                                    { Code: "Stock", Members: ["Reserved", "Quantity", "OnHand"] }],
                _ => false
            };
            if (!matched || issue.Requested != first + last || issue.Available != 40 ||
                issue.Paths.Count != 2 || issue.Paths[0][1].Key is not 31 || issue.Paths[1][1].Key is not 8 ||
                issues.MoveNext())
                throw new InvalidOperationException("Unexpected inventory diagnostics");
            return issue.Rules.Count;
        }

        // An incomplete SKU must not hide another SKU's rules. Keep it out of the timed cases.
        Check(60, 41, 2, pending: true);
        Measure.Case("business-valid", 4096, () => Check(13, 27, 0));
        Measure.Case("business-single", 4096, () => Check(13, 28, 1));
        Measure.Case("business-multiple", 4096, () => Check(60, 41, 2));

        // Use the actual in-memory commit path. No database write is part of the measurement.
        var invalid = new Draft("North", [new(31, 1, 60), new(8, 1, 41)]);
        var fixedOrder = new Draft("North", [new(31, 1, 13), new(8, 1, 27)]);
        Measure.Case("business-repair", 1024, () =>
        {
            if (Book.Empty.WithOrder(products, 1, invalid, out var before) == null ||
                !ReferenceEquals(Book.Empty, before) ||
                before.WithOrder(products, 1, fixedOrder, out var after) != null ||
                after.Orders.Count != 1 || after.Reserved[1] != 40)
                throw new InvalidOperationException("Rejected or corrected reservation changed");
            return after.Reserved[1];
        });
    }
}
