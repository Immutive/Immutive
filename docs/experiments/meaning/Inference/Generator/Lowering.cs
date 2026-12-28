using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Optional so the original linear lookup remains available for comparison.
internal sealed class SymbolIndex
{
    public readonly Dictionary<ISymbol, Formula> Methods = new(SymbolEqualityComparer.Default);
    public readonly Dictionary<ISymbol, int> Fields = new(SymbolEqualityComparer.Default);

    public SymbolIndex(Formula[] nodes, IPropertySymbol[] inputs)
    {
        foreach (var n in nodes) Methods.Add(n.Method, n);
        for (int i = 0; i < inputs.Length; i++) Fields.Add(inputs[i], i);
    }
}

// Lower a deliberately small total language. Never copy unchecked source text into the
// cache. In particular, an unrecognised read is NOT a constant.
internal sealed class Lowering(SemanticModel model, Formula current, Formula[] nodes, IPropertySymbol[] inputs,
    SymbolIndex? lookup = null)
{
    private ulong called;
    private readonly Dictionary<ISymbol, string> locals = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ISymbol> counters = new(SymbolEqualityComparer.Default);
    private bool IsInput(ExpressionSyntax s) => s is IdentifierNameSyntax &&
        SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(s).Symbol, current.Method.Parameters[0]);

    internal string Body() => current.Syntax switch
    {
        { ExpressionBody.Expression: var expr } => "=> " + Expr(expr) + ";",
        { Body: { } block } => Statement(block),
        _ => throw new Rejected(current.Syntax, "A formula needs a body.")
    };

    // C# 14 allows an extension operator true on an otherwise ordinary value.
    // Testing only the spelling of the expression would miss that implicit call.
    private string Condition(ExpressionSyntax e) =>
        model.GetTypeInfo(e).Type?.SpecialType == SpecialType.System_Boolean
            ? Expr(e) : throw new Rejected(e, "Conditions must be built-in bool.");

    private string Expr(ExpressionSyntax e)
    {
        var op = model.GetOperation(e);
        var type = model.GetTypeInfo(e);
        if (model.GetConversion(e).IsUserDefined ||
            (!DeriveGenerator.Scalar(type.Type) && type.Type is not INamedTypeSymbol { IsTupleType: true }))
            throw new Rejected(e, "Expected a built-in int, bool or pair.");
        switch (e)
        {
            case LiteralExpressionSyntax l when l.Token.Value is int i:
                return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            case LiteralExpressionSyntax l when l.Token.Value is bool b:
                return b ? "true" : "false";
            case IdentifierNameSyntax when op is ILocalReferenceOperation local && locals.TryGetValue(local.Local, out var name):
                return name;
            case ParenthesizedExpressionSyntax p:
                return "(" + Expr(p.Expression) + ")";
            case TupleExpressionSyntax t when t.Arguments.Count == 2:
                return $"({Expr(t.Arguments[0].Expression)}, {Expr(t.Arguments[1].Expression)})";
            case ConditionalExpressionSyntax q:
                return $"({Condition(q.Condition)} ? {Expr(q.WhenTrue)} : {Expr(q.WhenFalse)})";
            case BinaryExpressionSyntax b when op is IBinaryOperation { OperatorMethod: null, IsChecked: false } &&
                b.OperatorToken.Text is "+" or "-" or "*" or "==" or "!=" or "<" or "<=" or ">" or ">="
                    or "&&" or "||" or "&" or "|" or "^" or "<<" or ">>":
                return $"({Expr(b.Left)} {b.OperatorToken.Text} {Expr(b.Right)})";
            case PrefixUnaryExpressionSyntax u when op is IUnaryOperation { OperatorMethod: null, IsChecked: false } &&
                u.OperatorToken.Text is "!" or "~" or "-" or "+":
                return $"({u.OperatorToken.Text} {Expr(u.Operand)})";
            case MemberAccessExpressionSyntax m when IsInput(m.Expression) && op is IPropertyReferenceOperation property:
                int index = lookup == null
                    ? Array.FindIndex(inputs, p => SymbolEqualityComparer.Default.Equals(p, property.Property))
                    : lookup.Fields.GetValueOrDefault(property.Property, -1);
                if (index < 0) break;
                ulong bit = 1UL << index;
                current.Inputs |= bit;
                return $"__Read(__source.@{property.Property.Name}, {bit}UL, ref seen)";
            case InvocationExpressionSyntax call when op is IInvocationOperation invocation &&
                call.Expression is IdentifierNameSyntax && call.ArgumentList.Arguments is [var arg] && IsInput(arg.Expression):
                var node = lookup == null
                    ? Array.Find(nodes, n => SymbolEqualityComparer.Default.Equals(n.Method, invocation.TargetMethod))
                    : lookup.Methods.GetValueOrDefault(invocation.TargetMethod);
                if (node is null) break;
                if (lookup == null ? !current.Calls.Contains(node) : (called & node.Bit) == 0)
                {
                    current.Calls.Add(node);
                    called |= node.Bit;
                }
                return $"__Read(this.@{node.Name}, {node.Bit}UL, ref seen)";
        }
        throw new Rejected(e, "Use positional input properties, built-in total operations or another formula on the same input.");
    }

    // Strip the recurrence and retain the decisions controlling its trip count.
    // No speculative execution of the body. Unknown control flow gets no cost credit.
    internal string? Estimate()
    {
        if (current.Syntax.Body is not { } body) return null;
        long iterations = 0;
        var guards = new List<string>();
        foreach (var statement in body.Statements)
        {
            switch (statement)
            {
                case LocalDeclarationStatementSyntax or ExpressionStatementSyntax:
                    break;
                case IfStatementSyntax { Else: null, Statement: ReturnStatementSyntax } test
                    when !test.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                        .Any(i => model.GetSymbolInfo(i).Symbol is ILocalSymbol):
                    guards.Add($"({Condition(test.Condition)}) ? {iterations}L : ");
                    break;
                case ForStatementSyntax { Condition: BinaryExpressionSyntax
                        { Right: LiteralExpressionSyntax { Token.Value: int count } } } loop
                    when !loop.DescendantNodes().OfType<ReturnStatementSyntax>().Any():
                    iterations += count;
                    break;
                case ReturnStatementSyntax:
                    return iterations == 0 ? null : string.Concat(guards) + $"{iterations}L";
                default: return null;
            }
        }
        return null;
    }

    private string Statement(StatementSyntax s, bool loop = false)
    {
        switch (s)
        {
            case BlockSyntax block:
                return "{\n" + string.Join("\n", block.Statements.Select(x => Statement(x, loop))) + "\n}";
            case ReturnStatementSyntax { Expression: { } result }:
                return $"return {Expr(result)};";
            case IfStatementSyntax test:
                return $"if ({Condition(test.Condition)}) {Statement(test.Statement, loop)}" +
                    (test.Else == null ? "" : $" else {Statement(test.Else.Statement, loop)}");
            case LocalDeclarationStatementSyntax { Declaration.Variables: [var v], Modifiers.Count: 0, UsingKeyword.RawKind: 0 }
                    when v.Initializer != null && model.GetDeclaredSymbol(v) is ILocalSymbol local &&
                    DeriveGenerator.Scalar(local.Type) && local.RefKind == RefKind.None:
                string name = $"local{locals.Count}";
                locals.Add(local, name);
                return $"{local.Type.ToDisplayString()} {name} = {Expr(v.Initializer.Value)};";
            case ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax a }
                    when a.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
                    model.GetOperation(a.Left) is ILocalReferenceOperation lhs && !counters.Contains(lhs.Local) &&
                    locals.TryGetValue(lhs.Local, out var target):
                return $"{target} = {Expr(a.Right)};";
            case ForStatementSyntax { Declaration.Variables: [var index], Condition: BinaryExpressionSyntax test,
                Incrementors: [PostfixUnaryExpressionSyntax inc] } f when !loop &&
                index.Initializer?.Value is LiteralExpressionSyntax { Token.Value: 0 } &&
                model.GetDeclaredSymbol(index) is ILocalSymbol { Type.SpecialType: SpecialType.System_Int32 } counter &&
                test.IsKind(SyntaxKind.LessThanExpression) && test.Right is LiteralExpressionSyntax { Token.Value: int count } &&
                count is > 0 and <= 1_000_000 && inc.IsKind(SyntaxKind.PostIncrementExpression) &&
                test.Left is IdentifierNameSyntax && inc.Operand is IdentifierNameSyntax &&
                SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(inc.Operand).Symbol, counter) &&
                SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(test.Left).Symbol, counter):
                string k = $"local{locals.Count}";
                locals.Add(counter, k);
                counters.Add(counter);
                return $"for (int {k} = 0; {k} < {count}; {k}++) {Statement(f.Statement, true)}";
        }
        throw new Rejected(s, "Expected locals, if, return or a bounded for (int i = 0; i < literal; i++).");
    }
}
