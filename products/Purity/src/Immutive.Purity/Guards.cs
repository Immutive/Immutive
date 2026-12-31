using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Immutive.Purity;

// Only use facts about the same by-value parameters. Inspection rejects assignments
// to parameters, by-ref arguments, intercepted calls and unmodeled control flow.
internal static partial class Guards
{
    private enum Fact { NonZero, NotMinusOne, ExcludesMinimum }

    private static readonly ImmutableArray<object> FixedModes =
        [(int)System.StringComparison.Ordinal, (int)System.StringComparison.OrdinalIgnoreCase,
         (int)System.StringComparison.InvariantCulture, (int)System.StringComparison.InvariantCultureIgnoreCase];

    internal static bool IsSafeDivisor(IOperation use, IParameterSymbol parameter) =>
        Proves(use, parameter, Fact.NonZero) && (SafeDividend(use) || Proves(use, parameter, Fact.NotMinusOne));

    // Arithmetic checks the local has not been modified since initialization.
    internal static bool IsSafeDivisor(IOperation use, ILocalReferenceOperation divisor)
    {
        bool Matches(IOperation op) => op is ILocalReferenceOperation other &&
            SymbolEqualityComparer.Default.Equals(other.Local, divisor.Local);
        bool ExcludesValue(Fact fact) => Proves(use, null,
            (condition, truth) => Excludes(condition, divisor.Local.Type, Matches, truth, fact), subject: Matches);
        return ExcludesValue(Fact.NonZero) && (SafeDividend(use) || ExcludesValue(Fact.NotMinusOne));
    }

    private static bool SafeDividend(IOperation use) => use is IBinaryOperation binary &&
        (binary.Type?.SpecialType is SpecialType.System_UInt32 or SpecialType.System_UInt64 ||
         binary.LeftOperand.ConstantValue.Value is int i && i != int.MinValue ||
         binary.LeftOperand.ConstantValue.Value is long l && l != long.MinValue);

    internal static bool IsNonNull(IOperation use, IParameterSymbol parameter) =>
        ProvesInput(use, parameter, (condition, truth, input) =>
            NonNull(condition, item => Same(item, input), truth));

    internal static bool IsNonNull(IOperation use, Func<IOperation, bool> same) =>
        Proves(use, null, (condition, truth) => NonNull(condition, same, truth), subject: same);

    internal static bool IsInitialized(IOperation use, Func<IOperation, bool> same, Func<IPropertySymbol, bool> flag,
        bool expected = false) =>
        Proves(use, null, (condition, truth) => truth == expected &&
            condition is IPropertyReferenceOperation { Instance: { } value } property &&
            same(value) && flag(property.Property));

    internal static bool ExcludesMinimum(IOperation use, IParameterSymbol parameter) =>
        Proves(use, parameter, Fact.ExcludesMinimum);

    // The caller has already matched the System.StringComparison parameter.
    internal static bool IsFixedComparison(IOperation argument) => IsOneOf(argument, FixedModes);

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
        ProvesInput(use, parameter, (condition, truth, input) =>
            Excludes(condition, input.Type, item => Same(item, input), truth, fact));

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
    private static bool Walk(IOperation use, Func<IOperation, bool, bool> implies, ref int remaining,
        Func<IOperation, bool>? subject = null)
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
                case IBlockOperation block when block.Operations.Length <= 256:
                    // Facts are only consumed for stable inputs. Every path reaching an
                    // ordinary subsequent statement must have skipped the exit branch.
                    for (int i = block.Operations.IndexOf(child) - 1; i >= 0 && --remaining >= 0; i--)
                    {
                        if (block.Operations[i] is not IConditionalOperation guard) continue;
                        if (Exits(guard.WhenTrue) && implies(guard.Condition, false) ||
                            Exits(guard.WhenFalse) && implies(guard.Condition, true)) return true;
                    }
                    break;
                case ISwitchExpressionArmOperation { Parent: ISwitchExpressionOperation expression } arm:
                    if (child == arm.Value && arm.Guard != null && implies(arm.Guard, true)) return true;
                    if (subject == null || !subject(expression.Value)) break;
                    if (child != arm.Pattern && implies(arm.Pattern, true)) return true;
                    // An arm with a when guard can fail even if the input matched.
                    foreach (var earlier in expression.Arms)
                    {
                        if (--remaining < 0 || earlier == arm) break;
                        if (earlier.Guard == null && implies(earlier.Pattern, false)) return true;
                    }
                    break;
                case ISwitchCaseOperation { Parent: ISwitchOperation statement, Clauses.Length: 1 } section
                    when section.Clauses[0] is IPatternCaseClauseOperation clause && child != clause:
                    if (clause.Guard != null && implies(clause.Guard, true) ||
                        subject != null && subject(statement.Value) && implies(clause.Pattern, true)) return true;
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
        bool patterns = false, Func<IOperation, bool>? subject = null, IOperation? predicate = null)
    {
        if (parameter is { RefKind: not RefKind.None }) return false;
        int remaining = 256;
        if (patterns && parameter != null) subject = item => Same(item, parameter);
        if (predicate != null) return Implies(predicate, true);
        return Walk(use, (condition, truth) => Implies(condition, truth), ref remaining, subject);

        bool Implies(IOperation condition, bool whenTrue, int depth = 0)
        {
            if (--remaining < 0 || depth >= 64) return false;
            if (condition is IUnaryOperation { OperatorMethod: null, IsLifted: false,
                    OperatorKind: UnaryOperatorKind.Not } negation)
                return Implies(negation.Operand, !whenTrue, depth + 1);
            if (subject != null && condition is IIsPatternOperation match && subject(match.Value))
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

    private static bool Exits(IOperation? statement)
    {
        if (statement is IBlockOperation { Operations.IsEmpty: false } block)
            statement = block.Operations[block.Operations.Length - 1];
        return statement is IReturnOperation or IThrowOperation;
    }

    private static bool Same(IOperation operand, IParameterSymbol parameter) =>
        operand is IParameterReferenceOperation reference &&
        SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter);

    private static bool NonNull(IOperation condition, Func<IOperation, bool> same, bool whenTrue)
    {
        if (condition is IInvocationOperation { Arguments.Length: 1 } call)
            return !whenTrue && CoreLibrary.IsNullTest(call.TargetMethod) && same(call.Arguments[0].Value);
        if (condition is IConstantPatternOperation pattern && pattern.Value.ConstantValue.HasValue)
            return whenTrue == (pattern.Value.ConstantValue.Value != null);
        if (condition is not IBinaryOperation
                { OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals } comparison) return false;
        var (operand, bound) = (comparison.LeftOperand, comparison.RightOperand);
        if (operand.ConstantValue.HasValue) (operand, bound) = (bound, operand);
        if (comparison.IsLifted)
        {
            // Lifted equality never invokes the underlying operator when one
            // operand is null. This does not hold for user-defined reference equality.
            return operand.Type?.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                bound.ConstantValue is { HasValue: true, Value: null } && same(operand) &&
                whenTrue == (comparison.OperatorKind == BinaryOperatorKind.NotEquals);
        }
        if (comparison.OperatorMethod != null) return false;
        // The built-in null comparison may first widen a reference to object.
        if (operand is IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsReference: true,
                Type.SpecialType: SpecialType.System_Object } cast) operand = cast.Operand;
        if (!same(operand) || !bound.ConstantValue.HasValue) return false;
        bool equal = whenTrue == (comparison.OperatorKind == BinaryOperatorKind.Equals);
        return equal ? bound.ConstantValue.Value is string : bound.ConstantValue.Value == null;
    }

    private static bool Excludes(IOperation condition, ITypeSymbol type, Func<IOperation, bool> same, bool whenTrue, Fact fact)
    {
        if (type.SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Int64) &&
            !(fact == Fact.NonZero && type.SpecialType is SpecialType.System_UInt32 or SpecialType.System_UInt64))
            return false;
        // Evaluate only the value we need to rule out. For instance, two
        // separate checks may exclude zero and -1 without implying positivity.
        long candidate = fact switch
        {
            Fact.NonZero => 0,
            Fact.NotMinusOne => -1,
            _ => type.SpecialType == SpecialType.System_Int32 ? int.MinValue : long.MinValue
        };
        IOperation bound;
        BinaryOperatorKind comparison;
        bool reversed = false;
        switch (condition)
        {
            case IConstantPatternOperation literal:
                bound = literal.Value;
                comparison = BinaryOperatorKind.Equals;
                break;
            case IRelationalPatternOperation pattern:
                bound = pattern.Value;
                comparison = pattern.OperatorKind;
                break;
            case IBinaryOperation { OperatorMethod: null, IsLifted: false } test:
                reversed = same(test.RightOperand);
                if (!reversed && !same(test.LeftOperand)) return false;
                bound = reversed ? test.LeftOperand : test.RightOperand;
                comparison = test.OperatorKind;
                break;
            default:
                return false;
        }
        long limit;
        if (bound.ConstantValue.Value is int i) limit = i;
        else if (bound.ConstantValue.Value is long l) limit = l;
        else if (bound.ConstantValue.Value is uint u) limit = u;
        // Only zero can be at issue for an unsigned operand.
        else if (bound.ConstantValue.Value is ulong ul) limit = ul > long.MaxValue ? long.MaxValue : (long)ul;
        else return false;
        var (left, right) = reversed ? (limit, candidate) : (candidate, limit);
        bool matches = comparison switch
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
