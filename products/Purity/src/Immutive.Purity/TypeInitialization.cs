using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;
using System.Reflection;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Every edge is checked against the current compilation. Use the open
    // definition so that changing a type argument cannot hide a cycle. The
    // expression grammar below never relies on the value or behavior of T.
    private SearchState<INamedTypeSymbol> initializations;

    private bool SafeTypeInitialization(INamedTypeSymbol type)
    {
        if (type.StaticConstructors.IsEmpty) return true;
        type = type.OriginalDefinition;
        if (initializations.TryGetValue(type, out bool known)) return known;
        if (type.StaticConstructors.Length != 1 || !type.StaticConstructors[0].IsImplicitlyDeclared ||
            !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) ||
            type.DeclaringSyntaxReferences.IsEmpty || --inputBudget < 0 || !HasStack()) return false;
        initializations.Set(type, false);
        foreach (var part in type.DeclaringSyntaxReferences)
        {
            token.ThrowIfCancellationRequested();
            if (--inputBudget < 0 || !compilation.ContainsSyntaxTree(part.SyntaxTree) ||
                part.GetSyntax(token) is not TypeDeclarationSyntax declaration ||
                (remaining -= declaration.Members.Count) < 0) return false;
            foreach (var member in declaration.Members)
            {
                token.ThrowIfCancellationRequested();
                if (member is BaseFieldDeclarationSyntax field && field.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    foreach (var variable in field.Declaration.Variables)
                    {
                        if (--inputBudget < 0) return false;
                        if (variable.Initializer is { } initializer && (field is not FieldDeclarationSyntax ||
                            !CheckStaticValue(type, initializer))) return false;
                    }
                }
                else if (member is PropertyDeclarationSyntax { Initializer: { } init } property &&
                         property.Modifiers.Any(SyntaxKind.StaticKeyword) && !CheckStaticValue(type, init))
                    return false;
            }
        }
        return initializations.Set(type, true);
    }

    private bool CheckStaticValue(INamedTypeSymbol type, EqualsValueClauseSyntax initializer)
    {
        var model = Model(initializer.SyntaxTree);
        var slot = model.GetDeclaredSymbol(initializer.Parent!, token);
        if (slot == null || !StaticStorage(slot)) return false;
        bool scalar = ScalarType(slot);
        if (!scalar && initializer.Value is not (BaseObjectCreationExpressionSyntax or MemberAccessExpressionSyntax))
            return false;
        var value = model.GetOperation(initializer, token) switch
        {
            IFieldInitializerOperation field => field.Value,
            IPropertyInitializerOperation property => property.Value,
            _ => null
        };
        if (value == null) return false;
        if (!scalar) return StorageInitialization(type, value);
        if (value.ConstantValue.HasValue && Scalar(value.Type)) return true;

        // Do not accept a potentially throwing expression. The runtime wraps
        // an initializer failure and remembers it for later attempts.
        foreach (var node in value.DescendantsAndSelf())
        {
            token.ThrowIfCancellationRequested();
            if (--remaining < 0) return false;
            if (node.ConstantValue.HasValue && (Scalar(node.Type) || node.Type == null)) continue;
            if (!Scalar(node.Type)) return false;
            switch (node)
            {
                case IFieldReferenceOperation read when EarlierOrVerified(read.Field):
                case IPropertyReferenceOperation access when EarlierOrVerified(access.Property):
                case IConversionOperation { OperatorMethod: null } cast
                    when Scalar(cast.Operand.Type) && !Arithmetic.Risk(cast):
                case IUnaryOperation { OperatorMethod: null, IsLifted: false, IsChecked: false }:
                case IBinaryOperation { OperatorMethod: null, IsLifted: false } binary
                    when Scalar(binary.LeftOperand.Type) && Scalar(binary.RightOperand.Type) &&
                        (binary.Type?.SpecialType != SpecialType.System_String ||
                         binary.LeftOperand.Type?.SpecialType == SpecialType.System_String &&
                         binary.RightOperand.Type?.SpecialType == SpecialType.System_String) &&
                        Arithmetic.Risk(binary) == null:
                case IConditionalOperation { IsRef: false }:
                    break;
                default:
                    return false;
            }
        }
        return true;

        // Within a part the order is textual. No order between partial
        // declarations is assumed. Re-entering another active type fails.
        bool EarlierOrVerified(ISymbol dependency)
        {
            if (!ScalarSlot(dependency)) return false;
            if (!SymbolEqualityComparer.Default.Equals(type, dependency.ContainingType.OriginalDefinition))
                return SafeTypeInitialization(dependency.ContainingType);
            var syntax = dependency.DeclaringSyntaxReferences[0];
            return SymbolEqualityComparer.Default.Equals(type, dependency.ContainingType) &&
                syntax.SyntaxTree == initializer.SyntaxTree && syntax.Span.End <= initializer.SpanStart &&
                syntax.GetSyntax(token).FirstAncestorOrSelf<TypeDeclarationSyntax>()?.Span ==
                    initializer.FirstAncestorOrSelf<TypeDeclarationSyntax>()?.Span;
        }
    }

    private static bool ScalarType(ISymbol member) =>
        member is IFieldSymbol field && Scalar(field.Type) ||
        member is IPropertySymbol property && Scalar(property.Type);

    private bool ScalarSlot(ISymbol member) => ScalarType(member) && StaticStorage(member);

    private bool StaticStorage(ISymbol member)
    {
        if (!member.IsStatic || member.DeclaringSyntaxReferences is not { Length: 1 } sources ||
            !SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, compilation.Assembly) ||
            !compilation.ContainsSyntaxTree(sources[0].SyntaxTree)) return false;
        return member switch
        {
            IFieldSymbol { IsReadOnly: true, RefKind: RefKind.None } field =>
                field.GetAttributes().IsEmpty &&
                contracts.Declared(field.ContainingType) is not (Selection.Impure or Selection.Conflict) &&
                sources[0].GetSyntax(token) is VariableDeclaratorSyntax { Initializer: not null },
            IPropertySymbol { IsIndexer: false, RefKind: RefKind.None, SetMethod: null, GetMethod: { IsExtern: false } getter,
                PartialImplementationPart: null, PartialDefinitionPart: null } property =>
                !contracts.Boundary(getter) &&
                (getter.MethodImplementationFlags & MethodImplAttributes.Synchronized) == 0 &&
                sources[0].GetSyntax(token) is PropertyDeclarationSyntax { Initializer: not null,
                    AccessorList.Accessors: { Count: 1 } accessors } declaration &&
                accessors[0] is { Body: null, ExpressionBody: null } &&
                !declaration.AttributeLists.Any(a => a.Target?.Identifier.ValueText == "field"),
            _ => false
        };
    }

    // An object sentinel, or an instance of the declaring class with only
    // an implicit empty constructor, can be allocated without reading state.
    // Never use this to allow a read of the resulting non-scalar field.
    private bool EmptyAllocation(IOperation value, INamedTypeSymbol type)
    {
        if (value is IConversionOperation { OperatorMethod: null, IsImplicit: true } cast) value = cast.Operand;
        if (value is not IObjectCreationOperation { Constructor: { } ctor, Initializer: null, Arguments.IsEmpty: true })
            return false;
        if (ctor.ContainingType.SpecialType == SpecialType.System_Object) return true;
        if (!ctor.IsImplicitlyDeclared || contracts.Boundary(ctor) || type.BaseType?.SpecialType != SpecialType.System_Object ||
            !SymbolEqualityComparer.Default.Equals(type, ctor.ContainingType)) return false;
        foreach (var member in type.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (--inputBudget < 0 || !member.IsStatic &&
                member is IFieldSymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Destructor })
                return false;
        }
        return true;
    }
}
