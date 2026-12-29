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
    private static bool FromInt(IOperation term) =>
        term.Type?.SpecialType == SpecialType.System_Int32 ||
        term is IConversionOperation { OperatorMethod: null, Type.SpecialType:
            SpecialType.System_Int64 or SpecialType.System_Decimal, Operand.Type.SpecialType: SpecialType.System_Int32 };

    private static bool SafeDivisor(IBinaryOperation division)
    {
        var divisor = division.RightOperand;
        if (divisor.ConstantValue.Value is int i) return i != 0 && i != -1;
        if (divisor.ConstantValue.Value is long l) return l != 0 && l != -1;

        // Limit the proof to the immediate branch and the identical by-value parameter.
        // Arbitrary assignments, aliases and calls through ref parameters are unsupported.
        if (divisor is not IParameterReferenceOperation parameter ||
            division.Parent is not IConditionalOperation { Condition: IBinaryOperation comparison } branch ||
            comparison.OperatorMethod != null || comparison.IsLifted ||
            comparison.LeftOperand is not IParameterReferenceOperation tested ||
            !SymbolEqualityComparer.Default.Equals(tested.Parameter, parameter.Parameter) ||
            comparison.RightOperand.ConstantValue.Value is not (0 or 0L)) return false;

        return branch.WhenTrue == division && comparison.OperatorKind == BinaryOperatorKind.GreaterThan ||
               branch.WhenFalse == division && comparison.OperatorKind == BinaryOperatorKind.LessThanOrEqual;
    }
}
