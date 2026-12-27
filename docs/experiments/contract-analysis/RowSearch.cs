using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// One pool or one SKU. The adapter fixes the aggregation shape. Only the
// declared parent rules, row limits and number of children drive the solver.
internal sealed record RowSearch(IntegerSource Parent, int MaxRows, int MaxUnits, bool Stock)
{
    internal sealed record Witness(int First, int Second, int[] Units);

    internal static RowSearch Read(bool stock, string source)
    {
        var business = Impact.Resource("Business.cs");
        var guard = ArrayGuard.Read(stock, source, stock ? business : null, out _);
        var parent = IntegerSource.Read(stock ? business : source, stock);
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        var unsupported = new NotSupportedException("Recheck the row bounds, accumulation and parent call.");
        BlockSyntax Method(string owner, string method)
        {
            var matches = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m =>
                m.Identifier.ValueText == method && m.Parent is TypeDeclarationSyntax type &&
                type.Identifier.ValueText == owner).ToArray();
            return matches is [{ Body: { } block }] ? block : throw unsupported;
        }

        // Drift checks for the reviewed adapters, not a proof of arbitrary loops.
        var commit = stock ? Method("Book", "Add") : Method("Settings", "Evaluate");
        int index = stock ? 5 : 2;
        if (guard.LengthFirst || commit.Statements.Count != (stock ? 10 : 5) ||
            commit.Statements[index] is not ForEachStatementSyntax { Statement: BlockSyntax loop } rows ||
            rows.Identifier.ValueText != (stock ? "line" : "row") ||
            rows.Expression.ToString() != (stock ? "draft.Lines" : "draft.Queues") ||
            loop.Statements.Count != 2 || !SyntaxFactory.AreEquivalent(loop.Statements[1],
                SyntaxFactory.ParseStatement(stock ?
                    "if (!totals.Include(line.Id, line.Product, line.Quantity)) return \"Use 1 to 100 units per line.\";" :
                    "check.Add(row.Id, row.Name, row.Slots);"))) throw unsupported;

        var collect = stock ? Method("LineTotals", "Include") : Method("QueueValidation", "Add");
        var check = stock ? Method("LineTotals", "Check") : Method("Inputs", "Check");
        var bounds = stock ? Method("LineTotals", "OutsideRange") : collect;
        var patterns = bounds.DescendantNodes().OfType<IsPatternExpressionSyntax>()
            .Where(p => p.Expression.ToString() == (stock ? "quantity" : "slots")).ToArray();
        if (patterns is not [{ Pattern: BinaryPatternSyntax {
                Right: RelationalPatternSyntax { Expression: LiteralExpressionSyntax { Token.Value: int cap } } } }] ||
            cap < 1 || (long)cap * guard.Limit > int.MaxValue) throw unsupported;
        static bool Matches(StatementSyntax actual, string expected) =>
            SyntaxFactory.AreEquivalent(actual, SyntaxFactory.ParseStatement(expected));

        if (stock)
        {
            if (bounds.Statements is not [var range] || !Matches(range, $"return quantity is < 1 or > {cap};") ||
                collect.Statements.Count != 3 ||
                !Matches(collect.Statements[0], "bool outside = OutsideRange(quantity);") ||
                !Matches(collect.Statements[1], """
                    if (product is int sku)
                    {
                        if (!totals.TryGetValue(sku, out var group)) group = ([], 0);
                        group.Keys.Add(key);
                        totals[sku] = (group.Keys, group.Quantity + (outside ? null : quantity));
                    }
                    """) || !Matches(collect.Statements[2], "return !outside;") ||
                !Matches(commit.Statements[7], """
                    foreach (var issue in totals.Check(products, this, (sku, units) => counts = counts.SetItem(sku, units)))
                        return issue.Message;
                    """) ||
                check.Statements is not [ForEachVariableStatementSyntax { Statement: BlockSyntax group } groups] ||
                groups.Expression.ToString() != "totals" || group.Statements.Count != 6 ||
                !Matches(group.Statements[0], "var p = products.Get(sku);") ||
                !Matches(group.Statements[1], "int taken = basis.Reserved.GetValueOrDefault(sku);") ||
                !Matches(group.Statements[3], """
                    if (p != null)
                    {
                        if (group.Quantity is not int quantity) continue;
                        if (Allocation.TryCreate(p.OnHand, taken, quantity, out _, out rules))
                        {
                            reserve?.Invoke(sku, taken + quantity);
                            continue;
                        }
                    }
                    """)) throw unsupported;
        }
        else
        {
            var finish = Method("QueueValidation", "Finish");
            if (collect.Statements.Count != 5 || !Matches(collect.Statements[2], $$"""
                    if (slots is < 1 or > {{cap}})
                    {
                        (issues ??= []).Add(new("Slots", Slots(key), slots));
                        sum = null;
                        return;
                    }
                    """) || !Matches(collect.Statements[3], "sum += slots;") ||
                !Matches(commit.Statements[1], "var check = new QueueValidation(p.Minimum, p.Capacity, draft.Queues.Length);") ||
                !Matches(commit.Statements[3], "var (pool, issues) = check.Finish();") ||
                !Matches(commit.Statements[4], "return pool is null ? (null, issues) : (new Settings(pool, new(draft.Queues)), issues);") ||
                finish.Statements is not [var input, var apply, ForEachStatementSyntax, ReturnStatementSyntax] ||
                !Matches(input, "var input = new Inputs(minimum, capacity, sum);") ||
                !Matches(apply, "var (pool, rules) = checkPool is null ? input.Check() : checkPool(input);") ||
                check.Statements is not [var create, var result] ||
                !Matches(create, "Budget.TryCreate(Minimum ?? -1, Capacity ?? -1, Total ?? -1, out var pool, out var rules);") ||
                !Matches(result, "return (pool, rules);")) throw unsupported;
        }
        return new(parent, guard.Limit, cap, stock);
    }

    internal Witness? Find(int count)
    {
        // Enumerating all subsets is exponential. This cap is local to the experiment.
        if (count is < 1 or > 4 || count > MaxRows) throw new ArgumentOutOfRangeException(nameof(count));
        var target = Parent.Clauses.Single(c => c.Label == "Fits");
        var isolated = Parent.Clauses.Select(c =>
            ReferenceEquals(c, target) ? $"(not {c.Expression})" : c.Expression);
        var parameters = string.Join(' ', Parent.Axes.Select(axis => $"({axis} Int)"));
        string[] rows = [.. Enumerable.Range(1, count).Select(i => $"q{i}")];
        using var solver = new Solver();
        solver.Run($"""
            (set-option :timeout 2000)
            (define-fun add32 ((l Int) (r Int)) Int
                (- (mod (+ l r 2147483648) 4294967296) 2147483648))
            (declare-const x Int) (declare-const y Int)
            (assert (and (<= 0 x 2147483647) (<= 0 y 2147483647)))
            (define-fun valid ({parameters}) Bool {Parent.Formula})
            (define-fun isolated ({parameters}) Bool (and {string.Join(' ', isolated)}))
            """);
        if (Stock)
            solver.Run($"(assert (and (<= 1 y {MaxUnits}) (valid x 0 y)))"); // an earlier order
        foreach (var q in rows)
            solver.Run($"(declare-const {q} Int) (assert (and (<= 1 {q} {MaxUnits}) (valid x y {q})))");

        // Every nonempty proper subset must be accepted. A singleton cannot
        // both pass by itself and break the parent, even for a one-row search.
        for (int mask = 1; mask < (1 << count) - 1; mask++)
        {
            var subset = rows.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
            if (subset.Length > 1) solver.Run($"(assert (valid x y (+ {string.Join(' ', subset)})))");
        }
        string total = count == 1 ? rows[0] : $"(+ {string.Join(' ', rows)})";
        var values = solver.Values($"(isolated x y {total})", ["x", "y", .. rows]);
        return values == null ? null : new(values[0], values[1], values[2..]);
    }
}
