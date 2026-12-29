using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Invariants.Generator;

// Check a single comparison against the exact property ranges used by the factory.
// No inference across rules, conversions, nullable inputs or user-defined operators.
internal static class ImpossibleComparison
{
    private static readonly DiagnosticDescriptor Impossible = new("INV004", "Unsatisfiable integer comparison",
        "Rule '{0}' cannot pass: {1} {2} {3}. Check the comparison or the declared ranges.",
        "Invariants", DiagnosticSeverity.Info, true);

    internal static void Check(SourceProductionContext output, Compilation compilation,
        IMethodSymbol method, string[] names, Dictionary<string, (int Min, int Max)> ranges)
    {
        if (method.DeclaringSyntaxReferences.Length != 1 ||
            method.DeclaringSyntaxReferences[0].GetSyntax(output.CancellationToken) is not
                MethodDeclarationSyntax { ExpressionBody.Expression: BinaryExpressionSyntax expression } ||
            compilation.GetSemanticModel(expression.SyntaxTree).GetOperation(expression, output.CancellationToken)
                is not IBinaryOperation { OperatorMethod: null, IsLifted: false } comparison)
            return;

        (int Min, int Max, string Text)? Bounds(IOperation operand)
        {
            if (operand.Type?.SpecialType != SpecialType.System_Int32) return null;
            if (operand is IParameterReferenceOperation parameter &&
                SymbolEqualityComparer.Default.Equals(parameter.Parameter.ContainingSymbol, method))
            {
                var name = names[parameter.Parameter.Ordinal];
                if (!ranges.TryGetValue(name, out var range)) range = (int.MinValue, int.MaxValue);
                return (range.Min, range.Max, FormattableString.Invariant($"{name} [{range.Min}, {range.Max}]"));
            }
            if (operand.ConstantValue is { HasValue: true, Value: int n })
                return (n, n, FormattableString.Invariant($"{n}"));
            return null;
        }

        if (Bounds(comparison.LeftOperand) is not { } left ||
            Bounds(comparison.RightOperand) is not { } right) return;

        // Use endpoints directly so strict comparisons work at both Int32 extremes.
        bool impossible = comparison.OperatorKind switch
        {
            BinaryOperatorKind.LessThan => left.Min >= right.Max,
            BinaryOperatorKind.LessThanOrEqual => left.Min > right.Max,
            BinaryOperatorKind.GreaterThan => left.Max <= right.Min,
            BinaryOperatorKind.GreaterThanOrEqual => left.Max < right.Min,
            BinaryOperatorKind.Equals => left.Max < right.Min || right.Max < left.Min,
            BinaryOperatorKind.NotEquals => left.Min == left.Max && right.Min == right.Max && left.Min == right.Min,
            _ => false
        };
        if (impossible)
            output.ReportDiagnostic(Diagnostic.Create(Impossible, expression.GetLocation(),
                method.Name, left.Text, expression.OperatorToken.Text, right.Text));
    }
}
