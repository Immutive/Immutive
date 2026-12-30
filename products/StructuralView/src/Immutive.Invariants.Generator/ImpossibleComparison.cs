using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Invariants.Generator;

internal readonly struct IntegerBound(string? member, int minimum, int maximum)
{
    internal readonly string? Member = member;
    internal readonly int Min = minimum;
    internal readonly int Max = maximum;

    internal string Text => Member == null ? FormattableString.Invariant($"{Min}")
        : FormattableString.Invariant($"{Member} [{Min}, {Max}]");
}

// Check a single comparison against the exact property ranges used by the factory.
// Share only the same checked operands with the cross-rule analysis.
internal static class ImpossibleComparison
{
    private static readonly DiagnosticDescriptor Impossible = new("INV004", "Unsatisfiable integer comparison",
        "Rule '{0}' cannot pass: {1} {2} {3}. Check the comparison or the declared ranges.",
        "Invariants", DiagnosticSeverity.Info, true);

    internal static void Check(SourceProductionContext output, Compilation compilation,
        IMethodSymbol method, string[] names, Dictionary<string, (int Min, int Max)> ranges, ComparisonSet comparisons)
    {
        if (method.DeclaringSyntaxReferences.Length != 1 ||
            method.DeclaringSyntaxReferences[0].GetSyntax(output.CancellationToken) is not
                MethodDeclarationSyntax { ExpressionBody.Expression: { } body })
            return;
        while (body is ParenthesizedExpressionSyntax parentheses) body = parentheses.Expression;
        if (body is not BinaryExpressionSyntax expression ||
            compilation.GetSemanticModel(expression.SyntaxTree).GetOperation(expression, output.CancellationToken)
                is not IBinaryOperation { OperatorMethod: null, IsLifted: false } comparison)
            return;

        IntegerBound? Bounds(IOperation operand)
        {
            if (operand.Type?.SpecialType != SpecialType.System_Int32) return null;
            if (operand is IParameterReferenceOperation parameter &&
                SymbolEqualityComparer.Default.Equals(parameter.Parameter.ContainingSymbol, method))
            {
                var name = names[parameter.Parameter.Ordinal];
                if (!ranges.TryGetValue(name, out var range)) range = (int.MinValue, int.MaxValue);
                return new IntegerBound(name, range.Min, range.Max);
            }
            // A sibling generator can introduce a member that shadows a constant
            // imported with "using static". Only built-in type qualifiers are stable.
            if (operand.ConstantValue is { HasValue: true, Value: int n } &&
                operand.Syntax.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().All(name =>
                    name.Parent is MemberAccessExpressionSyntax { Expression: PredefinedTypeSyntax type } &&
                    type.Keyword.IsKind(SyntaxKind.IntKeyword) && name.Identifier.ValueText is "MinValue" or "MaxValue"))
                return new IntegerBound(null, n, n);
            return null;
        }

        if (Bounds(comparison.LeftOperand) is not { } left ||
            Bounds(comparison.RightOperand) is not { } right) return;

        // Use endpoints directly so strict comparisons work at both Int32 extremes.
        bool sameInput = comparison.LeftOperand is IParameterReferenceOperation x &&
            comparison.RightOperand is IParameterReferenceOperation y &&
            SymbolEqualityComparer.Default.Equals(x.Parameter, y.Parameter);
        bool impossible = comparison.OperatorKind switch
        {
            BinaryOperatorKind.LessThan => sameInput || left.Min >= right.Max,
            BinaryOperatorKind.LessThanOrEqual => left.Min > right.Max,
            BinaryOperatorKind.GreaterThan => sameInput || left.Max <= right.Min,
            BinaryOperatorKind.GreaterThanOrEqual => left.Max < right.Min,
            BinaryOperatorKind.Equals => left.Max < right.Min || right.Max < left.Min,
            BinaryOperatorKind.NotEquals => sameInput ||
                (left.Min == left.Max && right.Min == right.Max && left.Min == right.Min),
            _ => false
        };
        if (impossible)
            output.ReportDiagnostic(Diagnostic.Create(Impossible, expression.GetLocation(),
                method.Name, left.Text, expression.OperatorToken.Text, right.Text));
        else if (!sameInput && (left.Member != null || right.Member != null))
            comparisons.Add(left, right, comparison.OperatorKind, method.Name, expression);
    }
}
