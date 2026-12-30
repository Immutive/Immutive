using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // The ordinary visitor still inspects the subject, guards and every arm.
    // A recursive pattern can invoke a getter or Deconstruct and is not covered.
    private bool FlowOperation(IOperation operation)
    {
        if (operation is ISwitchExpressionOperation expression &&
            (Input(expression.Value.Type) || limitedReads?.Contains(expression.Value) == true))
        {
            if (!expression.IsExhaustive)
                Report(PurityAnalyzer.MayThrow, operation.Syntax.GetLocation(), "non-exhaustive switch expression");
            return true;
        }
        return operation switch
        {
            ISwitchOperation statement => Input(statement.Value.Type),
            ISwitchExpressionArmOperation or ISwitchCaseOperation or IDefaultCaseClauseOperation or
                IDiscardPatternOperation or IBranchOperation { BranchKind: BranchKind.Break } => true,
            ISingleValueCaseClauseOperation or IPatternCaseClauseOperation => true,
            IRelationalPatternOperation { Value.Type.SpecialType: SpecialType.System_Int32 or SpecialType.System_Int64 or
                SpecialType.System_UInt32 or SpecialType.System_UInt64 } => true,
            IBinaryOperation { IsLifted: false, OperatorMethod: null,
                OperatorKind: BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder,
                RightOperand: IMemberReferenceOperation { Instance: IParameterReferenceOperation owner } member } division
                when member.Member is IPropertySymbol p && StoredProperty(p) ||
                    member.Member is IFieldSymbol { IsReadOnly: true } f && Row(f.ContainingType)
                => Guards.IsSafeMemberDivisor(division, owner.Parameter, member.Member),
            IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsUserDefined: false,
                Operand: ISwitchExpressionOperation choice } =>
                SymbolEqualityComparer.Default.Equals(operation.Type, choice.Type),
            _ => false
        };
    }

    private bool BoundedIndex(IOperation access, IOperation receiver, IOperation index) =>
        Guards.IsInRange(access, index.ConstantValue.Value as int?, candidate => SameReceiver(index, candidate),
            operand => LengthOf(operand, receiver));

    private bool NonemptyByLength(IOperation source) =>
        Guards.IsInRange(source, 0, _ => false, operand => LengthOf(operand, source));

    // Never link the count of one receiver to another, even if both
    // expressions name the same property. A reassigned local loses the link.
    private bool LengthOf(IOperation operand, IOperation receiver)
    {
        if (operand is ILocalReferenceOperation local && StableInitializer(local.Local) is { } syntax &&
            Model(syntax.SyntaxTree).GetOperation(syntax, token) is IVariableInitializerOperation init)
            operand = init.Value;
        return operand is IPropertyReferenceOperation { Instance: { } source, Property.Name: "Length" or "Count" } property &&
            Sequence(property.Property.ContainingType) && SameSource(receiver, source);
    }
}

internal static partial class Guards
{
    internal static bool IsSafeMemberDivisor(IBinaryOperation division, IParameterSymbol owner, ISymbol member)
    {
        bool SameMember(IOperation operand, IParameterSymbol input) =>
            operand is IMemberReferenceOperation { Instance: { } item } reference &&
            SymbolEqualityComparer.Default.Equals(member, reference.Member) && Same(item, input);
        bool ExcludesValue(Fact fact) => ProvesInput(division, owner, (condition, truth, input) =>
            Excludes(condition, division.RightOperand.Type!, op => SameMember(op, input), truth, fact), SameMember);
        return ExcludesValue(Fact.NonZero) && (SafeDividend(division) || ExcludesValue(Fact.NotMinusOne));
    }

    private static bool ProvesInput(IOperation use, IParameterSymbol input,
        Func<IOperation, bool, IParameterSymbol, bool> test, Func<IOperation, IParameterSymbol, bool>? matches = null)
    {
        bool Prove(IParameterSymbol parameter, IOperation? where = null) =>
            Proves(use, parameter, (condition, truth) => test(condition, truth, parameter),
                subject: item => matches?.Invoke(item, parameter) ?? Same(item, parameter), predicate: where);

        if (Prove(input)) return true;
        if (input.ContainingSymbol is not IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } method ||
            use.SemanticModel is not { } model) return false;

        // Only the direct projection of a framework Where receives precisely
        // those values for which the one-expression predicate returned true.
        int remaining = 64;
        for (var parent = use.Parent; parent != null && --remaining >= 0; parent = parent.Parent)
        {
            if (parent is not IAnonymousFunctionOperation lambda) continue;
            if (!SymbolEqualityComparer.Default.Equals(lambda.Symbol, method) || lambda.Symbol.Parameters.Length != 1 ||
                lambda.Parent is not IDelegateCreationOperation { Parent: IArgumentOperation
                    { Parameter.Ordinal: 1, Parent: IInvocationOperation { TargetMethod.Name: "Select" } select } } ||
                !FrameworkCall(select)) return false;

            var source = select.Arguments.FirstOrDefault(arg => arg.Parameter?.Ordinal == 0)?.Value;
            if (source is not IInvocationOperation { TargetMethod.Name: "Where" } filter || !FrameworkCall(filter)) return false;
            if (filter.Arguments.FirstOrDefault(arg => arg.Parameter?.Ordinal == 1)?.Value is not
                IDelegateCreationOperation { Target: IAnonymousFunctionOperation
                    { Symbol.Parameters.Length: 1, Body.Operations.Length: 1 } testLambda } ||
                testLambda.Body.Operations[0] is not IReturnOperation { ReturnedValue: { } predicate })
                return false;
            return Prove(testLambda.Symbol.Parameters[0], predicate);
        }
        return false;

        bool FrameworkCall(IInvocationOperation call) =>
            call.Arguments.Length == 2 && Inspection.LinqOperator(model.Compilation, call.TargetMethod) &&
            (call.Syntax is InvocationExpressionSyntax invocation ? model.GetInterceptorMethod(invocation) == null :
                call.IsImplicit && call.Syntax is WhereClauseSyntax or SelectClauseSyntax);
    }

    internal static bool IsInRange(IOperation use, int? position,
        Func<IOperation, bool> sameIndex, Func<IOperation, bool> length)
    {
        // Prove both bounds independently. A strict unsigned comparison also
        // excludes every negative Int32, since lengths cannot exceed Int32.MaxValue.
        return (position.HasValue ? position.Value >= 0 :
                Proves(use, null, (condition, truth) => Bounds(condition, truth, lower: true), subject: sameIndex)) &&
            Proves(use, null, (condition, truth) => Bounds(condition, truth, lower: false), subject: position.HasValue ? length : null);

        bool Bounds(IOperation condition, bool truth, bool lower)
        {
            IOperation? left = null;
            IOperation right;
            BinaryOperatorKind op;
            switch (condition)
            {
                case IBinaryOperation { OperatorMethod: null, IsLifted: false } comparison:
                    left = comparison.LeftOperand;
                    right = comparison.RightOperand;
                    op = comparison.OperatorKind;
                    break;
                // Pattern subjects were matched by Proves, including switch inputs.
                case IRelationalPatternOperation pattern:
                    right = pattern.Value;
                    op = pattern.OperatorKind;
                    break;
                case IConstantPatternOperation literal:
                    right = literal.Value;
                    op = BinaryOperatorKind.Equals;
                    break;
                default:
                    return false;
            }
            if (!truth) op = Negate(op);

            if (position is int constant)
            {
                if (left != null && !length(left))
                {
                    if (!length(right)) return false;
                    right = left;
                    op = Reverse(op);
                }
                if (right.ConstantValue.Value is not int size) return false;
                return op switch
                {
                    BinaryOperatorKind.GreaterThan => size >= constant,
                    BinaryOperatorKind.GreaterThanOrEqual or BinaryOperatorKind.Equals => size > constant,
                    BinaryOperatorKind.NotEquals => size == 0 && constant == 0,
                    _ => false
                };
            }

            bool unsigned = false;
            if (left is IConversionOperation { Type.SpecialType: SpecialType.System_UInt32,
                    Operand.Type.SpecialType: SpecialType.System_Int32, OperatorMethod: null } a &&
                right is IConversionOperation { Type.SpecialType: SpecialType.System_UInt32,
                    Operand.Type.SpecialType: SpecialType.System_Int32, OperatorMethod: null } b)
            {
                left = a.Operand;
                right = b.Operand;
                unsigned = true;
            }
            if (left != null && !sameIndex(left))
            {
                if (!sameIndex(right)) return false;
                right = left;
                op = Reverse(op);
            }
            if (unsigned || !lower) return op == BinaryOperatorKind.LessThan && length(right);
            if (right.ConstantValue.Value is not int bound) return false;
            return op switch
            {
                BinaryOperatorKind.GreaterThan => bound >= -1,
                BinaryOperatorKind.GreaterThanOrEqual or BinaryOperatorKind.Equals => bound >= 0,
                _ => false
            };
        }
    }

    private static BinaryOperatorKind Negate(BinaryOperatorKind op) => op switch
    {
        BinaryOperatorKind.GreaterThan => BinaryOperatorKind.LessThanOrEqual,
        BinaryOperatorKind.GreaterThanOrEqual => BinaryOperatorKind.LessThan,
        BinaryOperatorKind.LessThan => BinaryOperatorKind.GreaterThanOrEqual,
        BinaryOperatorKind.LessThanOrEqual => BinaryOperatorKind.GreaterThan,
        BinaryOperatorKind.NotEquals => BinaryOperatorKind.Equals,
        BinaryOperatorKind.Equals => BinaryOperatorKind.NotEquals,
        _ => BinaryOperatorKind.None
    };

    private static BinaryOperatorKind Reverse(BinaryOperatorKind op) => op switch
    {
        BinaryOperatorKind.GreaterThan => BinaryOperatorKind.LessThan,
        BinaryOperatorKind.GreaterThanOrEqual => BinaryOperatorKind.LessThanOrEqual,
        BinaryOperatorKind.LessThan => BinaryOperatorKind.GreaterThan,
        BinaryOperatorKind.LessThanOrEqual => BinaryOperatorKind.GreaterThanOrEqual,
        _ => op
    };
}
