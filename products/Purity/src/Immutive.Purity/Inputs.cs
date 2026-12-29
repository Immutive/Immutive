using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    private readonly Dictionary<INamedTypeSymbol, bool> rows = new(SymbolEqualityComparer.Default);
    private int inputBudget = 256;

    private bool Input(ITypeSymbol? type) => Scalar(type) || Row(type) || Sequence(type);

    // An opt-in never substitutes for a structural check. The two analyzers
    // run independently and diagnostics can be suppressed by a consumer.
    private bool Immutable(INamedTypeSymbol type)
    {
        var marker = compilation.Assembly.GetTypeByMetadataName("Immutive.Immutability.ImmutableAttribute");
        return marker != null && type.GetAttributes().Any(a =>
            SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker));
    }

    private bool Row(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol { IsGenericType: false, IsRefLikeType: false,
                TypeKind: TypeKind.Class or TypeKind.Struct } row ||
            !SymbolEqualityComparer.Default.Equals(row.ContainingAssembly, compilation.Assembly)) return false;
        if (rows.TryGetValue(row, out bool known)) return known;
        if (--inputBudget < 0) return false;
        rows.Add(row, false); // Cyclic models stay unverified.
        if (row.StaticConstructors.Length != 0 || row.DeclaringSyntaxReferences.IsEmpty ||
            row.IsReferenceType && (!row.IsSealed || row.BaseType?.SpecialType != SpecialType.System_Object ||
                                    !Immutable(row))) return false;
        foreach (var member in row.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (member.IsStatic) continue;
            if (member is IEventSymbol or IPropertySymbol { ReturnsByRef: true } or IMethodSymbol { ReturnsByRef: true })
                return false;
            if (member is IFieldSymbol field &&
                (--inputBudget < 0 || !field.IsReadOnly || field.RefKind != RefKind.None ||
                 field.IsFixedSizeBuffer || !Input(field.Type))) return false;
        }
        return rows[row] = true;
    }

    private bool Receiver(IMethodSymbol method) =>
        Row(method.ContainingType) && (method.ContainingType.IsReferenceType || method.IsReadOnly ||
                                      Immutable(method.ContainingType));

    private void CheckNull(IOperation access, IOperation? receiver)
    {
        if (receiver?.Type?.IsReferenceType == true && receiver is not IInstanceReferenceOperation &&
            !(receiver is IParameterReferenceOperation p && Guards.IsNonNull(receiver, p.Parameter)))
            Report(PurityAnalyzer.MayThrow, access.Syntax.GetLocation(), "instance access (exclude null)");
    }

    private bool StoredProperty(IPropertySymbol property)
    {
        if (property.IsStatic || !Row(property.ContainingType) || !Input(property.Type) ||
            property.RefKind != RefKind.None || property.GetMethod is not { IsVirtual: false, IsAbstract: false } ||
            (property.GetMethod.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0 ||
            property.DeclaringSyntaxReferences is not { Length: 1 } sources) return false;
        // Only compiler storage. A custom getter can read the clock even in
        // an immutable type, so inspect its body through the normal call path.
        var syntax = sources[0].GetSyntax(token);
        return syntax is ParameterSyntax ||
            syntax is PropertyDeclarationSyntax { AccessorList: { } list, ExpressionBody: null } &&
            list.Accessors.All(a => a.Body == null && a.ExpressionBody == null) &&
            property.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(f =>
                SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property));
    }

    public Diagnostic? CheckLambda(IAnonymousFunctionOperation lambda, Location entry)
    {
        root = entry;
        path.Add("lambda");
        var method = lambda.Symbol;
        if (method.IsAsync || method.RefKind != RefKind.None || !Scalar(method.ReturnType) ||
            method.Parameters.Any(p => p.RefKind != RefKind.None || !Input(p.Type)))
            Report(PurityAnalyzer.Unknown, entry, "unsupported lambda signature");
        else
            Visit(lambda.Body, method, 0);
        return result;
    }
}
