using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Ordinarily verify the open body once. T passes through as an opaque
    // value. Check concrete types, receiver and callbacks at *every* call.
    private static bool Opaque(ITypeSymbol? type, IMethodSymbol owner) =>
        type is ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } p &&
        SymbolEqualityComparer.Default.Equals(p.ContainingSymbol, owner);

    // The element of an immutable snapshot may be an opaque parameter of
    // this very helper. Do not infer anything about a T of another owner.
    private bool OpenElement(ITypeSymbol? type) =>
        type is ITypeParameterSymbol && path.Count != 0 &&
        path[path.Count - 1] is { IsGenericMethod: true } helper && Opaque(type, helper.OriginalDefinition);

    private bool ParameterValue(ITypeSymbol? type, IMethodSymbol owner) =>
        Opaque(type, owner) || owner.MethodKind == MethodKind.AnonymousFunction && OpenElement(type) ||
        StorageInput(BoundArgument(type, owner) ?? type);

    private bool GenericHelper(IMethodSymbol method) =>
        method is { MethodKind: MethodKind.Ordinary, IsGenericMethod: true,
            ContainingType.IsGenericType: false, PartialDefinitionPart: null, PartialImplementationPart: null } &&
        SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly) &&
        (method.IsStatic || !method.IsVirtual && !method.IsAbstract && !method.IsOverride && Receiver(method)) &&
        method.TypeParameters.All(OpaqueParameter) &&
        (method.IsDefinition || TypedFactory(method.OriginalDefinition) && method.TypeArguments.All(Input));

    private static bool OpaqueParameter(ITypeParameterSymbol p) =>
        p.ConstraintTypes.IsEmpty && !p.HasConstructorConstraint && !p.HasReferenceTypeConstraint && !p.AllowsRefLikeType;

    // A wrapper's storage and null guards depend on the actual argument.
    // Use a separate method symbol (and cache entry) for each closed factory.
    private static bool TypedFactory(IMethodSymbol definition) =>
        definition.ReturnType is INamedTypeSymbol type && GenericStorage(type) &&
        SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, definition.ContainingAssembly) &&
        type.TypeArguments.Any(t => Opaque(t, definition));

    // A helper may take an immediate Func even if its signature is fixed
    // (e.g. a Func<bool> choosing between two values of T). Only direct
    // calls and forwarding to another checked consumer are supported.
    private bool Callback(IParameterSymbol parameter, IMethodSymbol owner) =>
        owner.IsGenericMethod && parameter.RefKind == RefKind.None && !parameter.IsOptional &&
        SymbolEqualityComparer.Default.Equals(parameter.OriginalDefinition.ContainingSymbol, owner.OriginalDefinition) &&
        parameter.OriginalDefinition.Type is INamedTypeSymbol { TypeKind: TypeKind.Delegate, Name: "Func", Arity: >= 1 and <= 4 } func &&
        FrameworkType(func.OriginalDefinition, "System." + func.MetadataName) &&
        func.TypeArguments.All(t => ParameterValue(t, owner.OriginalDefinition));

    private bool TryGenericCall(IInvocationOperation call, IMethodSymbol owner, int depth)
    {
        var method = call.TargetMethod;
        if (method.MethodKind == MethodKind.DelegateInvoke &&
            call.Instance is IParameterReferenceOperation reference && CallbackUse(reference, owner))
        {
            if (InterceptedQuery(call)) return false;
            foreach (var argument in call.Arguments) Visit(argument, owner, depth + 1);
            return true;
        }

        if (!method.IsGenericMethod) return false;
        var definition = method.OriginalDefinition;
        if (call.IsVirtual || !GenericHelper(definition) || contracts.Boundary(method)) return false;
        if (!method.IsStatic)
        {
            if (call.Instance == null) return false;
            CheckNull(call, call.Instance);
            Visit(call.Instance, owner, depth + 1);
        }
        var site = call.Syntax.GetLocation();
        uint inactive = 0;
        if (InterceptedQuery(call))
            Report(PurityAnalyzer.Unknown, site, "intercepted generic call");
        else if (method.TypeArguments.Any(t => !ParameterValue(t, owner)))
        {
            Report(PurityAnalyzer.Unknown, site, "unsupported type argument");
            Inspect(definition, site, depth + 1);
        }
        else if (call.Arguments.Length != definition.Parameters.Length)
            Report(PurityAnalyzer.Unknown, site, "incomplete generic call");
        else
        {
            Inspect(TypedFactory(definition) ? method : definition, site, depth + 1);
            // An earlier unknown does not make a dead callback reachable.
            if (result?.Descriptor != PurityAnalyzer.Effect)
                inactive = InactiveCallbacks(call, definition);
        }

        // Do not cache callbacks as part of a helper's verdict. The same
        // overload can be called with different lambdas in a single method.
        foreach (var argument in call.Arguments)
        {
            if (remaining < 0) break;
            if (argument.Parameter is { Ordinal: >= 0 } parameter && parameter.Ordinal < definition.Parameters.Length &&
                Callback(definition.Parameters[parameter.Ordinal], definition))
            {
                if ((inactive & (1u << parameter.Ordinal)) != 0 ||
                    VisitCallback(argument.Value, owner, depth + 1)) continue;
                Report(PurityAnalyzer.Unknown, argument.Syntax.GetLocation(),
                    "use an inline lambda or a verifiable static method for this callback");
            }
            Visit(argument, owner, depth + 1);
        }
        return true;
    }
}
