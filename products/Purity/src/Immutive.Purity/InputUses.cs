using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // A reference can be tested without trusting its contents. Bind the exact
    // use, never its type. An admissible read cannot authorize another read,
    // forwarding to another method, returning the object, or passing by ref.
    private HashSet<IOperation>? limitedReads;
    private int useBudget = 4096;

    private bool CanLimit(IMethodSymbol method, IParameterSymbol? input) =>
        useBudget > 0 && (method.MethodKind == MethodKind.Ordinary ||
            input == null && method is { MethodKind: MethodKind.PropertyGet, IsOverride: false, IsStatic: false,
                AssociatedSymbol: IPropertySymbol { SetMethod: null, IsIndexer: false }, ContainingType.IsSealed: true }) &&
        (method.ReturnsVoid || Scalar(method.ReturnType)) &&
        (input == null || input.Type.TypeKind is TypeKind.Class or TypeKind.Interface or TypeKind.Array);

    private bool LimitedBody(IOperation? body, IParameterSymbol? input)
    {
        if (body == null) return false;

        // The ordinary walk still checks every operation, including arguments
        // at the call site. Bound the extra proof for unsupported signatures.
        foreach (var node in body.DescendantsAndSelf())
        {
            token.ThrowIfCancellationRequested();
            if (--useBudget < 0) return false;
            if (input == null)
            {
                if (node is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } &&
                    !ReceiverUse(node))
                    return false;
            }
            else if (node is IParameterReferenceOperation read &&
                     SymbolEqualityComparer.Default.Equals(read.Parameter, input))
            {
                if (!LimitedUse(read)) return false;
                (limitedReads ??= []).Add(read);
            }
        }
        return true;
    }

    private bool LimitedUse(IParameterReferenceOperation read)
    {
        var parent = read.Parent;
        if ((parent is IInvocationOperation or IFieldReferenceOperation ||
             parent is IPropertyReferenceOperation && read.Type is INamedTypeSymbol { IsRecord: false }) &&
            ReceiverUse(read)) return true;
        if (parent is IIsTypeOperation test) return ConcreteTest(test.TypeOperand);
        if (parent is ISwitchExpressionOperation choice && choice.Value == read)
        {
            // Only type tags and a fallback. Property tests, deconstruction,
            // interface casts and bindings may expose or execute user code.
            foreach (var arm in choice.Arms)
            {
                token.ThrowIfCancellationRequested();
                if (--useBudget < 0 || arm.Pattern is not IDiscardPatternOperation &&
                    !(arm.Pattern is ITypePatternOperation testPattern && ConcreteTest(testPattern.MatchedType)))
                    return false;
            }
            return true;
        }
        if (parent is IIsPatternOperation pattern)
        {
            foreach (var part in pattern.Pattern.DescendantsAndSelf())
            {
                token.ThrowIfCancellationRequested();
                if (--useBudget < 0) return false;
                if (part is INegatedPatternOperation or IBinaryPatternOperation or
                    IConstantPatternOperation { Value.ConstantValue: { HasValue: true, Value: null } } or
                    IConversionOperation { IsImplicit: true, OperatorMethod: null, ConstantValue: { HasValue: true, Value: null } } or
                    ILiteralOperation { ConstantValue: { HasValue: true, Value: null } }) continue;
                if (part is not ITypePatternOperation type || !ConcreteTest(type.MatchedType)) return false;
            }
            return true;
        }
        if (parent is IConversionOperation cast && GuardConversion(cast)) parent = cast.Parent;
        if (parent is IArgumentOperation { Parameter.Ordinal: 0, Parent: IInvocationOperation call } && NullGuard(call))
            return true;
        if (ProjectedArgument(read)) return true;
        if (parent is IPropertyReferenceOperation)
        {
            IOperation current = read;
            while (current.Parent is IPropertyReferenceOperation access && access.Instance == current &&
                   ProjectedStorage(access.Property))
            {
                (limitedReads ??= []).Add(access);
                if (Scalar(access.Type) || ProjectedArgument(access)) return true;
                current = access;
            }
        }
        // The operand of nameof is never evaluated.
        while (parent is IMemberReferenceOperation)
        {
            token.ThrowIfCancellationRequested();
            if (--useBudget < 0) return false;
            parent = parent.Parent;
        }
        return parent is INameOfOperation;
    }

    // A source helper can complete a projection. This only authorizes
    // the exact operand at that argument slot. The normal call visitor
    // must follow the helper and verify all uses of its own parameter.
    private bool ProjectedArgument(IOperation value) =>
        value.Type is INamedTypeSymbol { IsRecord: true, IsGenericType: false, IsSealed: true,
            TypeKind: TypeKind.Class } type &&
        value.Parent is IArgumentOperation
        {
            ArgumentKind: ArgumentKind.Explicit, Parameter: { RefKind: RefKind.None } parameter,
            InConversion.IsIdentity: true,
            Parent: IInvocationOperation { IsVirtual: false, TargetMethod:
                { IsStatic: true, IsGenericMethod: false, MethodKind: MethodKind.Ordinary,
                    IsExtern: false, RefKind: RefKind.None } target }
        } argument && argument.Value == value &&
        SymbolEqualityComparer.Default.Equals(parameter.Type, type) &&
        SymbolEqualityComparer.Default.Equals(target.ContainingAssembly, compilation.Assembly) &&
        Scalar(target.ReturnType) && ProjectionOwner(type);

    // A get-only scalar path on a source record needs no permission to copy
    // or return the record. For closed generic models require Immutability
    // opt-in and check the substituted storage, including unrelated fields.
    private bool ProjectedStorage(IPropertySymbol property)
    {
        var type = property.ContainingType;
        if (type is not { IsSealed: true, TypeKind: TypeKind.Class } ||
            !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly)
            || contracts.Mutable(type) || !AutomaticProperty(property)) return false;
        bool optedIn = contracts.Immutable(type);
        if (optedIn ? property.SetMethod is { IsInitOnly: false } ||
                       type.BaseType?.SpecialType != SpecialType.System_Object || !SafeTypeInitialization(type) :
            type.IsGenericType || !type.IsRecord || property.SetMethod != null || !ProjectionOwner(type)) return false;

        // Explicit layout could alias a readonly backing field with a writable one.
        // Don't infer independent storage from accessor syntax in that case.
        foreach (var attribute in type.GetAttributes())
            if (attribute.AttributeClass?.Name == "StructLayoutAttribute") return false;

        bool stored = false;
        foreach (var member in type.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (--useBudget < 0) return false;
            if (member.IsStatic) continue;
            if (member is IFieldSymbol field)
            {
                if (field.IsReadOnly && SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property))
                    stored = true;
                if (optedIn && (!field.IsReadOnly || field.RefKind != RefKind.None ||
                    field.IsFixedSizeBuffer || !Input(field.Type))) return false;
            }
            else if (optedIn && member is IEventSymbol or IPropertySymbol { ReturnsByRef: true } or
                IMethodSymbol { ReturnsByRef: true } or IMethodSymbol { MethodKind: MethodKind.Destructor })
                return false;
        }
        return stored;
    }

    // A CLR test for a concrete sealed class does not run an implementation
    // of IDynamicInterfaceCastable. Never extend this to interface tests.
    private bool ConcreteTest(ITypeSymbol? type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: true, IsComImport: false } &&
        SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly);
}
