using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Purity;

internal static class Arithmetic
{
    // Enum conversions use the range of the underlying integer, which may
    // differ in both width and signedness from the source of a checked cast.
    public static bool Risk(IConversionOperation cast)
    {
        if (cast.Conversion.IsIdentity || cast.ConstantValue.HasValue) return false;
        // Floating point conversions can produce infinity. In contrast a
        // conversion from infinity, NaN or a large value to decimal throws.
        if (cast.Type?.SpecialType is SpecialType.System_Single or SpecialType.System_Double) return false;
        if (cast.Type?.SpecialType == SpecialType.System_Decimal &&
            cast.Operand.Type?.SpecialType is SpecialType.System_Single or SpecialType.System_Double) return true;
        var from = Range(cast.Operand.Type!);
        var to = Range(cast.Type!);
        if (from.Min >= to.Min && from.Max <= to.Max) return false;
        if (cast.IsChecked || cast.Operand.Type!.SpecialType == SpecialType.System_Decimal) return true;
        // Roslyn leaves IsChecked false on enum casts, including checked((int)e).
        if (cast.Type!.TypeKind != TypeKind.Enum && cast.Operand.Type.TypeKind != TypeKind.Enum) return false;
        foreach (var outer in cast.Syntax.Ancestors())
        {
            if (outer is CheckedExpressionSyntax expression) return expression.IsKind(SyntaxKind.CheckedExpression);
            if (outer is CheckedStatementSyntax statement) return statement.IsKind(SyntaxKind.CheckedStatement);
        }
        return cast.SemanticModel?.Compilation.Options.CheckOverflow != false;
    }

    private static (decimal Min, decimal Max) Range(ITypeSymbol type) =>
        ((type as INamedTypeSymbol)?.EnumUnderlyingType ?? type).SpecialType switch
        {
            SpecialType.System_SByte => (sbyte.MinValue, sbyte.MaxValue),
            SpecialType.System_Byte => (byte.MinValue, byte.MaxValue),
            SpecialType.System_Int16 => (short.MinValue, short.MaxValue),
            SpecialType.System_UInt16 or SpecialType.System_Char => (ushort.MinValue, ushort.MaxValue),
            SpecialType.System_Int32 => (int.MinValue, int.MaxValue),
            SpecialType.System_UInt32 => (uint.MinValue, uint.MaxValue),
            SpecialType.System_Int64 => (long.MinValue, long.MaxValue),
            SpecialType.System_UInt64 => (ulong.MinValue, ulong.MaxValue),
            _ => (decimal.MinValue, decimal.MaxValue)
        };

    public static string? Risk(IBinaryOperation op, System.Func<ILocalSymbol, bool>? stableLocal = null)
    {
        if (op.ConstantValue.HasValue) return null;
        var type = op.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } maybe
            ? maybe.TypeArguments[0].SpecialType : op.Type?.SpecialType;
        if (type is SpecialType.System_Single or SpecialType.System_Double) return null;
        if (op.OperatorKind is BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder)
        {
            if (type == SpecialType.System_Decimal) return "decimal division or remainder";
            if (SafeDivisor(op, stableLocal)) return null;
            return "integer division or remainder (exclude zero and MinValue divided by -1)";
        }
        if (op.OperatorKind is not (BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply))
            return null;
        if (type is SpecialType.System_Int64 or SpecialType.System_Decimal &&
            FromInt(op.LeftOperand) && FromInt(op.RightOperand)) return null;
        if (type == SpecialType.System_Decimal) return "decimal arithmetic";
        return op.IsChecked ? "checked arithmetic (widen the operands before the operation)" : null;
    }

    // Casting a product after an Int32 multiplication cannot repair a prior overflow.
    internal static bool FromInt(IOperation term) =>
        term.Type?.SpecialType == SpecialType.System_Int32 ||
        term is IConversionOperation { OperatorMethod: null, Type.SpecialType:
            SpecialType.System_Int64 or SpecialType.System_Decimal, Operand.Type.SpecialType: SpecialType.System_Int32 };

    private static bool SafeDivisor(IBinaryOperation division, System.Func<ILocalSymbol, bool>? stableLocal)
    {
        var divisor = division.RightOperand;
        if (divisor.ConstantValue.Value is int i) return i != 0 && i != -1;
        if (divisor.ConstantValue.Value is long l) return l != 0 && l != -1;
        if (divisor.ConstantValue.Value is uint u) return u != 0;
        if (divisor.ConstantValue.Value is ulong ul) return ul != 0;
        if (divisor is ILocalReferenceOperation local)
            return stableLocal?.Invoke(local.Local) == true && Guards.IsSafeDivisor(division, local);

        return divisor is IParameterReferenceOperation parameter && Guards.IsSafeDivisor(division, parameter.Parameter);
    }
}
