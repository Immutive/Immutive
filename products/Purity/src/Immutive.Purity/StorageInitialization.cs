using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Reflection;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // A cached empty snapshot may store a default comparer. No authorization
    // to invoke that comparer, read the snapshot or return its identity follows
    // from verifying the allocation alone.
    private bool StorageInitialization(INamedTypeSymbol type, IOperation value)
    {
        if (EmptyAllocation(value, type)) return true;
        // Roslyn represents target-typed new as an implicit conversion even
        // when the constructor and the destination have the exact same type.
        if (value is IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsUserDefined: false,
                Operand: IObjectCreationOperation created } castValue &&
            SymbolEqualityComparer.Default.Equals(castValue.Type, created.Type))
            value = created;
        if (EmptyFrameworkValue(value)) return true;
        if (value is not IObjectCreationOperation
            {
                Constructor: { IsExtern: false, IsImplicitlyDeclared: false } ctor,
                Initializer: null, Arguments.Length: > 0 and <= 8
            } creation ||
            type is not { IsSealed: true, TypeKind: TypeKind.Class, BaseType.SpecialType: SpecialType.System_Object } ||
            !SymbolEqualityComparer.Default.Equals(type, ctor.ContainingType) ||
            contracts.Boundary(ctor) || (ctor.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0 ||
            ctor.DeclaringSyntaxReferences is not { Length: 1 } sources ||
            sources[0].GetSyntax(token) is not ConstructorDeclarationSyntax { Initializer: null } syntax ||
            !PlainStorage(type)) return false;

        foreach (var arg in creation.Arguments)
        {
            token.ThrowIfCancellationRequested();
            if (--inputBudget < 0 || arg is not { Parameter.RefKind: RefKind.None,
                ArgumentKind: ArgumentKind.Explicit, InConversion.IsUserDefined: false }) return false;
            var item = arg.Value;
            if (item is IConversionOperation { IsImplicit: true, OperatorMethod: null,
                    Conversion: { IsReference: true, IsUserDefined: false } } cast) item = cast.Operand;
            if (!(Scalar(item.Type) && item.ConstantValue.HasValue || EmptyFrameworkValue(item))) return false;
        }

        if (Model(syntax.SyntaxTree).GetOperation(syntax, token) is not IConstructorBodyOperation body ||
            (body.BlockBody ?? body.ExpressionBody) is not { } block) return false;
        foreach (var operation in block.Operations)
        {
            token.ThrowIfCancellationRequested();
            if (--inputBudget < 0 || operation is not IExpressionStatementOperation
                {
                    Operation: ISimpleAssignmentOperation
                    {
                        IsRef: false, Value: IParameterReferenceOperation { Parameter: { RefKind: RefKind.None } parameter },
                        Target: IMemberReferenceOperation
                        {
                            Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance },
                            Member: { IsStatic: false } slot
                        } target
                    }
                } || !SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, ctor) ||
                !SymbolEqualityComparer.Default.Equals(parameter.Type, target.Type) ||
                !SymbolEqualityComparer.Default.Equals(slot.ContainingType, type)) return false;

            if (slot is IFieldSymbol { RefKind: RefKind.None, IsReadOnly: true, IsFixedSizeBuffer: false }) continue;
            if (slot is not IPropertySymbol { SetMethod: null, GetMethod: { IsExtern: false } } property ||
                !AutomaticProperty(property)) return false;
        }
        return true;
    }

    private bool PlainStorage(INamedTypeSymbol type)
    {
        foreach (var member in type.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (--inputBudget < 0 || member is IMethodSymbol { MethodKind: MethodKind.Destructor }) return false;
        }
        foreach (var part in type.DeclaringSyntaxReferences)
        {
            if (part.GetSyntax(token) is not TypeDeclarationSyntax { ParameterList: null } syntax) return false;
            foreach (var member in syntax.Members)
            {
                token.ThrowIfCancellationRequested();
                if (--inputBudget < 0) return false;
                if (member is PropertyDeclarationSyntax { Initializer: not null } prop &&
                    !prop.Modifiers.Any(SyntaxKind.StaticKeyword)) return false;
                if (member is BaseFieldDeclarationSyntax field &&
                    !field.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    foreach (var variable in field.Declaration.Variables)
                        if (--inputBudget < 0 || variable.Initializer != null) return false;
                }
            }
        }
        return true;
    }

    private bool EmptyFrameworkValue(IOperation value)
    {
        if (value is IPropertyReferenceOperation { Instance: null, Property: { IsStatic: true, Name: "Default",
                ContainingType: { Name: "EqualityComparer", Arity: 1 } comparer } })
            return FrameworkType(comparer.OriginalDefinition, "System.Collections.Generic.EqualityComparer`1") ||
                   LibraryType(comparer, "System.Collections", "System.Collections.Generic.EqualityComparer`1");

        var container = value switch
        {
            IFieldReferenceOperation { Instance: null, Field: { Name: "Empty", IsStatic: true, IsReadOnly: true } field } => field.ContainingType,
            IPropertyReferenceOperation { Instance: null, Property: { Name: "Empty", IsStatic: true, SetMethod: null } property } => property.ContainingType,
            _ => null
        };
        return container is { Name: "ImmutableList" or "ImmutableArray" or "ImmutableQueue" or "ImmutableHashSet" or "ImmutableDictionary" } &&
            SymbolEqualityComparer.Default.Equals(value.Type, container) &&
            LibraryType(container, "System.Collections.Immutable", "System.Collections.Immutable." + container.MetadataName);
    }
}
