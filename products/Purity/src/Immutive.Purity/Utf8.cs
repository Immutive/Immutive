using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // A readonly slot can hold a mutable object. The exact framework
    // constructor yields a read-only UTF8Encoding with built-in fallbacks.
    // Its mutable clones, derived types and object initializers do not qualify.
    private IFieldSymbol? Utf8Initializer(INamedTypeSymbol type)
    {
        if (!type.IsStatic || type.IsGenericType || type.DeclaringSyntaxReferences.Length != 1 ||
            type.StaticConstructors.Length != 1 || !type.StaticConstructors[0].IsImplicitlyDeclared) return null;
        var source = type.DeclaringSyntaxReferences[0];
        if (!compilation.ContainsSyntaxTree(source.SyntaxTree) ||
            source.GetSyntax(token) is not ClassDeclarationSyntax body || (inputBudget -= body.Members.Count) < 0) return null;

        // Account for the whole initializer, including events, auto-properties,
        // explicit static constructors and additional field declarators.
        VariableDeclaratorSyntax? slot = null;
        foreach (var member in body.Members)
        {
            if (member is MethodDeclarationSyntax) continue;
            if (slot != null || member is not FieldDeclarationSyntax { Declaration.Variables.Count: 1 } declaration)
                return null;
            slot = declaration.Declaration.Variables[0];
        }
        if (slot?.Initializer == null) return null;
        var model = Model(source.SyntaxTree);
        if (model.GetDeclaredSymbol(slot, token) is not IFieldSymbol { IsStatic: true, IsReadOnly: true,
                DeclaredAccessibility: Accessibility.Private or Accessibility.Internal,
                Type: INamedTypeSymbol { Name: "UTF8Encoding" } encoder } field ||
            !field.GetAttributes().IsEmpty ||
            !Utf8Type(encoder) ||
            model.GetOperation(slot.Initializer, token) is not IFieldInitializerOperation init) return null;
        var value = init.Value;
        if (value is IConversionOperation { OperatorMethod: null, IsImplicit: true } cast) value = cast.Operand;
        return value is IObjectCreationOperation { Constructor: { } ctor, Initializer: null } creation &&
            SymbolEqualityComparer.Default.Equals(ctor.ContainingType, encoder) &&
            creation.Arguments.Length <= 2 && creation.Arguments.All(a =>
                a.Value is ILiteralOperation { ConstantValue.Value: bool }) ? field : null;
    }

    // Runtime references define this type in CoreLib. SDK references expose
    // the same API through System.Text.Encoding.Extensions.
    private bool Utf8Type(INamedTypeSymbol type) =>
        FrameworkType(type, "System.Text.UTF8Encoding") ||
        LibraryType(type, "System.Text.Encoding.Extensions", "System.Text.UTF8Encoding");

    private bool EncodingOperation(IOperation operation)
    {
        switch (operation)
        {
            case IRelationalPatternOperation { InputType.SpecialType: SpecialType.System_Byte,
                    Value.Type.SpecialType: SpecialType.System_Byte }:
                return true;
            // An array's built-in foreach performs no user enumeration or
            // element conversions here. Visit the source and body normally.
            case IForEachLoopOperation loop:
                return ByteLoop(loop);
            case IConversionOperation { Parent: IForEachLoopOperation parent } cast:
                return parent.Collection == cast && ByteLoop(parent);
            case IInvocationOperation { TargetMethod: { Name: "GetBytes" or "GetByteCount", IsStatic: false,
                    Parameters.Length: 1 } method, Instance: IFieldReferenceOperation } call
                when method.Parameters[0].Type.SpecialType == SpecialType.System_String &&
                    (method.Name == "GetByteCount" || call.Parent is IConversionOperation
                        { Parent: IForEachLoopOperation each } && ByteLoop(each)) &&
                    (FrameworkType(method.ContainingType, "System.Text.Encoding") || Utf8Type(method.ContainingType)) &&
                    !InterceptedQuery(call):
                Report(PurityAnalyzer.MayThrow, call.Syntax.GetLocation(), "null or invalid text for UTF-8 encoding");
                return true;
            case IFieldReferenceOperation { Field: { IsStatic: true, IsReadOnly: true, Type.Name: "UTF8Encoding" } field,
                    Parent: IInvocationOperation { TargetMethod.Name: "GetBytes" or "GetByteCount" } use } read:
                return use.Instance == read && SymbolEqualityComparer.Default.Equals(field, Utf8Initializer(field.ContainingType));
            default:
                return false;
        }
    }

    private static bool ByteLoop(IForEachLoopOperation loop) =>
        loop.Locals.Length == 1 && loop.Locals[0] is { Type.SpecialType: SpecialType.System_Byte, RefKind: RefKind.None } &&
        loop is { IsAsynchronous: false,
            Collection: IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsReference: true,
                Type.SpecialType: SpecialType.System_Collections_IEnumerable,
                Operand: IInvocationOperation { TargetMethod.Name: "GetBytes",
                    Type: IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Byte } } } };
}
