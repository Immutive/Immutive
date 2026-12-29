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

        // Only a by-value parameter can supply this fact. Inspection rejects
        // assignments to parameters, by-ref arguments and unmodeled control flow.
        if (divisor is not IParameterReferenceOperation parameter) return false;
        var symbol = parameter.Parameter;
        for (IOperation child = division; child.Parent is { } parent; child = parent)
        {
            switch (parent)
            {
                case IConditionalOperation branch when child != branch.Condition:
                    if (Positive(branch.Condition, symbol, child == branch.WhenTrue)) return true;
                    break;
                case IBinaryOperation { OperatorMethod: null, IsLifted: false } test
                    when test.RightOperand == child && test.OperatorKind is
                        BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr:
                    if (Positive(test.LeftOperand, symbol, test.OperatorKind == BinaryOperatorKind.ConditionalAnd))
                        return true;
                    break;
                case IBlockOperation block when child is IReturnOperation:
                    var index = block.Operations.IndexOf(child);
                    if (index > 0 && block.Operations[index - 1] is IConditionalOperation
                        { WhenFalse: null } guard && Returns(guard.WhenTrue) &&
                        Positive(guard.Condition, symbol, false)) return true;
                    break;
            }
        }
        return false;
    }

    private static bool Returns(IOperation statement) => statement is IReturnOperation ||
        statement is IBlockOperation { Operations.Length: 1 } block && block.Operations[0] is IReturnOperation;

    // Recognize q > 0, q >= 1 and their reversed or negated forms. A nonzero
    // divisor alone does not exclude MinValue / -1, even in unchecked code.
    private static bool Positive(IOperation condition, IParameterSymbol divisor, bool whenTrue)
    {
        if (condition is not IBinaryOperation { OperatorMethod: null, IsLifted: false } comparison)
            return false;

        var (operand, bound, kind) = (comparison.LeftOperand, comparison.RightOperand, comparison.OperatorKind);
        if (operand.ConstantValue.HasValue)
        {
            (operand, bound) = (bound, operand);
            kind = kind switch
            {
                BinaryOperatorKind.LessThan => BinaryOperatorKind.GreaterThan,
                BinaryOperatorKind.LessThanOrEqual => BinaryOperatorKind.GreaterThanOrEqual,
                BinaryOperatorKind.GreaterThan => BinaryOperatorKind.LessThan,
                BinaryOperatorKind.GreaterThanOrEqual => BinaryOperatorKind.LessThanOrEqual,
                _ => kind
            };
        }

        if (operand is not IParameterReferenceOperation reference ||
            !SymbolEqualityComparer.Default.Equals(reference.Parameter, divisor)) return false;
        return (kind, whenTrue, bound.ConstantValue.Value) is
            (BinaryOperatorKind.GreaterThan, true, 0 or 0L) or
            (BinaryOperatorKind.GreaterThanOrEqual, true, 1 or 1L) or
            (BinaryOperatorKind.LessThanOrEqual, false, 0 or 0L) or
            (BinaryOperatorKind.LessThan, false, 1 or 1L);
    }
}
