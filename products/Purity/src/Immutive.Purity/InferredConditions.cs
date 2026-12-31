using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Only the execution of an inline lambda is conditional. Evaluating
    // arguments, including delegate factories and receivers, is not.
    // Exhaustion falls back to checking every callback as before.
    private int conditionBudget = 1024;

    private uint InactiveCallbacks(IInvocationOperation call, IMethodSymbol definition)
    {
        if (conditionBudget <= 0 || definition.Parameters.Length > 32) return 0;
        uint inactive = 0;
        foreach (var argument in call.Arguments)
            if (argument is { ArgumentKind: ArgumentKind.Explicit, Parameter.Ordinal: >= 0 and < 32,
                    InConversion.IsIdentity: true, OutConversion.IsIdentity: true,
                    Value: IDelegateCreationOperation { Target: IAnonymousFunctionOperation } })
                inactive |= 1u << argument.Parameter.Ordinal;

        return ExcludeUnreachable(call, definition, inactive, null);
    }

    private uint ExcludeUnreachable(IInvocationOperation call, IMethodSymbol definition, uint inactive,
        IInvocationOperation? outer)
    {
        if (inactive == 0 || conditionBudget <= 0 || SourceBody(definition) is not { } body) return 0;
        // Every possible reference must be excluded. This counts uses
        // nested in other callbacks, forwarding, and invocation arguments.
        foreach (var node in body.DescendantsAndSelf())
        {
            token.ThrowIfCancellationRequested();
            if (--conditionBudget < 0) return 0;
            if (node is not IParameterReferenceOperation { Parameter.Ordinal: >= 0 and < 32 } use ||
                (inactive & (1u << use.Parameter.Ordinal)) == 0 ||
                !SymbolEqualityComparer.Default.Equals(use.Parameter.ContainingSymbol, definition)) continue;

            if (!ExcludedByArgument(use, call, definition, outer) &&
                !(outer == null && InactiveAfterForwarding(use, call)))
                inactive &= ~(1u << use.Parameter.Ordinal);
            if (inactive == 0) break;
        }
        return conditionBudget < 0 ? 0 : inactive;
    }

    // Follow at most one forwarding edge, to the exact by-value Func
    // of another checked helper. A second hop is an ordinary use.
    private bool InactiveAfterForwarding(IParameterReferenceOperation use, IInvocationOperation call)
    {
        if (conditionBudget <= 0 || use.Parent is not IArgumentOperation
            {
                ArgumentKind: ArgumentKind.Explicit, Parameter: { Ordinal: >= 0 } parameter,
                InConversion.IsIdentity: true, OutConversion.IsIdentity: true,
                Parent: IInvocationOperation { IsVirtual: false, TargetMethod.IsGenericMethod: true } next
            }) return false;
        var method = next.TargetMethod.OriginalDefinition;
        return method.Parameters.Length <= 32 && parameter.Ordinal < method.Parameters.Length &&
            next.Arguments.Length == method.Parameters.Length && GenericHelper(method) &&
            Callback(method.Parameters[parameter.Ordinal], method) && !contracts.Boundary(next.TargetMethod) &&
            !InterceptedQuery(next) && ExcludeUnreachable(next, method, 1u << parameter.Ordinal, call) != 0;
    }

    // A flag excludes the opposite arm only if it is a stable, by-value
    // Boolean and the call supplies a compile-time constant for that slot.
    private bool ExcludedByArgument(IOperation use, IInvocationOperation call, IMethodSymbol definition,
        IInvocationOperation? outer)
    {
        for (var child = use; child.Parent is { } parent; child = parent)
        {
            token.ThrowIfCancellationRequested();
            if (--conditionBudget < 0) return false;
            if (Skipped(child)) return true;
            IOperation condition;
            bool needsTrue;
            if (parent is IConditionalOperation choice && child != choice.Condition)
            {
                condition = choice.Condition;
                needsTrue = child == choice.WhenTrue;
            }
            else if (parent is IBlockOperation { Operations.Length: 2 } block &&
                     block.Operations[1] is IReturnOperation tail && child == tail &&
                     block.Operations[0] is IConditionalOperation { WhenFalse: null } guard &&
                     (guard.WhenTrue is IReturnOperation ||
                      guard.WhenTrue is IBlockOperation { Operations.Length: 1 } branch &&
                      branch.Operations[0] is IReturnOperation))
            {
                condition = guard.Condition;
                needsTrue = false;
            }
            else if (parent is IBinaryOperation { IsLifted: false, OperatorMethod: null,
                         OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } binary &&
                     child == binary.RightOperand)
            {
                condition = binary.LeftOperand;
                needsTrue = binary.OperatorKind == BinaryOperatorKind.ConditionalAnd;
            }
            else continue;

            if (condition is IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, IsLifted: false,
                    OperatorMethod: null } negation)
            {
                condition = negation.Operand;
                needsTrue = !needsTrue;
            }
            if (condition is not IParameterReferenceOperation { Parameter: { RefKind: RefKind.None,
                    Type.SpecialType: SpecialType.System_Boolean } } flag ||
                !SymbolEqualityComparer.Default.Equals(flag.Parameter.ContainingSymbol, definition)) continue;
            var actual = QueryArgument(call, flag.Parameter.Ordinal);
            if (outer != null && actual is IParameterReferenceOperation { Parameter: { RefKind: RefKind.None,
                    Type.SpecialType: SpecialType.System_Boolean } } forwarded &&
                SymbolEqualityComparer.Default.Equals(forwarded.Parameter.ContainingSymbol,
                    outer.TargetMethod.OriginalDefinition) && Stable(forwarded))
                actual = QueryArgument(outer, forwarded.Parameter.Ordinal);
            if (actual?.ConstantValue is { HasValue: true, Value: bool value } &&
                value != needsTrue && Stable(flag)) return true;
        }
        return false;
    }
}
