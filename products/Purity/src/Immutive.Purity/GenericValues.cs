using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    private static bool GenericStorage(INamedTypeSymbol type) =>
        type is { TypeKind: TypeKind.Struct, IsReadOnly: true, Arity: > 0 and <= 8, IsUnboundGenericType: false } &&
        type.ContainingType?.IsGenericType != true;

    private string ResultDetail(ITypeSymbol resultType)
    {
        if (resultType is not INamedTypeSymbol type || !GenericStorage(type)) return "";
        if (!SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly))
            return $" (external storage of '{type.Name}' unavailable in this compilation)";
        for (int i = 0; i < type.Arity; i++)
            if (!Input(type.TypeArguments[i]))
                return $" (unverified type argument '{type.TypeParameters[i].Name}' of '{type.Name}')";
        return $" (unverified storage of '{type.Name}')";
    }

    // Source operations reference the declaring type's open parameters, even
    // when the caller supplied a closed type. Substitute only that exact
    // owner's parameters. Never infer a binding from a name or constraint.
    private static ITypeSymbol? BoundArgument(ITypeSymbol? type, IMethodSymbol owner) =>
        type is ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Type } p &&
        GenericStorage(owner.ContainingType) &&
        SymbolEqualityComparer.Default.Equals(p.ContainingSymbol, owner.ContainingType.OriginalDefinition)
            ? owner.ContainingType.TypeArguments[p.Ordinal] : null;

    private bool BoundParameter(IParameterSymbol parameter, IMethodSymbol owner) =>
        !owner.IsGenericMethod && GenericStorage(owner.ContainingType) &&
        SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, owner.OriginalDefinition) &&
        parameter.Ordinal >= 0 && parameter.Ordinal < owner.Parameters.Length &&
        Input(owner.Parameters[parameter.Ordinal].Type);

    // The only permitted use of boxing here is as the subject of the
    // framework null guard. The operand is still visited by the caller.
    private ITypeSymbol? BoundGuardValue(IConversionOperation box, IMethodSymbol owner) =>
        box is { IsImplicit: true, OperatorMethod: null, Conversion.IsUserDefined: false,
            Type.SpecialType: SpecialType.System_Object } &&
        BoundArgument(box.Operand.Type, owner) is { } actual && Input(actual) ? actual : null;

    // Rebind a constructor or factory edge by symbol identity. Visit the
    // same open syntax with the selected closed signature. The normal call
    // cache, recursion check and operation budget apply to each instantiation.
    private IMethodSymbol BindTarget(IMethodSymbol target, IMethodSymbol owner)
    {
        var receiver = target.ContainingType;
        if (!owner.ContainingType.IsGenericType || !GenericStorage(receiver) || target.IsGenericMethod ||
            !SymbolEqualityComparer.Default.Equals(receiver.ContainingAssembly, compilation.Assembly)) return target;
        ITypeSymbol[]? arguments = null;
        for (int i = 0; i < receiver.Arity; i++)
        {
            var argument = receiver.TypeArguments[i];
            if (BoundArgument(argument, owner) is not { } actual ||
                SymbolEqualityComparer.Default.Equals(actual, argument)) continue;
            arguments ??= receiver.TypeArguments.ToArray();
            arguments[i] = actual;
        }
        if (arguments == null) return target;
        var bound = receiver.OriginalDefinition.Construct(arguments);
        foreach (var member in bound.GetMembers(target.Name))
        {
            token.ThrowIfCancellationRequested();
            if (member is IMethodSymbol method &&
                SymbolEqualityComparer.Default.Equals(method.OriginalDefinition, target.OriginalDefinition)) return method;
        }
        return target;
    }
}
