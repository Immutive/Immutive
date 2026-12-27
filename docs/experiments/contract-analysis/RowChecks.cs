using ConfigurationEditor;
using Immutive.Invariants;
using System.Collections.Immutable;
using Line = (int Id, int Sku, int Units);

// Observe the application after solving. No application result or hand-written
// quantity is supplied to the search, including the size of the reservation.
internal static class RowChecks
{
    private delegate Func<Line[], bool> Prepare(int onHand, int reserved, int products);

    // One pool or one order. These rows have already passed the fixture's
    // shape checks. Every SKU in this replay has the same stock and reservation.
    private sealed record Finding(int? Sku, Violation Rule, ImmutableArray<int> Keys);

    private static IEnumerable<Finding> Explain(RowSearch model, IntegerSource.Check check,
        int first, int second, Line[] rows)
    {
        if (rows.Length == 0 || rows.Length > model.MaxRows ||
            rows.Any(r => r.Id <= 0 || r.Units < 1 || r.Units > model.MaxUnits) ||
            rows.DistinctBy(r => r.Id).Count() != rows.Length)
            throw new ArgumentException("Only well-formed, uniquely keyed rows can be mapped.");
        foreach (var group in rows.GroupBy(r => model.Stock ? (int?)r.Sku : null))
        {
            if (check(first, second, group.Sum(r => r.Units), out var errors)) continue;
            // The third argument is the sum. Sharing a code does not imply
            // sharing members, and a contributor is not necessarily at fault.
            ImmutableArray<int> keys = [.. group.Select(r => r.Id)];
            foreach (var rule in errors)
                yield return new(group.Key, rule, rule.Members.Contains(model.Parent.Axes[2]) ? keys : []);
        }
    }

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
                    var error = before.Add(catalog, 2, input, out var after);
                    if (error != null)
                    {
                        int total = rows.Where(r => r.Sku == 1).Sum(r => r.Units);
                        if (!ReferenceEquals(before, after) ||
                            error != $"#1 · File has {onHand - reserved} available. The order requests {total}.")
                            throw new Exception($"Unexpected rejection or partial publication: {error}");
                        return false;
                    }
                    if (after.Orders.Count != 2 || !after.Orders[2].Lines.SequenceEqual(input.Lines) ||
                        ids.Any(i => before.Reserved[i] != reserved ||
                            after.Reserved[i] != reserved + rows.Where(r => r.Sku == i).Sum(r => r.Units)))
                        throw new Exception("Wrong order, retained state or reservation.");
                    return true;
                };
            }
        }
        """);

    internal static void Run()
    {
        string ledger = Impact.Resource("Ledger.cs"), settings = Impact.Resource("Model.cs");
        var budget = RowSearch.Read(false, settings);
        var stock = RowSearch.Read(true, ledger);
        var prepare = Orders(ledger);
        // In-memory mutation only: validate the first line for each SKU but
        // keep reserving the whole sum. It is deliberately outside the model.
        string firstOnly = Impact.ReplaceOnce(ledger, "p.OnHand, taken, quantity,",
            "p.OnHand, taken, draft.Lines.First(line => line.Product == sku).Quantity,");
        var mutant = Orders(firstOnly);
        int subsets = 0, controls = 0, projections = 0;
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
                for (int mask = 1; mask <= all; mask++)
                {
                    var rows = units.Select((q, i) => (Id: 7 + 17 * i, Sku: 1, Units: q))
                        .Where((_, index) => (mask & (1 << index)) != 0).ToArray();
                    int total = rows.Sum(r => r.Units);
                    bool expected = mask != all;
                    if ((total <= available) != expected || replay(x, y, total, out var errors) != expected)
                        throw new Exception("The subset and factory results disagree.");
                    string[] targets = model.Stock ? ["Reserved", "Quantity", "OnHand"] : ["Allocated", "Capacity"];
                    if (expected ? errors.Count != 0 :
                        errors is not [var error] || error.Code != (model.Stock ? "Stock" : "Total") ||
                        !error.Members.SequenceEqual(targets))
                        throw new Exception("Wrong parent diagnostic.");

                    // Reorder the actual data, using IDs unrelated to the positions.
                    // Each proper subset also checks clearing after deletion.
                    Line[] moved = [.. rows.Reverse()];
                    var findings = Explain(model, replay, x, y, moved).ToArray();
                    if (expected ? findings.Length != 0 :
                        findings is not [var finding] || finding.Sku != (model.Stock ? 1 : null) ||
                        finding.Rule.Code != errors[0].Code || !finding.Rule.Members.SequenceEqual(targets) ||
                        !finding.Keys.SequenceEqual(moved.Select(r => r.Id)))
                        throw new Exception("A diagnostic was lost or attached to a position.");
                    projections++;

                    if (add != null)
                    {
                        if (add(rows) != expected || add(moved) != expected) throw new Exception("Book.Add mismatch.");
                    }
                    else
                    {
                        var draft = new Draft(new(x, y), [.. rows.Select(r => new QueueRule(r.Id, "Job", r.Units))]);
                        var result = Settings.Accept(draft);
                        var reordered = draft with { Queues = [.. moved.Select(r => new QueueRule(r.Id, "Job", r.Units))] };
                        if ((Settings.Accept(reordered) != null) != expected)
                            throw new Exception("Reordered Settings.Accept mismatch.");
                        if ((result != null) != expected ||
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
                    var related = Explain(model, replay, x, y, [.. grouped]).Single();
                    if (related.Sku != 1 || related.Rule.Code != "Stock" ||
                        !related.Keys.SequenceEqual(Enumerable.Range(1, count)) ||
                        Explain(model, replay, x, y, split).Any())
                        throw new Exception("Unrelated or reassigned SKU in a stock diagnostic.");
                    projections += 2;
                    if (!mutant(x, y, count)([.. grouped]))
                        throw new Exception("Generated input did not expose first-line-only validation.");
                    controls += 2;
                }
                Console.WriteLine($"{model.Parent.Name} ({x}, {y}), units [{string.Join(", ", units)}], " +
                    $"total {sum} > available {available}; only the full group fails (C# replayed).");
            }
        }
        if ((subsets, controls) != (50, 6)) throw new Exception("Coverage changed.");
        Console.WriteLine($"Checked {subsets} nonempty subsets and {controls} grouping controls.");
        CheckBudgetTargets(budget);
        Console.WriteLine($"Checked {projections} row mappings and independent corrections of capacity and total.");
        Console.WriteLine("First-line-only validation wrongly accepted all three interleaved orders.");

        foreach (var (order, changed) in new[]
        {
            (false, Impact.ReplaceOnce(settings, "sum += row.Slots;", "sum = row.Slots;")),
            (true, Impact.ReplaceOnce(ledger, "totals[line.Product] =", "totals[line.Id] =")),
            (true, Impact.ReplaceOnce(ledger, "line.Quantity is < 1", "line.Quantity is < 0")),
            (true, Impact.ReplaceOnce(ledger, "if (line.Quantity is", "if (line.Product == 9 && line.Quantity is")),
            (true, firstOnly)
        })
        {
            try { RowSearch.Read(order, changed); throw new Exception("Unexpected aggregation accepted."); }
            catch (NotSupportedException) { }
        }
        Console.WriteLine("Five unsupported guard, accumulation and parent-call changes excluded.");
    }

    private static void CheckBudgetTargets(RowSearch budget)
    {
        var replay = budget.Parent.CompileCheck();
        Finding[] Run(int capacity, int second)
        {
            Line[] input = [(41, 0, 63), (7, 0, second)];
            var actual = Explain(budget, replay, 2, capacity, input).ToArray();
            var draft = new Draft(new(2, capacity), [new(41, "A", 63), new(7, "B", second)]);
            if ((Settings.Accept(draft) != null) != (actual.Length == 0))
                throw new Exception("Parent diagnostics disagree with the complete draft.");
            return actual;
        }
        var both = Run(65, 2);
        if (both is not [{ Rule.Code: "RangeAttribute", Rule.Members: ["Capacity"], Keys: [] },
                         { Rule.Code: "RangeAttribute", Rule.Members: ["Allocated"], Keys: [41, 7] }] ||
            Run(65, 1) is not [{ Rule.Members: ["Capacity"], Keys: [] }] ||
            Run(64, 2) is not [{ Rule.Members: ["Allocated"], Keys: [41, 7] },
                               { Rule.Code: "Total", Rule.Members: ["Allocated", "Capacity"], Keys: [41, 7] }] ||
            Run(64, 1).Length != 0)
            throw new Exception("Capacity and allocation diagnostics must clear independently.");
    }
}
