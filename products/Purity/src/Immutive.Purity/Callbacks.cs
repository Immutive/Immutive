using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // An immediate lambda can invoke its enclosing helper's unchanged
    // callback, but a nested or separately analyzed lambda gets no such
    // permission. The helper's callers still supply the actual function.
    private bool CallbackUse(IParameterReferenceOperation reference, IMethodSymbol owner) =>
        Callback(reference.Parameter, owner) ||
        owner.MethodKind == MethodKind.AnonymousFunction && captureOwner != null &&
        Callback(reference.Parameter, captureOwner) &&
        ParameterFlow(reference) is { Succeeded: true } flow &&
        !flow.WrittenInside.Contains(reference.Parameter, SymbolEqualityComparer.Default);

    // Called only at a verified generic callback slot or a framework query
    // consumed in this expression. Never unwrap conversions or arbitrary
    // delegate values. The callee's body must independently prove no escape.
    private bool VisitCallback(IOperation? value, IMethodSymbol owner, int depth, int? parameters = null)
    {
        // The common LINQ case already has a verified framework signature.
        // Do not look up the Func definition again for each inline lambda.
        if (parameters.HasValue && value is IDelegateCreationOperation { Target: IAnonymousFunctionOperation inline })
        {
            if (inline.Symbol.Parameters.Length != parameters.Value) return false;
            VisitLambda(inline, owner, depth);
            return true;
        }
        if (value?.Parent is not IArgumentOperation { ArgumentKind: ArgumentKind.Explicit,
                InConversion.IsIdentity: true, OutConversion.IsIdentity: true,
                Parameter: { RefKind: RefKind.None, Type: INamedTypeSymbol { TypeKind: TypeKind.Delegate,
                    Name: "Func", Arity: >= 1 and <= 4 } type } } ||
            parameters.HasValue && type.Arity != parameters.Value + 1 ||
            !SymbolEqualityComparer.Default.Equals(value.Type, type) ||
            !FrameworkType(type.OriginalDefinition, "System." + type.MetadataName)) return false;

        if (value is IParameterReferenceOperation input) return CallbackUse(input, owner);
        if (value is not IDelegateCreationOperation creation) return false;
        if (creation.Target is IAnonymousFunctionOperation lambda)
        {
            VisitLambda(lambda, owner, depth);
            return true;
        }

        // Static method groups have no target object. Only exact signatures
        // are admitted, so neither variance nor a receiver adaptation can
        // silently widen an opaque callback's contract.
        if (creation.Target is not IMethodReferenceOperation { Instance: null,
                Method: { MethodKind: MethodKind.Ordinary, IsStatic: true, IsAbstract: false,
                    IsVirtual: false, IsGenericMethod: false, ContainingType.IsGenericType: false,
                    RefKind: RefKind.None, PartialImplementationPart: null, PartialDefinitionPart: null } method } ||
            !SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly) ||
            method.Parameters.Length != type.Arity - 1 ||
            !SymbolEqualityComparer.Default.Equals(type.TypeArguments[type.Arity - 1], method.ReturnType))
            return false;
        foreach (var p in method.Parameters)
            if (p.RefKind != RefKind.None || !SymbolEqualityComparer.Default.Equals(type.TypeArguments[p.Ordinal], p.Type))
                return false;
        if (contracts.Boundary(method)) ReportBoundary(creation, method);
        else Inspect(method, creation.Syntax.GetLocation(), depth);
        return true;
    }
}
