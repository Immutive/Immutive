using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Comparing strings uses the current culture. Comparing a user model may
    // execute an arbitrary IComparable implementation, even without a comparer argument.
    private bool Reducer(IMethodSymbol method) =>
        method.Name is "Sum" or "Min" or "Max" or "Aggregate" or "FirstOrDefault" &&
        LinqOperator(method) && Value(method.ReturnType);

    private void VisitReducer(IInvocationOperation call, IOperation source, IMethodSymbol owner, int depth)
    {
        var method = call.TargetMethod;
        var name = method.Name;
        if (name is "Sum" or "Min" or "Max")
        {
            var resultType = method.ReturnType.SpecialType;
            if (resultType is not (SpecialType.System_Int32 or SpecialType.System_Int64 or
                SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal))
                Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "unverified element comparison or numeric type");
            if (name == "Sum" && resultType is not (SpecialType.System_Single or SpecialType.System_Double))
                Report(PurityAnalyzer.MayThrow, call.Syntax.GetLocation(), "sum may overflow");
        }
        if (name is "Min" or "Max" || name == "Aggregate" && method.Parameters.Length == 2)
        {
            if (source is IConversionOperation { IsImplicit: true, OperatorMethod: null } cast)
                source = cast.Operand;
            // A filter or Take(0) can empty a previously nonempty source.
            if (!Sequence(source.Type) || !Guards.IsInitialized(source, other => SameSource(source, other),
                    p => p.Name is "IsEmpty" or "IsDefaultOrEmpty" && Sequence(p.ContainingType)) && !NonemptyByLength(source))
                Report(PurityAnalyzer.MayThrow, call.Syntax.GetLocation(), "reduction of a possibly empty sequence");
        }

        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter is not { Ordinal: > 0 } parameter) continue;
            var value = argument.Value;
            if (parameter.Type.TypeKind == TypeKind.Delegate &&
                value is IDelegateCreationOperation { Target: IAnonymousFunctionOperation inline } &&
                inline.Symbol.Parameters.Length == (name == "Aggregate" ? 2 : 1))
            {
                VisitLambda(inline, owner, depth + 1);
                continue;
            }
            if (parameter.Name is not ("seed" or "defaultValue") || !Value(parameter.Type))
                Report(PurityAnalyzer.Unknown, value.Syntax.GetLocation(), "expected an inline reducer without a custom comparer");
            Visit(value, owner, depth + 1);
        }
    }
}
