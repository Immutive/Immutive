using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;
using System.Reflection;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    private void InspectConstructor(IMethodSymbol method, Location site, int depth)
    {
        var type = method.ContainingType;
        if (method.IsExtern || !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) ||
            type.DeclaringSyntaxReferences.IsEmpty)
        {
            Report(PurityAnalyzer.Unknown, site, "no source constructor in this compilation");
            return;
        }

        if (!Row(type) || method.Parameters.Any(p => p.RefKind != RefKind.None || !Input(p.Type)))
            Report(PurityAnalyzer.Unknown, site, "unverified storage or constructor parameter");

        // A zero-initialized struct has no executable initializers. For a
        // class, even an implicit parameterless constructor runs them.
        if (method.IsImplicitlyDeclared && type.IsValueType && method.Parameters.IsEmpty) return;
        var declaration = method.DeclaringSyntaxReferences is { Length: 1 } syntax ? syntax[0].GetSyntax(token) : null;
        if (declaration is ConstructorDeclarationSyntax ctor)
        {
            var model = compilation.GetSemanticModel(ctor.SyntaxTree);
            if (model.GetOperation(ctor, token) is not IConstructorBodyOperation body ||
                body.BlockBody == null && body.ExpressionBody == null)
            {
                Report(PurityAnalyzer.Unknown, site, "missing constructor body");
                return;
            }
            // The delegated constructor runs the initializers, exactly once.
            if (ctor.Initializer?.IsKind(SyntaxKind.ThisConstructorInitializer) != true)
                InspectInitializers(method, depth);
            Visit(body, method, depth);
            return;
        }

        // The compiler stores positional record parameters directly. Primary
        // constructors and implicit class constructors have no operation body.
        if (declaration is TypeDeclarationSyntax { ParameterList: not null } primary)
        {
            if (primary.BaseList?.Types.OfType<PrimaryConstructorBaseTypeSyntax>().FirstOrDefault() is { } parent)
            {
                var model = compilation.GetSemanticModel(parent.SyntaxTree);
                if (model.GetOperation(parent, token) is { } call) Visit(call, method, depth);
                else Report(PurityAnalyzer.Unknown, site, "unverified primary base call");
            }
        }
        else if (!method.IsImplicitlyDeclared || !method.Parameters.IsEmpty)
        {
            Report(PurityAnalyzer.Unknown, site, "unsupported synthesized constructor");
            return;
        }
        InspectInitializers(method, depth);
    }

    // Roslyn exposes these operations separately from the constructor body.
    // Look in every part, including generated parts, but not in nested types.
    private void InspectInitializers(IMethodSymbol method, int depth)
    {
        foreach (var part in method.ContainingType.DeclaringSyntaxReferences)
        {
            if (part.GetSyntax(token) is not TypeDeclarationSyntax declaration) continue;
            foreach (var member in declaration.Members)
            {
                token.ThrowIfCancellationRequested();
                if (remaining < 0 || assumptions.IsEmpty && result?.Descriptor == PurityAnalyzer.Effect) return;
                if (member is FieldDeclarationSyntax field &&
                    !field.Modifiers.Any(SyntaxKind.StaticKeyword) && !field.Modifiers.Any(SyntaxKind.ConstKeyword))
                {
                    foreach (var variable in field.Declaration.Variables)
                        if (variable.Initializer is { } value) InspectValue(value);
                }
                else if (member is PropertyDeclarationSyntax { Initializer: { } init } property &&
                         !property.Modifiers.Any(SyntaxKind.StaticKeyword))
                    InspectValue(init);
            }
        }

        void InspectValue(EqualsValueClauseSyntax syntax)
        {
            var model = compilation.GetSemanticModel(syntax.SyntaxTree);
            // Roslyn filters diagnostics outside a constructor's span during
            // live analysis. Keep the expression as a related location even
            // when it lives in another file or calls a helper.
            bool previous = inRootInitializer;
            inRootInitializer |= path.Count == 1;
            if (model.GetOperation(syntax, token) is ISymbolInitializerOperation initializer)
                Visit(initializer.Value, method, depth + 1);
            else
                Report(PurityAnalyzer.Unknown, syntax.GetLocation(), "unverified instance initializer");
            inRootInitializer = previous;
        }
    }

    // Only a direct assignment to this object's readonly field or automatic
    // storage is local. In particular, an init accessor can contain user code.
    private bool Initialize(ISimpleAssignmentOperation assignment, IMethodSymbol owner)
    {
        if (assignment.Target is not IMemberReferenceOperation
            { Instance: IInstanceReferenceOperation receiver } target) return false;
        var type = target.Member.ContainingType;
        bool own = owner.MethodKind == MethodKind.Constructor &&
            receiver.ReferenceKind == InstanceReferenceKind.ContainingTypeInstance &&
            SymbolEqualityComparer.Default.Equals(type, owner.ContainingType);
        bool fresh = receiver.ReferenceKind == InstanceReferenceKind.ImplicitReceiver &&
            assignment.Parent is IObjectOrCollectionInitializerOperation { Parent: IObjectCreationOperation creation } &&
            SymbolEqualityComparer.Default.Equals(type, creation.Type);
        if (!own && !fresh) return false;
        if (target.Member is IFieldSymbol field)
            return own && field.IsReadOnly && !field.IsStatic && Row(type);
        if (target.Member is not IPropertySymbol property) return false;
        if (property.SetMethod is { } setter)
        {
            if (contracts.Boundary(setter))
            {
                ReportBoundary(target, setter);
                return false;
            }
            if (!setter.IsInitOnly || setter.IsVirtual || setter.IsExtern ||
                (setter.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0) return false;
        }
        else if (!own) return false;
        return StoredProperty(property);
    }

    private static IOperation.OperationList.Enumerator SkipTarget(ISimpleAssignmentOperation assignment)
    {
        var children = assignment.ChildOperations.GetEnumerator();
        children.MoveNext(); // Target, then Value (including the bound conversion).
        return children;
    }

    // A primary parameter referenced inside an instance member is backed by
    // compiler storage. Row verifies this storage, including its readonly flag.
    private bool PrimaryInput(IParameterSymbol parameter, IMethodSymbol owner) =>
        !owner.IsStatic && owner.MethodKind is MethodKind.PropertyGet or MethodKind.Ordinary &&
        parameter is { RefKind: RefKind.None, ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } ctor } &&
        SymbolEqualityComparer.Default.Equals(ctor.ContainingType, owner.ContainingType) &&
        ctor.DeclaringSyntaxReferences is { Length: 1 } sources && sources[0].GetSyntax(token) is TypeDeclarationSyntax &&
        Row(owner.ContainingType) && Input(parameter.Type);
}
