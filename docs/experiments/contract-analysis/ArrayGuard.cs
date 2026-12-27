using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Only the stored pool check and two array predicates in the application
// fixtures. The earlier order checks remain assumptions of the prefix model.
internal sealed record ArrayGuard(int Limit, bool LengthFirst)
{
    private static readonly MetadataReference[] References = new[] {
        typeof(object).Assembly, typeof(ImmutableArray<>).Assembly, System.Reflection.Assembly.Load("System.Runtime")
    }.Select(a => MetadataReference.CreateFromFile(a.Location)).ToArray();

    internal static ArrayGuard Read(bool order, string source, string? orders, out (SyntaxNode Left, SyntaxNode Right, SyntaxNode Bound) parts)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var draftTree = orders == null ? tree : CSharpSyntaxTree.ParseText(orders);
        var compilation = CSharpCompilation.Create("Guards", orders == null ? [tree] : [tree, draftTree], References);
        var model = compilation.GetSemanticModel(tree);
        var root = tree.GetRoot();
        var draft = draftTree.GetRoot().DescendantNodes().OfType<RecordDeclarationSyntax>()
            .Where(t => t.Identifier.ValueText == "Draft").ToArray();
        // The application returns a rejection and its reasons together. The standalone
        // pool binding fixtures below still have a direct Accept method.
        bool detailed = !order && root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Any(m => m.Identifier.ValueText == "Evaluate" && m.Parent is RecordDeclarationSyntax { Identifier.ValueText: "Settings" });
        string owner = order ? "Book" : "Settings", method = order ? "Add" : detailed ? "Evaluate" : "Accept";
        var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.ValueText == method && m.Parent is RecordDeclarationSyntax r &&
                r.Identifier.ValueText == owner).ToArray();
        var unsupported = new NotSupportedException($"Unrecognized {owner}.{method} array guard.");
        if (root.ContainsDirectives || draftTree.GetRoot().ContainsDirectives ||
            draft is not [{ Members.Count: 0, ParameterList: not null, BaseList: null } definition] ||
            !definition.Modifiers.Any(SyntaxKind.SealedKeyword) || definition.Modifiers.Any(SyntaxKind.PartialKeyword) ||
            methods is not [{ Body: { } body } declaration] || model.GetDeclaredSymbol(declaration) is not { } symbol)
            throw unsupported;
        if (detailed)
        {
            var entry = declaration.Parent!.ChildNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == "Accept").ToArray();
            if (entry is not [var accept] || !SyntaxFactory.AreEquivalent(accept,
                SyntaxFactory.ParseMemberDeclaration("public static Settings? Accept(Draft? draft) => Evaluate(draft).Value;")))
                throw unsupported;
        }
        var draftType = compilation.GetSemanticModel(draftTree).GetDeclaredSymbol(definition);
        if (draftType?.TypeKind != TypeKind.Class || draftType.DeclaringSyntaxReferences.Length != 1)
            throw unsupported;
        int index = order ? 2 : 0;
        if (body.Statements.Count <= index || body.Statements[index] is not IfStatementSyntax {
                Else: null, Statement: ReturnStatementSyntax { Expression: { } result } } check ||
            !(order ? result is LiteralExpressionSyntax { Token.Value: string { Length: > 0 } } :
                detailed ? result is TupleExpressionSyntax { Arguments: [var first, _] } &&
                    first.Expression.IsKind(SyntaxKind.NullLiteralExpression) :
                    result.IsKind(SyntaxKind.NullLiteralExpression)) ||
            model.GetDiagnostics(check.Condition.Span).Any(d => d.Severity == DiagnosticSeverity.Error))
            throw unsupported;

        if (order && (!SyntaxFactory.AreEquivalent(body.Statements[0], SyntaxFactory.ParseStatement("result = this;")) ||
            body.Statements[1] is not IfStatementSyntax { Else: null, Statement: ReturnStatementSyntax
                { Expression: LiteralExpressionSyntax { Token.Value: string { Length: > 0 } } } } prior ||
            !SyntaxFactory.AreEquivalent(prior.Condition,
                SyntaxFactory.ParseExpression("id <= 0 || Orders.ContainsKey(id) || !ValidCustomer(draft.Customer)"))))
            throw unsupported;

        if (model.GetOperation(check.Condition) is not IBinaryOperation
            { OperatorKind: BinaryOperatorKind.ConditionalOr, OperatorMethod: null, IsLifted: false } test)
            throw unsupported;
        var left = test.LeftOperand;
        if (!order)
        {
            if (left is not IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalOr,
                    OperatorMethod: null, IsLifted: false } priorCheck ||
                !StoredPool(priorCheck.LeftOperand))
                throw unsupported;
            left = priorCheck.RightOperand;
        }
        bool lengthFirst = left is IBinaryOperation;
        var (length, empty) = lengthFirst ? (left, test.RightOperand) : (test.RightOperand, left);
        if (length is not IBinaryOperation { OperatorKind: BinaryOperatorKind.GreaterThan, OperatorMethod: null,
                IsLifted: false, RightOperand: IFieldReferenceOperation { Field: { IsConst: true, ConstantValue: int limit } field } } bound ||
            limit <= 0 || !SymbolEqualityComparer.Default.Equals(field.ContainingType, symbol.ContainingType) ||
            field.DeclaringSyntaxReferences is not [var reference] || reference.SyntaxTree != tree ||
            reference.GetSyntax() is not VariableDeclaratorSyntax { Initializer.Value: { } initializer } ||
            !Member(empty, "IsDefaultOrEmpty") || !Member(bound.LeftOperand, "Length"))
            throw unsupported;
        parts = (left.Syntax, test.RightOperand.Syntax, initializer);
        return new(limit, lengthFirst);

        // The sealed positional record above has no base or declared members.
        // A property supplied by an extension may run arbitrary code.
        bool StoredPool(IOperation check) =>
            SyntaxFactory.AreEquivalent(check.Syntax, SyntaxFactory.ParseExpression("draft?.Pool is not { } p")) &&
            check is IIsPatternOperation { Value: IConditionalAccessOperation {
                Operation: IParameterReferenceOperation { Parameter: var receiver },
                WhenNotNull: IPropertyReferenceOperation { Instance: IConditionalAccessInstanceOperation,
                    Property: var pool } } } &&
            SymbolEqualityComparer.Default.Equals(receiver.Type, draftType) &&
            SymbolEqualityComparer.Default.Equals(pool.ContainingType, draftType) &&
            pool.DeclaringSyntaxReferences is [var origin] && origin.GetSyntax() is ParameterSyntax &&
            pool.Type.TypeKind == TypeKind.Class &&
            SymbolEqualityComparer.Default.Equals(pool.Type, compilation.GetTypeByMetadataName("ConfigurationEditor.Limits"));

        bool Member(IOperation op, string name) =>
            op is IPropertyReferenceOperation { Instance: IPropertyReferenceOperation {
                Instance: IParameterReferenceOperation { Parameter: { Name: "draft", RefKind: RefKind.None } parameter },
                Property: var array }, Property: var property } &&
            SymbolEqualityComparer.Default.Equals(parameter.Type, draftType) &&
            SymbolEqualityComparer.Default.Equals(array.ContainingType, draftType) &&
            array.Name == (order ? "Lines" : "Queues") && property.Name == name &&
            property.ContainingAssembly.Identity.ToString() == typeof(ImmutableArray<>).Assembly.FullName &&
            SymbolEqualityComparer.Default.Equals(property.ContainingType.OriginalDefinition,
                compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableArray`1"));
    }

    internal static (ArrayGuard Current, ArrayGuard Swapped) Check(bool order)
    {
        string source = Impact.Resource(order ? "Ledger.cs" : "Model.cs");
        string? orders = order ? Impact.Resource("Business.cs") : null;
        var current = Read(order, source, orders, out var parts);
        string Change(string conditions) => source[..parts.Left.SpanStart] + conditions + source[parts.Right.Span.End..];
        var swapped = Read(order, Change($"{parts.Right} || {parts.Left}"), orders, out _);
        if (swapped != (current with { LengthFirst = !current.LengthFirst }))
            throw new Exception("Missed guard-order change.");

        int changed = current.Limit == 1 ? 2 : current.Limit - 1;
        string newLimit = source[..parts.Bound.SpanStart] + changed + source[parts.Bound.Span.End..];
        if (Read(order, newLimit, orders, out _) != (current with { Limit = changed }))
            throw new Exception("Missed a changed row limit.");

        void Reject(string edited, string? editedOrders)
        {
            try { Read(order, edited, editedOrders, out _); }
            catch (NotSupportedException) { return; }
            throw new Exception("Accepted unsupported guard.");
        }
        var (empty, length) = current.LengthFirst ? (parts.Right, parts.Left) : (parts.Left, parts.Right);
        Reject(Change($"{empty} | {length}"), orders);
        Reject(Change($"{empty} || {empty} || {length}"), orders);
        Reject(Change($"{empty} || {length.ToString().Replace(">", ">=")}"), orders);
        Reject(Change($"{empty.ToString().Replace("IsDefaultOrEmpty", "IsEmpty")} || {length}"), orders);
        // Same property names, different contract: no inference from spelling alone.
        string fake = (orders ?? source).Replace("ImmutableArray<", "Other<") +
            "\npublic struct Other<T> { public bool IsDefaultOrEmpty => false; public int Length => 1; }";
        Reject(order ? source : fake, order ? fake : null);
        Console.WriteLine($"Read guard for {current.Limit} rows, order and limit changes detected, five unsupported changes rejected.");
        if (!order) CheckPool(edited => Reject(edited, null));
        return (current, swapped);
    }

    // Run each variant before checking support, so a compiler error cannot
    // masquerade as successful rejection of an unsupported binding.
    private static void CheckPool(Action<string> reject)
    {
        const string direct = """
            using System.Collections.Immutable;
            namespace ConfigurationEditor;
            public sealed record Limits(int Minimum, int Capacity);
            public sealed record Draft(Limits Pool, ImmutableArray<int> Queues);
            public sealed record Settings
            {
                const int MaxRows = 32;
                public static Settings? Accept(Draft? draft)
                {
                    if (draft?.Pool is not { } p || draft.Queues.IsDefaultOrEmpty || draft.Queues.Length > MaxRows) return null;
                    return new();
                }
            }
            public static class Replay
            {
                public static bool Accept(bool missing, bool absent) =>
                    Settings.Accept(missing ? null : new Draft(absent ? default : new(1, 1), [1])) != null;
            }
            """;
        string extension = direct.Replace("Limits Pool,", "Limits Raw,") + """

            public static class Access
            {
                extension(Draft draft)
                {
                    public Limits Pool => draft.Raw ?? throw new System.InvalidOperationException("Missing pool");
                }
            }
            """;
        string value = direct.Replace("sealed record Limits(", "readonly record struct Limits(");
        string other = direct.Replace("Draft(Limits Pool,", "Draft(Other.Limits Pool,") +
            "\npublic static class Other { public sealed record Limits(int Minimum, int Capacity); }";

        foreach (var (code, expected) in new[] { (direct, "reject"), (extension, "throw"), (value, "pass"), (other, "reject") })
        {
            var accept = IntegerSource.CompileReplay<Func<bool, bool, bool>>(code, "ConfigurationEditor.Replay",
                "System.Collections.Immutable.dll");
            if (accept(true, true) || !accept(false, false))
                throw new Exception("Unexpected draft presence decision.");
            string actual;
            try { actual = accept(false, true) ? "pass" : "reject"; }
            catch (InvalidOperationException e) when (e.Message == "Missing pool") { actual = "throw"; }
            if (actual != expected) throw new Exception($"Expected {expected} for the default pool, got {actual}.");
            if (code == direct) Read(false, direct, null, out _);
            else reject(code);
        }
        Console.WriteLine("Pool: 12 C# decisions matched, extension, value type and unrelated type unsupported.");
    }
}
