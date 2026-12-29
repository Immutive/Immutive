using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Immutive.Purity;

// Only use facts about the same by-value parameters. Inspection rejects assignments
// to parameters, by-ref arguments, intercepted calls and unmodeled control flow.
internal static class Guards
{
    private enum Fact { NonZero, NotMinusOne, ExcludesMinimum }

    private static readonly ImmutableArray<object> OrdinalModes =
        [(int)System.StringComparison.Ordinal, (int)System.StringComparison.OrdinalIgnoreCase];

    internal static bool IsSafeDivisor(IOperation use, IParameterSymbol parameter) =>
        Proves(use, parameter, Fact.NonZero) && Proves(use, parameter, Fact.NotMinusOne);

    internal static bool IsNonNull(IOperation use, IParameterSymbol parameter) =>
        Proves(use, parameter, (condition, truth) => NonNull(condition, item => Same(item, parameter), truth));

    internal static bool IsNonNull(IOperation use, Func<IOperation, bool> same) =>
        Proves(use, null, (condition, truth) => NonNull(condition, same, truth));

    internal static bool IsInitialized(IOperation use, Func<IOperation, bool> same, Func<IPropertySymbol, bool> flag) =>
        Proves(use, null, (condition, truth) => !truth &&
            condition is IPropertyReferenceOperation { Instance: { } value } property &&
            same(value) && flag(property.Property));

    internal static bool ExcludesMinimum(IOperation use, IParameterSymbol parameter) =>
        Proves(use, parameter, Fact.ExcludesMinimum);

    // The caller has already matched the System.StringComparison parameter.
    internal static bool IsOrdinal(IOperation argument) => IsOneOf(argument, OrdinalModes);

    // The caller validates the parameter and allowed values against the resolved
    // signature. Keep Roslyn's boxed types, including unsigned enum constants.
    internal static bool IsOneOf(IOperation argument, ImmutableArray<object> allowed) =>
        !allowed.IsDefaultOrEmpty && (AllowedConstant(argument, allowed) ||
            argument is IParameterReferenceOperation p && Proves(argument, p.Parameter,
                (condition, truth) => Read(condition, truth, p.Parameter) is { } known &&
                    allowed.Contains(known), patterns: true));

    private static bool AllowedConstant(IOperation value, ImmutableArray<object> allowed) =>
        value.ConstantValue.Value is { } constant && allowed.Contains(constant);

    private static bool Proves(IOperation use, IParameterSymbol parameter, Fact fact) =>
        Proves(use, parameter, (condition, truth) => Excludes(condition, parameter, truth, fact));

    // The caller has verified the identity and stability of both operands.
    internal static bool IsOrdered(IOperation use, IOperation min, IOperation max)
    {
        if (min.ConstantValue.Value is int a && max.ConstantValue.Value is int b) return a <= b;
        if (min.ConstantValue.Value is long x && max.ConstantValue.Value is long y) return x <= y;
        if ((min as IParameterReferenceOperation ?? max as IParameterReferenceOperation) is not { } parameter)
            return false;
        if (Matches(min, max)) return true;
        return Proves(use, parameter.Parameter, (condition, truth) =>
        {
            if (condition is not IBinaryOperation { OperatorMethod: null, IsLifted: false } comparison)
                return false;
            var left = comparison.LeftOperand;
            var right = comparison.RightOperand;
            bool forward = Matches(left, min) && Matches(right, max);
            if (!forward && !(Matches(left, max) && Matches(right, min))) return false;
            return comparison.OperatorKind switch
            {
                BinaryOperatorKind.Equals => truth,
                BinaryOperatorKind.NotEquals => !truth,
                BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual => forward == truth,
                BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual => forward != truth,
                _ => false
            };
        });

        static bool Matches(IOperation operand, IOperation expected) =>
            expected is IParameterReferenceOperation p ? Same(operand, p.Parameter) :
            expected.ConstantValue.Value is { } constant && constant.Equals(operand.ConstantValue.Value);
    }

    // All callers share the same control-flow rules and budget.
    private static bool Walk(IOperation use, Func<IOperation, bool, bool> implies, ref int remaining)
    {
        for (var child = use; child.Parent is { } parent && --remaining >= 0; child = parent)
        {
            switch (parent)
            {
                case IConditionalOperation branch when child != branch.Condition:
                    if (implies(branch.Condition, child == branch.WhenTrue)) return true;
                    break;
                case IBinaryOperation { OperatorMethod: null, IsLifted: false } test
                    when test.RightOperand == child && test.OperatorKind is
                        BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr:
                    if (implies(test.LeftOperand, test.OperatorKind == BinaryOperatorKind.ConditionalAnd)) return true;
                    break;
                case IBlockOperation block when child is IReturnOperation:
                    for (int i = block.Operations.IndexOf(child) - 1; i >= 0 && remaining > 0; i--)
                    {
                        if (block.Operations[i] is not IConditionalOperation { WhenFalse: null } guard ||
                            !Returns(guard.WhenTrue)) break;
                        if (implies(guard.Condition, false)) return true;
                    }
                    break;
            }
        }
        return false;
    }

    // True && and false || constrain both sides. Otherwise either branch may be taken.
    private static (IOperation Left, IOperation Right, bool Both)? Split(IOperation test, bool truth) => test switch
    {
        IBinaryOperation { OperatorMethod: null, IsLifted: false,
            OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } logical =>
            (logical.LeftOperand, logical.RightOperand, truth == (logical.OperatorKind == BinaryOperatorKind.ConditionalAnd)),
        IBinaryPatternOperation pattern => (pattern.LeftPattern, pattern.RightPattern,
            truth == (pattern.OperatorKind == BinaryOperatorKind.And)),
        _ => null
    };

    private static bool Proves(IOperation use, IParameterSymbol? parameter, Func<IOperation, bool, bool> atom,
        bool patterns = false)
    {
        if (parameter is { RefKind: not RefKind.None }) return false;
        int remaining = 256;
        return Walk(use, (condition, truth) => Implies(condition, truth), ref remaining);

        bool Implies(IOperation condition, bool whenTrue, int depth = 0)
        {
            if (--remaining < 0 || depth >= 64) return false;
            if (condition is IUnaryOperation { OperatorMethod: null, IsLifted: false,
                    OperatorKind: UnaryOperatorKind.Not } negation)
                return Implies(negation.Operand, !whenTrue, depth + 1);
            if (patterns && parameter != null && condition is IIsPatternOperation match && Same(match.Value, parameter))
                return Implies(match.Pattern, whenTrue, depth + 1);
            if (condition is INegatedPatternOperation not)
                return Implies(not.Pattern, !whenTrue, depth + 1);
            if (Split(condition, whenTrue) is { } split)
            {
                bool left = Implies(split.Left, whenTrue, depth + 1);
                return split.Both ? left || Implies(split.Right, whenTrue, depth + 1)
                    : left && Implies(split.Right, whenTrue, depth + 1);
            }
            return atom(condition, whenTrue);
        }
    }

    // Keep the two values linked on each feasible path. Independent unions
    // would incorrectly accept (Exact, false) for (Exact, true) or (Fold, false).
    internal static bool IsAllowedPair(IOperation use, IOperation a, IOperation b,
        ImmutableHashSet<(object, object)> allowed)
    {
        var x = (a as IParameterReferenceOperation)?.Parameter;
        var y = (b as IParameterReferenceOperation)?.Parameter;
        if (x == null && a.ConstantValue.Value == null || y == null && b.ConstantValue.Value == null)
            return false;
        var paths = new List<(object?, object?)> { (a.ConstantValue.Value, b.ConstantValue.Value) };
        int remaining = 256;
        return Complete() || Walk(use, (condition, truth) =>
            Apply(condition, truth, paths, 0) && Complete(), ref remaining);

        bool Complete() => paths.TrueForAll(row =>
            row is ({ } first, { } second) && allowed.Contains((first, second)));

        bool Apply(IOperation test, bool truth, List<(object?, object?)> rows, int depth, IOperation? subject = null)
        {
            // Charge each path to the same budget, including branches that split.
            if ((remaining -= rows.Count) < 0 || depth >= 64)
            {
                remaining = -1;
                return false;
            }
            if (test is IUnaryOperation { OperatorMethod: null, IsLifted: false,
                    OperatorKind: UnaryOperatorKind.Not } negation)
                return Apply(negation.Operand, !truth, rows, depth + 1);
            if (test is IIsPatternOperation match)
                return Apply(match.Pattern, truth, rows, depth + 1, match.Value);
            if (test is INegatedPatternOperation not)
                return Apply(not.Pattern, !truth, rows, depth + 1, subject);
            if (Split(test, truth) is { } split)
            {
                var right = split.Both ? rows : new List<(object?, object?)>(rows);
                if (!Apply(split.Left, truth, rows, depth + 1, subject) ||
                    !Apply(split.Right, truth, right, depth + 1, subject)) return false;
                if (!split.Both) rows.AddRange(right);
                return true;
            }
            var first = x != null && (subject == null || Same(subject, x)) ? Read(test, truth, x) : null;
            var second = y != null && (subject == null || Same(subject, y)) ? Read(test, truth, y) : null;
            for (int i = 0; i < rows.Count; i++)
            {
                var (left, right) = rows[i];
                rows[i] = (left ?? first, right ?? second);
            }
            return true;
        }
    }

    // Constant patterns arrive only after the input has been matched to the parameter.
    private static object? Read(IOperation test, bool truth, IParameterSymbol parameter)
    {
        if (parameter.Type.SpecialType == SpecialType.System_Boolean && Same(test, parameter))
            return truth;
        if (test is IConstantPatternOperation literal) return Value(literal.Value);
        if (test is not IBinaryOperation { OperatorMethod: null, IsLifted: false,
                OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals } comparison)
            return null;
        if (comparison.OperatorKind == BinaryOperatorKind.NotEquals) truth = !truth;
        return Same(comparison.LeftOperand, parameter) ? Value(comparison.RightOperand) :
            Same(comparison.RightOperand, parameter) ? Value(comparison.LeftOperand) : null;

        object? Value(IOperation operand)
        {
            if (!SymbolEqualityComparer.Default.Equals(operand.Type, parameter.Type)) return null;
            var constant = operand.ConstantValue.Value;
            return truth ? constant : constant is bool flag ? !flag : null;
        }
    }

    private static bool Returns(IOperation statement) => statement is IReturnOperation ||
        statement is IBlockOperation { Operations.Length: 1 } block && block.Operations[0] is IReturnOperation;

    private static bool Same(IOperation operand, IParameterSymbol parameter) =>
        operand is IParameterReferenceOperation reference &&
        SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter);

    private static bool NonNull(IOperation condition, Func<IOperation, bool> same, bool whenTrue)
    {
        if (condition is IInvocationOperation { Arguments.Length: 1 } call)
            return !whenTrue && CoreLibrary.IsNullTest(call.TargetMethod) && same(call.Arguments[0].Value);
        if (condition is IIsPatternOperation test && same(test.Value))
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
        if (!same(operand) || !bound.ConstantValue.HasValue) return false;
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
