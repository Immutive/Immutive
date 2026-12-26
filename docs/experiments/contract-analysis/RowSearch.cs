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
        var body = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.ValueText == (stock ? "Add" : "Accept")
                && m.Parent is RecordDeclarationSyntax owner &&
                owner.Identifier.ValueText == (stock ? "Book" : "Settings")).Single().Body!;
        var unsupported = new NotSupportedException("Recheck the row bounds, accumulation and parent call.");
        int index = stock ? 5 : 3; // reviewed position after the array, ID and accumulator checks
        if (guard.LengthFirst || body.Statements.Count != (stock ? 10 : 5) ||
            body.Statements[index] is not ForEachStatementSyntax { Statement: BlockSyntax loop } rows ||
            rows.Identifier.ValueText != (stock ? "line" : "row") ||
            rows.Expression.ToString() != (stock ? "draft.Lines" : "draft.Queues") ||
            loop.Statements.Count != (stock ? 3 : 2) ||
            loop.Statements[^2] is not IfStatementSyntax { Else: null, Statement: ReturnStatementSyntax } check)
            throw unsupported;

        var quantity = stock ? "line.Quantity" : "row.Slots";
        var patterns = check.Condition.DescendantNodesAndSelf().OfType<IsPatternExpressionSyntax>()
            .Where(p => p.Expression.ToString() == quantity).ToArray();
        if (patterns is not [{ Pattern: BinaryPatternSyntax {
                Right: RelationalPatternSyntax { Expression: LiteralExpressionSyntax { Token.Value: int cap } } } }] ||
            cap < 1 || (long)cap * guard.Limit > int.MaxValue)
            throw unsupported;
        string condition = (stock ? "" : "row is null || row.Id < 1 || !ids.Add(row.Id) || !ValidName(row.Name) || ")
            + $"{quantity} is < 1 or > {cap}";
        var sum = stock ? "totals[line.Product] = totals.GetValueOrDefault(line.Product) + line.Quantity;"
                        : "sum += row.Slots;";
        var call = stock ? "Allocation.TryCreate(p.OnHand, taken, quantity, out _, out _)"
                         : "Budget.TryCreate(p.Minimum, p.Capacity, sum, out var pool, out _)";
        if (!SyntaxFactory.AreEquivalent(check.Condition, SyntaxFactory.ParseExpression(condition)) ||
            !SyntaxFactory.AreEquivalent(loop.Statements[^1], SyntaxFactory.ParseStatement(sum)))
            throw unsupported;

        // These shapes are drift checks for the two adapters, not a proof of the loops.
        ExpressionSyntax applied;
        if (stock)
        {
            if (body.Statements[index + 2] is not ForEachVariableStatementSyntax { Statement: BlockSyntax
                    { Statements: [_, _, IfStatementSyntax { Condition: PrefixUnaryExpressionSyntax negation,
                        Statement: ReturnStatementSyntax }, _] } } ||
                !negation.IsKind(SyntaxKind.LogicalNotExpression))
                throw unsupported;
            applied = negation.Operand;
        }
        else if (body.Statements[index + 1] is ReturnStatementSyntax { Expression: ConditionalExpressionSyntax choice })
            applied = choice.Condition;
        else throw unsupported;
        if (!SyntaxFactory.AreEquivalent(applied, SyntaxFactory.ParseExpression(call)))
            throw unsupported;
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
