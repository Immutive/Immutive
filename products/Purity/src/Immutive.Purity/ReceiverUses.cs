using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Treat a direct receiver as a projection, not as an immutable model.
    // Only the exact read is admitted. The ordinary visitor must still check
    // every call body, argument, possible null, and Impure boundary.
    private bool ReceiverUse(IOperation receiver)
    {
        if (receiver.Type is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: true, IsGenericType: false } type ||
            !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly)) return false;
        var access = receiver.Parent;
        bool stored = false;
        switch (access)
        {
            case IFieldReferenceOperation { Field: { IsStatic: false, IsReadOnly: true, RefKind: RefKind.None,
                    IsFixedSizeBuffer: false } field } read
                when read.Instance == receiver && SymbolEqualityComparer.Default.Equals(field.ContainingType, type) &&
                     (Scalar(field.Type) || Sequence(field.Type)):
                stored = true;
                break;
            case IPropertyReferenceOperation { Property: { IsOverride: false, SetMethod: null,
                    GetMethod: { IsVirtual: false, IsAbstract: false, IsExtern: false } } property } get
                when get.Instance == receiver && SymbolEqualityComparer.Default.Equals(property.ContainingType, type) &&
                     (Scalar(property.Type) || Sequence(property.Type)):
                // A computed getter must go through Inspect, including its own
                // receiver check. Only a compiler-backed property can skip it.
                if (AutomaticProperty(property))
                {
                    foreach (var member in type.GetMembers())
                    {
                        token.ThrowIfCancellationRequested();
                        if (--useBudget < 0) return false;
                        if (member is IFieldSymbol { IsStatic: false, IsReadOnly: true } backing &&
                            SymbolEqualityComparer.Default.Equals(backing.AssociatedSymbol, property))
                        {
                            stored = true;
                            break;
                        }
                    }
                    if (!stored) return false;
                }
                break;
            case IInvocationOperation { IsVirtual: false, TargetMethod: { MethodKind: MethodKind.Ordinary,
                    IsStatic: false, IsGenericMethod: false, IsVirtual: false, IsAbstract: false, IsOverride: false } method } call
                when call.Instance == receiver && SymbolEqualityComparer.Default.Equals(method.ContainingType, type) &&
                     (method.ReturnsVoid || Scalar(method.ReturnType)):
                break;
            default:
                return false;
        }
        if (!ProjectionOwner(type)) return false;
        if (stored) (limitedReads ??= []).Add(access);
        (limitedReads ??= []).Add(receiver);
        return true;
    }

    private bool ProjectionOwner(INamedTypeSymbol type)
    {
        // The member must be declared by the sealed type itself. Do not
        // bypass an opt-out, a failed immutable model, or overlapping storage.
        for (INamedTypeSymbol? owner = type; owner?.SpecialType != SpecialType.System_Object; owner = owner.BaseType)
        {
            token.ThrowIfCancellationRequested();
            if (--useBudget < 0 || owner == null || owner.DeclaringSyntaxReferences.IsEmpty ||
                owner.IsGenericType || !owner.StaticConstructors.IsEmpty || contracts.Mutable(owner) || contracts.Immutable(owner) ||
                !SymbolEqualityComparer.Default.Equals(owner.ContainingAssembly, compilation.Assembly)) return false;
            foreach (var attribute in owner.GetAttributes())
            {
                token.ThrowIfCancellationRequested();
                if (--useBudget < 0 || attribute.AttributeClass?.Name == "StructLayoutAttribute") return false;
            }
        }
        return true;
    }
}
