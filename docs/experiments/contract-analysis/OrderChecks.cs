using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Finite comparison for two known, repository-owned versions of Book.Add.
// The SMT prefix in Presence still treats the customer predicate as an input.
internal static class OrderChecks
{
    private const string Identity = "Enter a customer name of up to 60 characters without outer spaces.";
    private const string Count = "Use 1 to 100 lines.";
    private const int MaxRows = 100;
    private enum Result { Accepted, IdOrCustomerError, CountError, NullReference }

    // ValidName describes the fixture independently of the parsed helper.
    private sealed record Sample(long Id, bool Occupied, bool Missing, string? Name, bool ValidName, int Rows)
    {
        internal Result Expected(int customerLimit)
        {
            if (Id <= 0 || Occupied) return Result.IdOrCustomerError;
            if (Missing) return Result.NullReference;
            if (!ValidName || Name!.Length > customerLimit) return Result.IdOrCustomerError;
            // All lines have distinct SKUs, sufficient stock and one unit each.
            return Rows is >= 1 and <= MaxRows ? Result.Accepted : Result.CountError;
        }

        internal Result Observe(Presence.Add add)
        {
            int?[]? units = Rows < 0 ? null : [.. Enumerable.Repeat<int?>(1, Rows)];
            try
            {
                return add(Id, Missing, Name, units, occupied: Occupied) switch
                {
                    null => Result.Accepted,
                    Identity => Result.IdOrCustomerError,
                    Count => Result.CountError,
                    var message => throw new Exception($"Unexpected first error: {message}")
                };
            }
            catch (NullReferenceException) { return Result.NullReference; }
        }
    }

    private static IEnumerable<Sample> Inputs()
    {
        (string? Text, bool Valid)[] names = [
            ("A", true), ("注文", true), (new('x', 60), true), (new('x', 61), true),
            (null, false), ("", false), (" A", false), ("A ", false), ("A\tB", false), ("\ud800", false)
        ];
        foreach (var (id, occupied) in new[] { (0L, false), (1L, true), (2L, false) })
        {
            yield return new(id, occupied, true, null, false, -1);
            foreach (var (text, valid) in names)
            foreach (int rows in new[] { -1, 0, 1, 100, 101 })
                yield return new(id, occupied, false, text, valid, rows);
        }
    }

    // The array reader checks the ordered disjunction and the exact prior expression.
    // Resolve its targets in the SAME compilation used for the generated replay.
    private static int? CustomerLimit(Compilation compilation)
    {
        if (compilation.GetTypeByMetadataName("BusinessDataManagement.Book") is not { } book ||
            compilation.GetTypeByMetadataName("BusinessDataManagement.Draft") is not { } draft ||
            book.GetMembers("Add") is not [IMethodSymbol { Parameters: [_, var id, var input, _] } add] ||
            id.Type.SpecialType != SpecialType.System_Int64 ||
            !SymbolEqualityComparer.Default.Equals(input.Type, draft) ||
            add.DeclaringSyntaxReferences is not [var origin] ||
            origin.GetSyntax() is not MethodDeclarationSyntax { Body.Statements: [_, IfStatementSyntax prior, ..] } ||
            book.GetMembers("ValidCustomer") is not [IMethodSymbol { IsStatic: true, Parameters: [var name] } helper] ||
            name.Type.SpecialType != SpecialType.System_String ||
            helper.DeclaringSyntaxReferences is not [var declaration] ||
            declaration.GetSyntax() is not MethodDeclarationSyntax { ExpressionBody.Expression: { } body })
            return null;

        var model = compilation.GetSemanticModel(origin.SyntaxTree);
        var calls = prior.Condition.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(c => model.GetOperation(c)).ToArray();
        if (calls is not [
            IInvocationOperation { Instance: IPropertyReferenceOperation orders, TargetMethod: var contains },
            IInvocationOperation { TargetMethod: var target, Arguments: [{ Value: IPropertyReferenceOperation customer }] }] ||
            !SymbolEqualityComparer.Default.Equals(target, helper) ||
            !Stored(orders.Property, book) || !Stored(customer.Property, draft) ||
            !SymbolEqualityComparer.Default.Equals(contains.ContainingType.OriginalDefinition,
                compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableSortedDictionary`2")) ||
            contains.Parameters is not [{ Type.SpecialType: SpecialType.System_Int64 }])
            return null;

        // Bound the supported change to one integer, not arbitrary C# expressions.
        var limits = body.DescendantNodes().OfType<RelationalPatternSyntax>()
            .Where(p => p.OperatorToken.IsKind(SyntaxKind.LessThanEqualsToken)).ToArray();
        if (limits is not [{ Expression: LiteralExpressionSyntax { Token.Value: int limit } }] || limit <= 0)
            return null;
        var expected = SyntaxFactory.ParseExpression(
            $"name is {{ Length: > 0 and <= {limit} }} && name == name.Trim() && !name.Any(char.IsControl) && " +
            "System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(name)) == name");
        return SyntaxFactory.AreEquivalent(body, expected) ? limit : null;

        static bool Stored(IPropertySymbol property, INamedTypeSymbol type) =>
            SymbolEqualityComparer.Default.Equals(property.ContainingType, type) &&
            property.DeclaringSyntaxReferences is [var syntax] && syntax.GetSyntax() is ParameterSyntax;
    }

    private static (Presence.Add Add, int? Limit) Read(string ledger)
    {
        if (ArrayGuard.Read(true, ledger, Impact.Resource("Business.cs"), out _) != new ArrayGuard(MaxRows, false))
            throw new NotSupportedException("Recheck row bounds and short-circuit order.");
        int? limit = null;
        var replay = Presence.Order(ledger, compilation => limit = CustomerLimit(compilation));
        return (replay, limit);
    }

    // Construct the shortest distinguishing ASCII name from two recognized bounds.
    // Book.Empty, a fresh positive ID and valid distinct lines belong to the adapter.
    // This finite search makes no claim about other strings or other program changes.
    private static (int Length, int Lost, int Gained, int Reasons)? Generate(
        (Presence.Add Add, int? Limit) before, (Presence.Add Add, int? Limit) after)
    {
        if (before.Limit is not int left || after.Limit is not int right)
            throw new NotSupportedException("Unknown customer predicate.");
        if (left == right) return null;
        if (Math.Min(left, right) >= 4096)
            throw new NotSupportedException("Name would exceed the experiment's allocation budget.");
        string name = new('x', Math.Min(left, right) + 1);
        int lost = 0, gained = 0, reasons = 0;
        foreach (int rows in new[] { -1, 0, 1, MaxRows, MaxRows + 1 })
        {
            var sample = new Sample(1, false, false, name, true, rows);
            var oldResult = sample.Observe(before.Add);
            var newResult = sample.Observe(after.Add);
            if (oldResult != sample.Expected(left) || newResult != sample.Expected(right) || oldResult == newResult)
                throw new InvalidOperationException($"Boundary replay failed at length {name.Length}, rows {rows}.");
            if (oldResult == Result.Accepted) lost++;
            else if (newResult == Result.Accepted) gained++;
            else reasons++;
            string shape = rows < 0 ? "default" : rows.ToString();
            Console.WriteLine($"Generated ID {sample.Id}, 'x' x {name.Length}, rows {shape}: {oldResult} -> {newResult}");
        }
        Console.WriteLine($"Generated name length {name.Length} ({left} -> {right}): " +
            $"{lost} lost, {gained} gained, {reasons} changed first errors.");
        return (name.Length, lost, gained, reasons);
    }

    internal static void Automatic()
    {
        var ledger = Impact.Resource("Ledger.cs");
        var current = Read(ledger);
        var tighter = Read(Impact.ReplaceOnce(ledger, "<= 60", "<= 59"));
        var smaller = Read(Impact.ReplaceOnce(ledger, "<= 60", "<= 36"));
        if (Generate(current, tighter) != (60, 2, 0, 3) || Generate(smaller, current) != (37, 0, 2, 3) ||
            Generate(current, current) != null)
            throw new Exception("Generated order boundary mismatch.");
        var unsupported = Read(Impact.ReplaceOnce(ledger, "name is { Length:", "name != \"X\" && name is { Length:"));
        try { Generate(current, unsupported); throw new Exception("Unknown predicate accepted."); }
        catch (NotSupportedException) when (unsupported.Limit == null) { }
    }

    internal static void Run()
    {
        var ledger = Impact.Resource("Ledger.cs");
        var (before, original) = Read(ledger);
        var (after, changed) = Read(Impact.ReplaceOnce(ledger, "<= 60", "<= 59"));
        if (original != 60 || changed != 59) throw new Exception("Customer bound not recognized.");

        int total = 0, lost = 0, reasons = 0;
        foreach (var sample in Inputs())
        {
            var left = sample.Observe(before);
            var right = sample.Observe(after);
            if (left != sample.Expected(60) || right != sample.Expected(59))
                throw new Exception($"First failure mismatch for {sample}: {left} -> {right}.");
            total++;
            if (left == right) continue;
            if (left == Result.Accepted && right == Result.IdOrCustomerError) lost++;
            else if (left == Result.CountError && right == Result.IdOrCustomerError) reasons++;
            else throw new Exception("Unexpected change.");
            string rows = sample.Rows < 0 ? "default" : sample.Rows.ToString();
            Console.WriteLine($"Name length {sample.Name!.Length}, rows {rows}: {left} -> {right}");
        }
        if ((total, lost, reasons) != (153, 2, 3)) throw new Exception("Order coverage changed.");
        Console.WriteLine($"{total} paired inputs: {lost} newly rejected, {reasons} first errors changed.");

        if (before(1L << 32, false, "A", [1]) != null ||
            before(long.MaxValue, true, null, null, occupied: true) != Identity ||
            before(2, false, "A", [null]) != "Each line needs a unique number.")
            throw new Exception("ID narrowing or unexpected result after row-count checks.");

        // Same condition text, different callee or implementation. Both compile
        // and execute; neither may be used to infer a supported customer bound.
        var shadow = Impact.ReplaceOnce(ledger, "var keys = new HashSet<int>(draft.Lines.Length);",
            "bool ValidCustomer(string? name) => name != \"X\" && Book.ValidCustomer(name); var keys = new HashSet<int>(draft.Lines.Length);");
        var extra = Impact.ReplaceOnce(ledger, "name is { Length:", "name != \"X\" && name is { Length:");
        foreach (string variant in new[] { shadow, extra })
        {
            var (run, limit) = Read(variant);
            if (limit != null || before(2, false, "X", []) != Count || run(2, false, "X", []) != Identity)
                throw new Exception("An unsupported predicate was treated as equivalent.");
        }
        Console.WriteLine("Two changed predicates replayed and excluded from bound inference.");

        // Boolean acceptance alone cannot distinguish swapped diagnostics.
        var swapped = Impact.ReplaceOnce(ledger, Identity, "TEMP_MESSAGE");
        swapped = Impact.ReplaceOnce(Impact.ReplaceOnce(swapped, Count, Identity), "TEMP_MESSAGE", Count);
        var (messages, sameLimit) = Read(swapped);
        if (sameLimit != original || messages(2, false, "A", []) != Identity ||
            messages(2, false, "", []) != Count)
            throw new Exception("Swapped diagnostics did not reproduce.");
    }
}
