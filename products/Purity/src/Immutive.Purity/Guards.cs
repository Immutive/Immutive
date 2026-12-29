using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Immutable;

namespace Immutive.Purity;

// Only use facts about the same by-value parameter. Inspection rejects assignments
// to parameters, by-ref arguments, intercepted calls and unmodeled control flow.
internal static class Guards
{
    private enum Fact { NonZero, NotMinusOne, NonNull, ExcludesMinimum, OneOf }

    private static readonly ImmutableArray<object> OrdinalModes =
        [(int)System.StringComparison.Ordinal, (int)System.StringComparison.OrdinalIgnoreCase];

    internal static bool IsSafeDivisor(IOperation use, IParameterSymbol parameter) =>
        Proves(use, parameter, Fact.NonZero) && Proves(use, parameter, Fact.NotMinusOne);

    internal static bool IsNonNull(IOperation use, IParameterSymbol parameter) =>
        Proves(use, parameter, Fact.NonNull);

    internal static bool ExcludesMinimum(IOperation use, IParameterSymbol parameter) =>
        Proves(use, parameter, Fact.ExcludesMinimum);

    // The caller has already matched the System.StringComparison parameter.
    internal static bool IsOrdinal(IOperation argument) => IsOneOf(argument, OrdinalModes);

    // The caller validates the parameter and allowed values against the resolved
    // signature. Keep Roslyn's boxed types, including unsigned enum constants.
    internal static bool IsOneOf(IOperation argument, ImmutableArray<object> allowed) =>
        !allowed.IsDefaultOrEmpty && (AllowedConstant(argument, allowed) ||
            argument is IParameterReferenceOperation p && Proves(argument, p.Parameter, Fact.OneOf, allowed));

    private static bool AllowedConstant(IOperation value, ImmutableArray<object> allowed) =>
        value.ConstantValue.Value is { } constant && allowed.Contains(constant);

    private static bool Proves(IOperation use, IParameterSymbol parameter, Fact fact,
        ImmutableArray<object> allowed = default)
    {
        if (parameter.RefKind != RefKind.None) return false;
        // Bound both the enclosing walk and the total cost of inspecting conditions.
        int remaining = 256;
        for (var child = use; child.Parent is { } parent && --remaining >= 0; child = parent)
        {
            switch (parent)
            {
                case IConditionalOperation branch when child != branch.Condition:
                    if (Implies(branch.Condition, child == branch.WhenTrue)) return true;
                    break;
                case IBinaryOperation { OperatorMethod: null, IsLifted: false } test
                    when test.RightOperand == child && test.OperatorKind is
                        BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr:
                    if (Implies(test.LeftOperand, test.OperatorKind == BinaryOperatorKind.ConditionalAnd)) return true;
                    break;
                case IBlockOperation block when child is IReturnOperation:
                    for (int i = block.Operations.IndexOf(child) - 1; i >= 0 && remaining > 0; i--)
                    {
                        if (block.Operations[i] is not IConditionalOperation { WhenFalse: null } guard ||
                            !Returns(guard.WhenTrue)) break;
                        if (Implies(guard.Condition, false)) return true;
                    }
                    break;
            }
        }
        return false;

        bool Implies(IOperation condition, bool whenTrue, int depth = 0)
        {
            if (--remaining < 0 || depth >= 64) return false;
            if (condition is IUnaryOperation { OperatorMethod: null, IsLifted: false,
                    OperatorKind: UnaryOperatorKind.Not } negation)
                return Implies(negation.Operand, !whenTrue, depth + 1);
            if (fact == Fact.OneOf && condition is IIsPatternOperation match && Same(match.Value, parameter))
                return Implies(match.Pattern, whenTrue, depth + 1);
            if (condition is INegatedPatternOperation not)
                return Implies(not.Pattern, !whenTrue, depth + 1);
            if (condition is IBinaryPatternOperation binary)
            {
                bool left = Implies(binary.LeftPattern, whenTrue, depth + 1);
                return whenTrue == (binary.OperatorKind == BinaryOperatorKind.And)
                    ? left || Implies(binary.RightPattern, whenTrue, depth + 1)
                    : left && Implies(binary.RightPattern, whenTrue, depth + 1);
            }
            if (condition is IBinaryOperation { OperatorMethod: null, IsLifted: false,
                    OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } test)
            {
                // A true && or a false || fixes both operands, so either one can
                // establish the fact. Otherwise each alternative must establish it.
                bool left = Implies(test.LeftOperand, whenTrue, depth + 1);
                return whenTrue == (test.OperatorKind == BinaryOperatorKind.ConditionalAnd)
                    ? left || Implies(test.RightOperand, whenTrue, depth + 1)
                    : left && Implies(test.RightOperand, whenTrue, depth + 1);
            }
            return fact switch
            {
                Fact.NonNull => NonNull(condition, parameter, whenTrue),
                Fact.OneOf => OneOf(condition, parameter, whenTrue, allowed),
                _ => Excludes(condition, parameter, whenTrue, fact)
            };
        }
    }

    private static bool Returns(IOperation statement) => statement is IReturnOperation ||
        statement is IBlockOperation { Operations.Length: 1 } block && block.Operations[0] is IReturnOperation;

    private static bool Same(IOperation operand, IParameterSymbol parameter) =>
        operand is IParameterReferenceOperation reference &&
        SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter);

    private static bool OneOf(IOperation condition, IParameterSymbol parameter, bool whenTrue,
        ImmutableArray<object> allowed)
    {
        if (parameter.Type.SpecialType == SpecialType.System_Boolean && Same(condition, parameter))
            return allowed.Contains(whenTrue);
        if (condition is IConstantPatternOperation literal)
            return whenTrue && Matches(literal.Value);
        if (condition is not IBinaryOperation { OperatorMethod: null, IsLifted: false } comparison ||
            comparison.OperatorKind != (whenTrue ? BinaryOperatorKind.Equals : BinaryOperatorKind.NotEquals))
            return false;
        return Same(comparison.LeftOperand, parameter) && Matches(comparison.RightOperand) ||
               Same(comparison.RightOperand, parameter) && Matches(comparison.LeftOperand);

        bool Matches(IOperation value) =>
            SymbolEqualityComparer.Default.Equals(value.Type, parameter.Type) && AllowedConstant(value, allowed);
    }

    private static bool NonNull(IOperation condition, IParameterSymbol parameter, bool whenTrue)
    {
        if (condition is IInvocationOperation { Arguments.Length: 1 } call)
            return !whenTrue && CoreLibrary.IsNullTest(call.TargetMethod) && Same(call.Arguments[0].Value, parameter);
        if (condition is IIsPatternOperation test && Same(test.Value, parameter))
        {
            var pattern = test.Pattern;
            if (pattern is INegatedPatternOperation negated)
            {
                pattern = negated.Pattern;
                whenTrue = !whenTrue;
            }
            return !whenTrue && pattern is IConstantPatternOperation { Value.ConstantValue: { HasValue: true, Value: null } };
        }
        if (condition is not IBinaryOperation { OperatorMethod: null, IsLifted: false,
                OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals } comparison) return false;
        var (operand, bound) = (comparison.LeftOperand, comparison.RightOperand);
        if (operand.ConstantValue.HasValue) (operand, bound) = (bound, operand);
        // The built-in null comparison may first widen a reference to object.
        if (operand is IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsReference: true,
                Type.SpecialType: SpecialType.System_Object } cast) operand = cast.Operand;
        if (!Same(operand, parameter) || !bound.ConstantValue.HasValue) return false;
        bool equal = whenTrue == (comparison.OperatorKind == BinaryOperatorKind.Equals);
        return equal ? bound.ConstantValue.Value is string : bound.ConstantValue.Value == null;
    }

    private static bool Excludes(IOperation condition, IParameterSymbol parameter, bool whenTrue, Fact fact)
    {
        if (condition is not IBinaryOperation { OperatorMethod: null, IsLifted: false } comparison ||
            parameter.Type.SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Int64)) return false;
        // Evaluate only the value we need to rule out. For instance, two
        // separate checks may exclude zero and -1 without implying positivity.
        long candidate = fact switch
        {
            Fact.NonZero => 0,
            Fact.NotMinusOne => -1,
            _ => parameter.Type.SpecialType == SpecialType.System_Int32 ? int.MinValue : long.MinValue
        };
        bool reversed = Same(comparison.RightOperand, parameter);
        if (!reversed && !Same(comparison.LeftOperand, parameter)) return false;
        var bound = reversed ? comparison.LeftOperand : comparison.RightOperand;
        long limit;
        if (bound.ConstantValue.Value is int i) limit = i;
        else if (bound.ConstantValue.Value is long l) limit = l;
        else return false;
        var (left, right) = reversed ? (limit, candidate) : (candidate, limit);
        bool matches = comparison.OperatorKind switch
        {
            BinaryOperatorKind.GreaterThan => left > right,
            BinaryOperatorKind.GreaterThanOrEqual => left >= right,
            BinaryOperatorKind.LessThan => left < right,
            BinaryOperatorKind.LessThanOrEqual => left <= right,
            BinaryOperatorKind.Equals => left == right,
            BinaryOperatorKind.NotEquals => left != right,
            _ => whenTrue // Unrecognized operators cannot exclude the candidate.
        };
        return matches != whenTrue;
    }
}
