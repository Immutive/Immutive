using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Immutive.Immutability;
using Immutive.Purity;

namespace Immutive.Invariants.Generator;

internal static class Proof
{
    internal static bool Immutable(Compilation compilation, INamedTypeSymbol type, CancellationToken token) =>
        SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) &&
        type.IsSealed && type.StaticConstructors.IsEmpty &&
        type.GetMembers().OfType<IFieldSymbol>().All(f => f.IsStatic || f.Type.SpecialType == SpecialType.System_Int32) &&
        ImmutabilityAnalyzer.Verify(compilation, type, token);

    internal static bool Pure(Compilation compilation, IMethodSymbol method, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!method.IsStatic || method.IsGenericMethod || method.MethodKind != MethodKind.Ordinary ||
            method.ReturnType.SpecialType != SpecialType.System_Boolean || method.RefKind != RefKind.None ||
            !method.ContainingType.StaticConstructors.IsEmpty ||
            !SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly) ||
            method.Parameters.Any(p => p.RefKind != RefKind.None || p.Type.SpecialType != SpecialType.System_Int32) ||
            method.DeclaringSyntaxReferences is not { Length: 1 } refs ||
            !compilation.ContainsSyntaxTree(refs[0].SyntaxTree) ||
            refs[0].GetSyntax(token) is not MethodDeclarationSyntax { ExpressionBody.Expression: { } expression })
            return false;

        var model = compilation.GetSemanticModel(expression.SyntaxTree);
        if (!Closed(model.GetOperation(expression, token), method, 0)) return false;
        var policy = new Contracts(compilation.Assembly,
            compilation.Assembly.GetTypeByMetadataName("Immutive.Purity.PureAttribute"));
        if (policy.Boundary(method)) return false;
        bool assumed = false;
        var inspection = new Inspection(compilation, token, policy, Assumptions.None(policy),
            _ => assumed = true, model);
        return inspection.Check(method, expression.GetLocation()) is null && !assumed;
    }

    // A closed grammar also excludes calls, interceptors, getters, captured state,
    // user-defined operators and numeric representations requiring special comparison.
    private static bool Closed(IOperation? op, IMethodSymbol method, int depth)
    {
        if (depth > 64 || op?.Type?.SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Boolean))
            return false;
        return op switch
        {
            ILiteralOperation { ConstantValue.HasValue: true } => true,
            IParameterReferenceOperation p => SymbolEqualityComparer.Default.Equals(p.Parameter.ContainingSymbol, method),
            IParenthesizedOperation p => Closed(p.Operand, method, depth + 1),
            IUnaryOperation { OperatorMethod: null, IsLifted: false, IsChecked: false } u =>
                u.OperatorKind is UnaryOperatorKind.Not or UnaryOperatorKind.BitwiseNegation or
                    UnaryOperatorKind.Plus or UnaryOperatorKind.Minus && Closed(u.Operand, method, depth + 1),
            IBinaryOperation { OperatorMethod: null, IsLifted: false } b => Allowed(b) &&
                Closed(b.LeftOperand, method, depth + 1) && Closed(b.RightOperand, method, depth + 1),
            _ => false
        };
    }

    private static bool Allowed(IBinaryOperation b) => b.OperatorKind switch
    {
        BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply => !b.IsChecked,
        BinaryOperatorKind.Remainder or BinaryOperatorKind.Divide =>
            b.RightOperand.ConstantValue is { HasValue: true, Value: int n } && n > 1,
        BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual or
            BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual or
            BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals or
            BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr or
            BinaryOperatorKind.And or BinaryOperatorKind.Or or BinaryOperatorKind.ExclusiveOr or
            BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift => true,
        _ => false
    };
}
