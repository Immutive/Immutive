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

        if (!Row(type) || method.Parameters.Any(p => p.RefKind != RefKind.None || !StorageInput(p.Type)))
            Report(PurityAnalyzer.Unknown, site, "unverified storage or constructor parameter");

        // A zero-initialized struct has no executable initializers. For a
        // class, even an implicit parameterless constructor runs them.
        if (method.IsImplicitlyDeclared && type.IsValueType && method.Parameters.IsEmpty) return;
        var declaration = method.DeclaringSyntaxReferences is { Length: 1 } syntax ? syntax[0].GetSyntax(token) : null;
        if (declaration is ConstructorDeclarationSyntax ctor)
        {
            var model = Model(ctor.SyntaxTree);
            if (model.GetOperation(ctor, token) is not IConstructorBodyOperation body ||
                body.BlockBody == null && body.ExpressionBody == null)
            {
                Report(PurityAnalyzer.Unknown, site, "missing constructor body");
                return;
            }
            // A delegated constructor runs the initializers. A record copy
            // constructor copies existing state without running them at all.
            if (ctor.Initializer?.IsKind(SyntaxKind.ThisConstructorInitializer) != true && !RecordCopy(method))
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
                var model = Model(parent.SyntaxTree);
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

    private static bool RecordCopy(IMethodSymbol ctor) =>
        ctor.ContainingType is { IsRecord: true, IsReferenceType: true } type &&
        ctor.Parameters.Length == 1 && ctor.Parameters[0].RefKind == RefKind.None &&
        SymbolEqualityComparer.Default.Equals(ctor.Parameters[0].Type, type);

    // Roslyn visits the operand and initializer as children of a with
    // expression. The clone and the copy constructor are implicit calls.
    private IMethodSymbol? CheckWith(IWithOperation update)
    {
        if (update.Type is not INamedTypeSymbol type || !Row(type) ||
            !SymbolEqualityComparer.Default.Equals(type, update.Operand.Type))
        {
            Report(PurityAnalyzer.Unknown, update.Syntax.GetLocation(), "unverified storage for with expression");
            return null;
        }

        // Struct copies never call user constructors, even for a record
        // struct declaring a constructor that accepts its own type.
        if (type.IsValueType) return null;
        CheckNull(update, update.Operand);
        if (!type.IsRecord || update.CloneMethod is not
                { IsImplicitlyDeclared: true, IsVirtual: false, IsStatic: false } clone ||
            !SymbolEqualityComparer.Default.Equals(clone.ContainingType, type) ||
            type.InstanceConstructors.FirstOrDefault(RecordCopy) is not { } copy)
        {
            Report(PurityAnalyzer.Unknown, update.Syntax.GetLocation(), "unverified record clone");
            return null;
        }

        if (contracts.Boundary(clone))
        {
            Report(PurityAnalyzer.Effect, update.Syntax.GetLocation(), $"copies [Impure] {type.Name}");
            return null;
        }
        if (contracts.Boundary(copy))
        {
            ReportBoundary(update, copy);
            return null;
        }

        // The synthesized constructor only copies fields verified by Row.
        // Inspect a user body through the usual call graph and depth limit.
        return copy.IsImplicitlyDeclared ? null : copy;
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
            var model = Model(syntax.SyntaxTree);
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
            SymbolEqualityComparer.Default.Equals(type, owner.ContainingType.OriginalDefinition);
        bool fresh = receiver.ReferenceKind == InstanceReferenceKind.ImplicitReceiver &&
            assignment.Parent is IObjectOrCollectionInitializerOperation { Parent: IObjectCreationOperation or IWithOperation } init &&
            SymbolEqualityComparer.Default.Equals(type, init.Type);
        if (!own && !fresh) return false;
        if (target.Member is IFieldSymbol field)
            return own && field.IsReadOnly && !field.IsStatic && Row(owner.ContainingType);
        if (target.Member is not IPropertySymbol { IsIndexer: false } property) return false;
        if (property.SetMethod is not { } setter) return own && StoredProperty(property);

        // A simple assignment invokes only the setter. Even when we cannot
        // verify it, descending into the getter could report an unrelated read.
        if (contracts.Boundary(setter))
            ReportBoundary(target, setter);
        else if (!setter.IsInitOnly || setter.IsVirtual || setter.IsExtern ||
                 (setter.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0 ||
                 property.PartialImplementationPart != null || !StoredProperty(property))
            Report(PurityAnalyzer.Unknown, target.Syntax.GetLocation(), "unverified property initialization");
        return true;
    }

    // No user Deconstruct, conversion, setter or receiver may be hidden by
    // skipping the left side. Visit each expression on the right.
    private bool InitializeTuple(IDeconstructionAssignmentOperation assignment, IMethodSymbol owner)
    {
        // Roslyn inserts an identity conversion to erase inferred tuple
        // element names. An element conversion or Deconstruct is different.
        var value = assignment.Value;
        if (value is IConversionOperation { IsImplicit: true, Conversion.IsIdentity: true, OperatorMethod: null } cast)
            value = cast.Operand;
        if (owner.MethodKind != MethodKind.Constructor || !Row(owner.ContainingType) ||
            assignment.Target is not ITupleOperation { Elements.Length: >= 2 and <= 7 } targets ||
            value is not ITupleOperation values || targets.Elements.Length != values.Elements.Length)
            return false;

        for (int i = 0; i < targets.Elements.Length; i++)
        {
            if (targets.Elements[i] is not IMemberReferenceOperation
                    { Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } } slot ||
                !SymbolEqualityComparer.Default.Equals(slot.Member.ContainingType, owner.ContainingType.OriginalDefinition) ||
                !SymbolEqualityComparer.Default.Equals(slot.Type, values.Elements[i].Type) ||
                slot.Member is not IFieldSymbol { IsStatic: false, IsReadOnly: true, RefKind: RefKind.None } &&
                !(slot.Member is IPropertySymbol { IsIndexer: false, SetMethod: null } property && StoredProperty(property)))
                return false;
        }
        return true;
    }

    private static IOperation.OperationList.Enumerator SkipTarget(IAssignmentOperation assignment)
    {
        // InitializeTuple already checked exact field types and excluded
        // element conversions. The tuple itself can still contain open type
        // parameters, so visit each bound expression directly.
        if (assignment is IDeconstructionAssignmentOperation tuple)
            return (tuple.Value is IConversionOperation cast ? cast.Operand : tuple.Value).ChildOperations.GetEnumerator();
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
