using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Analyze the open body once, without substituting one caller's concrete
    // type for T. T can be passed through like an opaque value. Whether a
    // concrete T is admissible is checked separately at *every* call.
    private static bool Opaque(ITypeSymbol? type, IMethodSymbol owner) =>
        type is ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } p &&
        SymbolEqualityComparer.Default.Equals(p.ContainingSymbol, owner);

    private bool ParameterValue(ITypeSymbol? type, IMethodSymbol owner) => Opaque(type, owner) || Input(BoundArgument(type, owner) ?? type);

    private bool GenericHelper(IMethodSymbol method) =>
        method is { MethodKind: MethodKind.Ordinary, IsStatic: true, IsGenericMethod: true,
            ContainingType.IsGenericType: false, PartialDefinitionPart: null, PartialImplementationPart: null } &&
        SymbolEqualityComparer.Default.Equals(method, method.OriginalDefinition) &&
        SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly) &&
        method.TypeParameters.All(p => p.ConstraintTypes.IsEmpty && !p.HasConstructorConstraint &&
            !p.HasReferenceTypeConstraint && !p.AllowsRefLikeType);

    // A generic helper may depend on an immediate Func with a parameterized
    // signature. Its only permitted use in the body is as the actual receiver
    // of Invoke. No delegate is included in Input, so storing, returning or
    // otherwise passing a function on still fails the ordinary checks.
    private bool Callback(IParameterSymbol parameter, IMethodSymbol owner) =>
        owner.IsGenericMethod && parameter.RefKind == RefKind.None && !parameter.IsOptional &&
        SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, owner) &&
        parameter.Type is INamedTypeSymbol { TypeKind: TypeKind.Delegate, Name: "Func", Arity: >= 1 and <= 4 } func &&
        FrameworkType(func.OriginalDefinition, "System." + func.MetadataName) &&
        func.TypeArguments.Any(t => Opaque(t, owner)) && func.TypeArguments.All(t => ParameterValue(t, owner));

    private bool TryGenericCall(IInvocationOperation call, IMethodSymbol owner, int depth)
    {
        var method = call.TargetMethod;
        if (method.MethodKind == MethodKind.DelegateInvoke &&
            call.Instance is IParameterReferenceOperation reference && Callback(reference.Parameter, owner))
        {
            if (InterceptedQuery(call)) return false;
            foreach (var argument in call.Arguments) Visit(argument, owner, depth + 1);
            return true;
        }

        if (!method.IsGenericMethod) return false;
        var definition = method.OriginalDefinition;
        if (!GenericHelper(definition) || contracts.Boundary(method)) return false;
        var site = call.Syntax.GetLocation();
        if (InterceptedQuery(call))
            Report(PurityAnalyzer.Unknown, site, "intercepted generic call");
        else if (method.TypeArguments.Any(t => !ParameterValue(t, owner)))
            Report(PurityAnalyzer.Unknown, site, "unsupported type argument");
        else if (call.Arguments.Length != definition.Parameters.Length)
            Report(PurityAnalyzer.Unknown, site, "incomplete generic call");
        else
            Inspect(definition, site, depth + 1);

        // Do not cache callbacks as part of a helper's verdict. The same
        // overload can be called with different lambdas in a single method.
        foreach (var argument in call.Arguments)
        {
            if (remaining < 0) break;
            if (argument.Parameter is { Ordinal: >= 0 } parameter && parameter.Ordinal < definition.Parameters.Length &&
                Callback(definition.Parameters[parameter.Ordinal], definition))
            {
                if (argument is { ArgumentKind: ArgumentKind.Explicit, InConversion.IsUserDefined: false,
                        OutConversion.IsUserDefined: false, Value: IDelegateCreationOperation
                            { Target: IAnonymousFunctionOperation lambda } } &&
                    SymbolEqualityComparer.Default.Equals(argument.Value.Type, parameter.Type))
                {
                    VisitLambda(lambda, owner, depth + 1);
                    continue;
                }
                Report(PurityAnalyzer.Unknown, argument.Syntax.GetLocation(), "use an inline lambda for this callback");
            }
            Visit(argument, owner, depth + 1);
        }
        return true;
    }
}
