using BusinessDataManagement;
using Immutive.StructuralView.Editing;

namespace Trial;

internal static class Cases
{
    internal static void Run()
    {
        using var file = new TestFile();
        var catalog = new Store(file.Path).Catalog;
        if (Book.Empty.WithOrder(catalog, 1, new("A", [new(1, 1, 36)]), out var other) != null ||
            other.WithOrder(catalog, 2, new("B", [new(41, 1, 4)]), out var original) != null)
            throw new InvalidOperationException("Seed orders rejected");
        var basis = original.Without(2);
        var edit = Draft.StructureSchema.BeginEdit(original.Orders[2].Edit());
        var rows = edit.Fields.Lines;
        rows.Add(new(7, 1, 1));
        rows.Add(new(8, 1, 1));

        // One selected group. The catalog, choice of SKU and permission policy belong to the app.
        IEnumerable<EditField<int>> Quantities(int sku) => rows.Keys().Select(rows.ByKey)
            .Where(row => row.Product.TryGetInputValue(out int product) && product == sku)
            .Select(row => row.Quantity);
        Bound<Allocation> Evaluate(int sku) => Bind.Allocation(
            OnHand: Source.Fixed((catalog.Get(sku) ?? throw new ArgumentOutOfRangeException(nameof(sku))).OnHand),
            Reserved: Source.Fixed(basis.Reserved.GetValueOrDefault(sku)),
            Quantity: Source.Sum(Quantities(sku)));

        static string Target(EditField<int> f) => f.Problem("").Target;
        void Compare(int failures, int? missing = null)
        {
            var totals = new Book.LineTotals();
            foreach (int id in rows.Keys())
            {
                var row = rows.ByKey(id);
                totals.Include(id, row.Product.Value, row.Quantity.TryGetInputValue(out var q) ? q : null);
            }
            var issues = totals.Check(catalog, basis).ToArray();
            if (issues.Sum(i => i.Rules.Count) != failures) throw new Exception("Unexpected reference");
            foreach (int sku in rows.Keys().Select(k => rows.ByKey(k).Product.Value).Distinct())
            {
                var actual = Evaluate(sku);
                var issue = issues.SingleOrDefault(i => i.Sku == sku);
                bool pending = missing is int key && rows.ByKey(key).Product.Value == sku;
                if ((actual.Value != null) != (!pending && issue == null) ||
                    actual.Failures.Count != (issue?.Rules.Count ?? 0) ||
                    actual.Missing.Count != (pending ? 1 : 0) ||
                    (pending && Target(actual.Missing[0]) != Target(rows.ByKey(missing!.Value).Quantity)))
                    throw new Exception("Wrong group or incomplete input");
                if (issue == null) continue;
                var expected = issue.Paths.Problems(edit.Fields, issue.Code, "").Select(p => p.Target).ToArray();
                for (int i = 0; i < actual.Failures.Count; i++)
                {
                    var v = actual.Failures[i];
                    if (v.Code != issue.Rules[i].Code || !v.Members.SequenceEqual(issue.Rules[i].Members) ||
                        !actual.Sources(i).Select(Target).SequenceEqual(expected))
                        throw new Exception("Wrong rule or ordered targets");
                }
            }
            if (missing != null)
            {
                if (edit.TryBuild(out _, out _)) throw new Exception("Committed a stale quantity");
                return;
            }
            var error = original.WithOrder(catalog, 2, new("B", [.. rows.Build()]), out var result);
            if (failures == 0 ? error != null || !result.Orders[2].Lines.SequenceEqual(rows.Build())
                : error == null || !ReferenceEquals(result, original) || original.Reserved[1] != 40)
                throw new Exception("Replacement or original reservation changed");
        }

        int Manual()
        {
            var fields = Quantities(1).ToArray();
            int total = 0;
            foreach (var field in fields)
                if (field.TryGetInputValue(out int q)) total = checked(total + q);
                else throw new Exception("Only complete inputs timed");
            if (Allocation.TryCreate(catalog.Get(1)!.OnHand, basis.Reserved.GetValueOrDefault(1), total,
                    out var accepted, out var violations)) return accepted.Quantity;
            return -violations.Sum(v => v.Members.Contains(nameof(Allocation.Quantity))
                ? fields.Sum(f => Target(f).Length) : 0);
        }
        int Generated()
        {
            var check = Evaluate(1);
            return check.Value?.Quantity ?? -check.Failures.Select((v, i) => check.Sources(i).Sum(f => Target(f).Length)).Sum();
        }
        void Time(string state)
        {
            if (Manual() != Generated()) throw new Exception(state);
            if (!Measure.Reverse) Measure.Case("business-" + state + "-hand", Manual);
            Measure.Case("business-" + state + "-bound", Generated);
            if (Measure.Reverse) Measure.Case("business-" + state + "-hand", Manual);
        }

        Compare(1);
        Time("rejected");
        var group = Evaluate(1);
        var allowed = Target(rows.ByKey(41).Quantity);
        var targets = group.Sources(0).Select(Target).ToArray();
        if (targets.Length != 3 || targets.Where(t => t == allowed).Single() != allowed)
            throw new Exception("Three contributors, one permitted correction");
        rows.ByKey(41).Quantity.Set(2);
        Compare(0);
        Time("valid");
        rows.ByKey(41).Quantity.Set(4);
        rows.Move(8, 0);
        Compare(1);
        rows.Remove(7);
        Compare(1);
        rows.ByKey(8).Product.Set(2);
        Compare(0);
        rows.ByKey(8).Quantity.SetInput("?", _ => (false, 0));
        rows.ByKey(41).Quantity.Set(60);
        rows.Add(new(12, 1, 41));
        Compare(2, 8);
        rows.ByKey(8).Quantity.Set(1);
        Compare(2);
        edit.Batch(f =>
        {
            f.Lines.ByKey(41).Quantity.Set(2);
            f.Lines.ByKey(12).Quantity.Set(2);
        });
        Compare(0);

        // A parent can accept the sum of an invalid child and a valid child.
        rows.ByKey(41).Quantity.Set(0);
        if (Evaluate(1).Value == null ||
            original.WithOrder(catalog, 2, new("B", [.. rows.Build()]), out var rejected) == null ||
            !ReferenceEquals(rejected, original)) throw new Exception("Individual guards still required");
        var unknown = new Book.LineTotals();
        unknown.Include(41, -1, 2);
        if (unknown.Check(catalog, basis).Single().Code != "UnknownSku")
            throw new Exception("A missing reference needs its own rule");
        try
        {
            Evaluate(-1);
            throw new Exception("The trial must decline an unknown product");
        }
        catch (ArgumentOutOfRangeException) { }
    }
}
