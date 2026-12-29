using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Purity;

internal static class Arithmetic
{
    public static string? Risk(IBinaryOperation op)
    {
        if (op.ConstantValue.HasValue) return null;
        if (op.OperatorKind is BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder)
        {
            if (op.Type!.SpecialType == SpecialType.System_Decimal) return "decimal division or remainder";
            if (SafeDivisor(op)) return null;
            return "integer division or remainder (exclude zero and MinValue divided by -1)";
        }
        if (op.OperatorKind is not (BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply))
            return null;
        if (op.Type!.SpecialType is SpecialType.System_Int64 or SpecialType.System_Decimal &&
            FromInt(op.LeftOperand) && FromInt(op.RightOperand)) return null;
        if (op.Type.SpecialType == SpecialType.System_Decimal) return "decimal arithmetic";
        return op.IsChecked ? "checked arithmetic (widen the operands before the operation)" : null;
    }

    // Casting a product after an Int32 multiplication cannot repair a prior overflow.
    internal static bool FromInt(IOperation term) =>
        term.Type?.SpecialType == SpecialType.System_Int32 ||
        term is IConversionOperation { OperatorMethod: null, Type.SpecialType:
            SpecialType.System_Int64 or SpecialType.System_Decimal, Operand.Type.SpecialType: SpecialType.System_Int32 };

    private static bool SafeDivisor(IBinaryOperation division)
    {
        var divisor = division.RightOperand;
        if (divisor.ConstantValue.Value is int i) return i != 0 && i != -1;
        if (divisor.ConstantValue.Value is long l) return l != 0 && l != -1;

        return divisor is IParameterReferenceOperation parameter && Guards.IsSafeDivisor(division, parameter.Parameter);
    }
}
