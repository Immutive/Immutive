using ConfigurationEditor;
using Immutive.StructuralView;
using Line = (int Id, int Sku, int Units);

// Observe the application after solving. No application result or hand-written
// quantity is supplied to the search, including the size of the reservation.
internal static class RowChecks
{
    private delegate Func<Line[], bool> Prepare(int onHand, int reserved, int products);

    private static Prepare Orders(string ledger) => Presence.CompileOrder<Prepare>(ledger, """
        public static class Replay
        {
            public static Func<(int Id, int Sku, int Units)[], bool> Accept(int onHand, int reserved, int products)
            {
                var catalog = new Catalog([.. Enumerable.Range(1, Catalog.Size)
                    .Select(i => new Product(i, "File", 0, 1, onHand))]);
                var ids = Enumerable.Range(1, products).ToArray();
                var earlier = new Draft("Earlier", [.. ids.Select(i => new Line(i, i, reserved))]);
                if (Book.Empty.Add(catalog, 1, earlier, out var before) != null ||
                    ids.Any(i => before.Reserved[i] != reserved))
                    throw new Exception("The generated reservation is unreachable.");
                return rows =>
                {
                    var input = new Draft("Next", [.. rows.Select(r => new Line(r.Id, r.Sku, r.Units))]);
                    var preview = new Book.LineTotals();
                    foreach (var row in rows)
                        if (!preview.Include(row.Id, row.Sku, row.Units)) throw new Exception("Invalid input row.");
                    var issues = preview.Check(catalog, before).ToArray();
                    var error = before.Add(catalog, 2, input, out var after);
                    if (error != null)
                    {
                        var contributing = rows.Where(r => r.Sku == 1);
                        int total = contributing.Sum(r => r.Units);
                        var paths = contributing.Select(r => StructurePath.Root.AppendMember("Lines")
                            .AppendKey(r.Id).AppendMember("Quantity"));
                        if (issues is not [{ Sku: 1, Code: "Stock", Rules: [var rule] } issue] ||
                            rule.Members is not ["Reserved", "Quantity", "OnHand"] ||
                            issue.Available != onHand - reserved || issue.Requested != total ||
                            !issue.Paths.SequenceEqual(paths))
                            throw new Exception("Incorrect stock diagnostic or contributing keys.");
                        if (!ReferenceEquals(before, after) ||
                            error != $"#1 · File has {onHand - reserved} available. The order requests {total}.")
                            throw new Exception($"Unexpected rejection or partial publication: {error}");
                        return false;
                    }
                    if (issues.Length != 0 || after.Orders.Count != 2 || !after.Orders[2].Lines.SequenceEqual(input.Lines) ||
                        ids.Any(i => before.Reserved[i] != reserved ||
                            after.Reserved[i] != reserved + rows.Where(r => r.Sku == i).Sum(r => r.Units)))
                        throw new Exception("Wrong order, retained state or reservation.");
                    return true;
                };
            }
        }
        """);

    // Both failures have the same code. Each correction must clear only
    // the affected member, regardless of the position of the corrected row.
    private static void CheckBudgetTargets(RowSearch budget)
    {
        var replay = budget.Parent.CompileCheck();
        foreach (bool reverse in new[] { false, true })
        {
            (string Code, string[] Members, int[] Keys)[] Run(int capacity, int second)
            {
                QueueRule[] rows = [new(41, "A", 63), new(7, "B", second)];
                if (reverse) Array.Reverse(rows);
                int total = rows.Sum(row => row.Slots);
                bool valid = replay(2, capacity, total, out var errors);
                var draft = new Draft(new(2, capacity), [.. rows]);
                if (Budget.TryCreate(2, capacity, total, out var pool, out var actual) != valid ||
                    (pool != null) != valid || (Settings.Accept(draft) != null) != valid ||
                    actual.Count != errors.Count || actual.Zip(errors).Any(pair =>
                        pair.First.Code != pair.Second.Code || !pair.First.Members.SequenceEqual(pair.Second.Members)))
                    throw new Exception("Parent diagnostics disagree with the complete draft.");
                // The application knows which rows supply the aggregate argument.
                return actual.Select(rule => (rule.Code, rule.Members.ToArray(),
                    rule.Members.Contains(nameof(Budget.Allocated)) ? rows.Select(row => row.Id).ToArray() : Array.Empty<int>())).ToArray();
            }

            int[] keys = reverse ? [7, 41] : [41, 7];
            if (Run(65, 2) is not [("RangeAttribute", ["Capacity"], []), ("RangeAttribute", ["Allocated"], var both)] ||
                !both.SequenceEqual(keys) ||
                Run(65, 1) is not [("RangeAttribute", ["Capacity"], [])] ||
                Run(64, 2) is not [("RangeAttribute", ["Allocated"], var range), ("Total", ["Allocated", "Capacity"], var sum)] ||
                !range.SequenceEqual(keys) || !sum.SequenceEqual(keys) || Run(64, 1).Length != 0)
                throw new Exception("Capacity and allocation diagnostics must clear independently.");
        }
        Console.WriteLine("Checked four corrections of capacity and total in both row orders.");
    }

    internal static void Run()
    {
        string ledger = Impact.Resource("Ledger.cs"), settings = Impact.Resource("Model.cs");
        var budget = RowSearch.Read(false, settings);
        var stock = RowSearch.Read(true, ledger);
        CheckBudgetTargets(budget);
        var prepare = Orders(ledger);
        // In-memory mutation only: validate the first line for each SKU but
        // keep reserving the whole sum. It is deliberately outside the model.
        string firstOnly = Impact.ReplaceOnce(ledger, "p.OnHand, taken, quantity,",
            "p.OnHand, taken, group.First,");
        firstOnly = Impact.ReplaceOnce(firstOnly, "int? Quantity)> totals", "int? Quantity, int First)> totals");
        firstOnly = Impact.ReplaceOnce(firstOnly, "group = ([], 0);", "group = ([], 0, quantity!.Value);");
        firstOnly = Impact.ReplaceOnce(firstOnly, "outside ? null : quantity));", "outside ? null : quantity), group.First);");
        var mutant = Orders(firstOnly);
        int subsets = 0, controls = 0;
        foreach (var model in new[] { budget, stock })
        {
            var replay = model.Parent.CompileCheck();
            if (model.Find(1) != null) throw new Exception("A valid singleton cannot be a counterexample.");
            for (int count = 2; count <= 4; count++)
            {
                var witness = model.Find(count) ?? throw new Exception("Missing multi-row witness.");
                var (x, y, units) = witness;
                var add = model.Stock ? prepare(x, y, count) : null;
                int available = model.Stock ? x - y : y;
                int sum = units.Sum();
                if (units.Length != count || units.Any(q => q < 1 || q > (model.Stock ? 100 : 64)) ||
                    sum > (model.Stock ? 100 : 64) || sum <= available ||
                    (model.Stock ? y < 1 || y >= x || x > 100 : x < 1 || x > y || y > 64))
                    throw new Exception("Not an isolated violation of the parent constraint.");

                int all = (1 << count) - 1;
                // Start with rejection. Keep sparse, descending keys when removing contributors.
                for (int mask = all; mask > 0; mask--)
                {
                    var rows = units.Select((q, i) => (Id: 7 * (count - i), Sku: 1, Units: q))
                        .Where((_, i) => (mask & (1 << i)) != 0).ToArray();
                    int total = rows.Sum(r => r.Units);
                    bool expected = mask != all;
                    if ((total <= available) != expected || replay(x, y, total, out var errors) != expected)
                        throw new Exception("The subset and factory results disagree.");
                    string[] targets = model.Stock ? ["Reserved", "Quantity", "OnHand"] : ["Allocated", "Capacity"];
                    if (expected ? errors.Count != 0 :
                        errors is not [var error] || error.Code != (model.Stock ? "Stock" : "Total") ||
                        !error.Members.SequenceEqual(targets))
                        throw new Exception("Wrong parent diagnostic.");

                    if (add != null)
                    {
                        if (add(rows) != expected) throw new Exception("Book.Add mismatch.");
                    }
                    else
                    {
                        var draft = new Draft(new(x, y), [.. rows.Select(r => new QueueRule(r.Id, "Job", r.Units))]);
                        var (result, issues) = Settings.Evaluate(draft);
                        if (expected ? issues.Count != 0 :
                            issues is not [{ Code: "Total", Rule: { Code: "Total", Members: ["Allocated", "Capacity"] } } issue] ||
                            issue.Value != total || issue.Capacity != y || !issue.Paths.SequenceEqual(
                                [StructurePath.Root.AppendMember("Pool").AppendMember("Capacity"),
                                 .. rows.Select(r => StructurePath.Root.AppendMember("Queues")
                                     .AppendKey(r.Id).AppendMember("Slots"))]))
                            throw new Exception("Incorrect capacity diagnostic or contributing keys.");
                        if (Settings.Accept(draft) != result || (result != null) != expected ||
                            (result != null && (result.Pool.Allocated != total || !result.Queues.SequenceEqual(draft.Queues))))
                            throw new Exception("Settings.Accept mismatch.");
                    }
                    subsets++;
                }

                if (add != null)
                {
                    // Same quantities, same starting balance, one SKU per line.
                    var split = units.Select((q, i) => (Id: i + 1, Sku: i + 1, Units: q)).ToArray();
                    if (!add(split)) throw new Exception("Quantities leaked across SKUs.");
                    // Insert a valid line for a different product between repeated SKUs.
                    var grouped = units.Select((q, i) => (Id: i + 1, Sku: 1, Units: q)).ToList();
                    grouped.Insert(1, (count + 1, 2, units[0]));
                    if (grouped.Count > model.MaxRows || add([.. grouped]))
                        throw new Exception("Nonadjacent lines escaped aggregation.");
                    if (!mutant(x, y, count)([.. grouped]))
                        throw new Exception("Generated input did not expose first-line-only validation.");
                    controls += 2;
                }
                Console.WriteLine($"{model.Parent.Name} ({x}, {y}), units [{string.Join(", ", units)}], " +
                    $"total {sum} > available {available}; only the full group fails (C# replayed).");
            }
        }
        if ((subsets, controls) != (50, 6)) throw new Exception("Coverage changed.");
        Console.WriteLine($"Checked outcomes, diagnostics and keys for {subsets} nonempty subsets and {controls} grouping controls.");
        Console.WriteLine("First-line-only validation wrongly accepted all three interleaved orders.");

        var changes = new[]
        {
            (false, Impact.ReplaceOnce(settings, "sum += slots;", "sum = slots;")),
            (true, Impact.ReplaceOnce(ledger, "totals.TryGetValue(sku,", "totals.TryGetValue(key,")),
            (true, Impact.ReplaceOnce(ledger, "quantity is < 1", "quantity is < 0")),
            (true, Impact.ReplaceOnce(ledger, "bool outside = OutsideRange", "bool outside = product == 9 && OutsideRange")),
            (true, firstOnly),
            (true, Impact.ReplaceOnce(ledger, "totals.Check(products, this,", "totals.Check(products, Empty,")),
            (false, Impact.ReplaceOnce(settings, "var (pool, issues) = check.Finish();",
                "var (pool, issues) = new QueueValidation(1, 1, 1).Finish();")),
            (true, Impact.ReplaceOnce(ledger, "if (Allocation.TryCreate(", "if (!Allocation.TryCreate(")),
            (false, Impact.ReplaceOnce(settings, "new Inputs(minimum, capacity, sum)", "new Inputs(minimum, capacity, sum - 1)")),
            (false, Impact.ReplaceOnce(settings, "=> Evaluate(draft).Value;", "=> Evaluate(null).Value;"))
        };
        foreach (var (order, changed) in changes)
        {
            try { RowSearch.Read(order, changed); throw new Exception("Unexpected aggregation accepted."); }
            catch (NotSupportedException) { }
        }
        Console.WriteLine($"{changes.Length} unsupported guard, accumulation and parent-call changes excluded.");
    }
}
