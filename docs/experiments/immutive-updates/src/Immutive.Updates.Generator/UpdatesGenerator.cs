using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Immutive.Updates.Generator;

[Generator(LanguageNames.CSharp)]
public sealed partial class UpdatesGenerator : IIncrementalGenerator
{
    private const string Marker = "Immutive.Updates.GenerateUpdatesAttribute";
    private const string Factory = "Immutive.Invariants.GenerateInvariantFactoryAttribute";

    private static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new(id, title, message, "Immutive.Updates", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor BadContainer = Rule("UPD001", "Invalid update type",
        "Declare a public or internal top-level, non-generic, mutable partial struct for updates");
    private static readonly DiagnosticDescriptor BadMethod = Rule("UPD002", "Invalid update projection",
        "Use a static, non-generic, expression-bodied method with one by-value parameter returning a property path or tuple of paths");
    private static readonly DiagnosticDescriptor Multiple = Rule("UPD003", "Multiple update projections",
        "Declare only one [GenerateUpdates] method in '{0}', including its other partial declarations");
    private static readonly DiagnosticDescriptor BadPath = Rule("UPD004", "Invalid update path",
        "Column '{0}' must read a direct chain of public instance properties from '{1}'");
    private static readonly DiagnosticDescriptor BadModel = Rule("UPD005", "Invalid update model",
        "'{0}' must be a non-nullable, sealed [GenerateInvariantFactory] model in this compilation, accessible to the update type");
    private static readonly DiagnosticDescriptor Overlap = Rule("UPD006", "Overlapping update targets",
        "The path for '{0}' repeats another target or selects both a value and one of its descendants");
    private static readonly DiagnosticDescriptor WrongType = Rule("UPD007", "Column type mismatch",
        "Column '{0}' must have type '{1}' including nullability, but its declared type is '{2}'");
    private static readonly DiagnosticDescriptor Collision = Rule("UPD008", "Update member name conflict",
        "Generated member '{0}' conflicts with another name in '{1}'. Rename the member or change the projection alias");

    // Only text or a diagnostic leaves the semantic transform. Never retain a compilation or symbols.
    private sealed record Output(string HintName, string Source, Diagnostic? Error);
    private sealed class Problem(Diagnostic diagnostic) : Exception
    {
        public readonly Diagnostic Diagnostic = diagnostic;
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var outputs = context.SyntaxProvider.ForAttributeWithMetadataName(
            Marker, static (_, _) => true, static (ctx, token) =>
            {
                try { return Project(ctx, token); }
                catch (Problem e) { return new Output("", "", e.Diagnostic); }
            });
        context.RegisterSourceOutput(outputs, static (spc, output) =>
        {
            if (output.Error is { } error) spc.ReportDiagnostic(error);
            else spc.AddSource(output.HintName, output.Source);
        });
    }

    private static Problem Error(DiagnosticDescriptor rule, Location location, params object[] args) =>
        new(Diagnostic.Create(rule, location, args));

    // Each intermediate node collects the union of its descendants' presence bits.
    private sealed class Node(ITypeSymbol type)
    {
        public readonly ITypeSymbol Type = type;
        public readonly Dictionary<string, Node> Children = new();
        public readonly Dictionary<int, ulong> Masks = new();
        public string? Column;
    }

    private sealed record Column(string Name, ITypeSymbol Type, string Read, int Index)
    {
        public int Word => Index / 64;
        public ulong Bit => 1UL << (Index % 64);
        public string Field => $"__updateValue{Index}";
    }

    private static Output Project(GeneratorAttributeSyntaxContext ctx, CancellationToken token)
    {
        if (ctx.TargetNode is not MethodDeclarationSyntax syntax || ctx.TargetSymbol is not IMethodSymbol method)
            throw Error(BadMethod, ctx.TargetNode.GetLocation());

        var owner = method.ContainingType;
        var location = syntax.Identifier.GetLocation();
        if (syntax.Parent is not StructDeclarationSyntax declaration ||
            !declaration.Modifiers.Any(SyntaxKind.PartialKeyword) ||
            owner.IsReadOnly || owner.IsRefLikeType || owner.IsFileLocal || owner.IsGenericType ||
            owner.ContainingType != null || owner.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal))
            throw Error(BadContainer, location);

        var marker = ctx.Attributes[0].AttributeClass;
        var members = owner.GetMembers();
        if (members.OfType<IMethodSymbol>().Any(m =>
                !SymbolEqualityComparer.Default.Equals(m, method) &&
                m.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker))))
            throw Error(Multiple, location, owner.Name);

        if (!method.IsStatic || method.IsGenericMethod || method.IsAsync || method.ReturnsVoid ||
            method.ReturnsByRef || method.ReturnsByRefReadonly || method.IsExtensionMethod ||
            method.Parameters is not [{ RefKind: RefKind.None }] ||
            syntax.ExpressionBody?.Expression is not { } expression)
            throw Error(BadMethod, location);

        var input = method.Parameters[0];
        var factory = ctx.SemanticModel.Compilation.GetTypeByMetadataName(Factory);
        var root = new Node(input.Type);
        var columns = new List<Column>();
        var names = members.Select(m => m.Name).Append(owner.Name).ToHashSet(StringComparer.Ordinal);
        void Reserve(string name)
        {
            if (!names.Add(name)) throw Error(Collision, location, name, owner.Name);
        }

        void CheckModel(ITypeSymbol type, Location at)
        {
            if (type is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: true, IsGenericType: false,
                    IsFileLocal: false, ContainingType: null } model ||
                model.NullableAnnotation == NullableAnnotation.Annotated ||
                owner.DeclaredAccessibility == Accessibility.Public && model.DeclaredAccessibility != Accessibility.Public ||
                !SymbolEqualityComparer.Default.Equals(model.ContainingAssembly, owner.ContainingAssembly) ||
                model.DeclaringSyntaxReferences.Length != 1 ||
                model.DeclaringSyntaxReferences[0].GetSyntax(token) is not TypeDeclarationSyntax decl ||
                !decl.Modifiers.Any(SyntaxKind.PartialKeyword) || factory == null ||
                !model.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, factory)))
                throw Error(BadModel, at, type.ToDisplayString());
        }

        CheckModel(root.Type, location);
        Reserve("IsEmpty");
        Reserve("TryApply");
        if (Unwrap(expression) is TupleExpressionSyntax tuple)
        {
            if (method.ReturnType is not INamedTypeSymbol { IsTupleType: true } t ||
                tuple.Arguments.Count != t.TupleElements.Length)
                throw Error(BadMethod, location);
            for (int i = 0; i < t.TupleElements.Length; ++i)
            {
                var element = t.TupleElements[i];
                Add(tuple.Arguments[i].Expression, element.Name, element.Type);
            }
        }
        else Add(expression, method.Name, method.ReturnType);

        var extensions = owner.Name + "BatchExtensions";
        if (owner.ContainingNamespace.GetMembers(extensions).Any(m => m is not INamedTypeSymbol { Arity: > 0 }) ||
            columns.Any(c => "Set" + c.Name == extensions || "Clear" + c.Name == extensions))
            throw Error(Collision, location, extensions, owner.ContainingNamespace.ToDisplayString());

        return Emit(owner, root, columns, extensions);

        void Add(ExpressionSyntax target, string name, ITypeSymbol declaredType)
        {
            token.ThrowIfCancellationRequested();
            var at = target.GetLocation();
            var path = new Stack<IPropertySymbol>();
            var current = Unwrap(target);
            while (current is MemberAccessExpressionSyntax access &&
                   ctx.SemanticModel.GetSymbolInfo(access, token).Symbol is IPropertySymbol
                   { IsStatic: false, IsIndexer: false, DeclaredAccessibility: Accessibility.Public,
                     GetMethod.DeclaredAccessibility: Accessibility.Public, SetMethod: null } prop)
            {
                path.Push(prop);
                current = Unwrap(access.Expression);
            }
            if (path.Count == 0 || current is not IdentifierNameSyntax ||
                !SymbolEqualityComparer.Default.Equals(ctx.SemanticModel.GetSymbolInfo(current, token).Symbol, input))
                throw Error(BadPath, at, name, input.Name);

            var node = root;
            var read = "source";
            var index = columns.Count;
            foreach (var property in path)
            {
                if (node.Column != null) throw Error(Overlap, at, name);
                if (node != root && node.Children.Count == 0) CheckModel(node.Type, at);
                if (!SymbolEqualityComparer.Default.Equals(node.Type, property.ContainingType))
                    throw Error(BadPath, at, name, input.Name);
                if (!node.Children.TryGetValue(property.Name, out var child))
                    node.Children.Add(property.Name, child = new Node(property.Type));
                node = child;
                int word = index / 64;
                node.Masks[word] = node.Masks.GetValueOrDefault(word) | (1UL << (index % 64));
                read += ".@" + property.Name;
            }

            if (node.Children.Count != 0 || node.Column != null) throw Error(Overlap, at, name);
            if (!SymbolEqualityComparer.IncludeNullability.Equals(node.Type, declaredType))
                throw Error(WrongType, at, name, TypeName(node.Type), TypeName(declaredType));

            var column = new Column(name, node.Type, read, index);
            node.Column = name;
            if (column.Bit == 1) Reserve(Mask(column.Word));
            Reserve(column.Field);
            Reserve("Set" + name);
            Reserve("Has" + name);
            Reserve("Get" + name);
            Reserve("Clear" + name);
            columns.Add(column);
        }
    }

    // Suppression is not evidence of non-nullability. Check the declared type of every ancestor.
    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (true)
        {
            if (expression is ParenthesizedExpressionSyntax parens) expression = parens.Expression;
            else if (expression is PostfixUnaryExpressionSyntax postfix &&
                postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression)) expression = postfix.Operand;
            else return expression;
        }
    }
}
