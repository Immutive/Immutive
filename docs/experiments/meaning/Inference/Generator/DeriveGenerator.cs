using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

[Generator]
public sealed partial class DeriveGenerator : IIncrementalGenerator
{
    internal static readonly DiagnosticDescriptor Unsupported = new("DEP001", "Cannot derive dependencies",
        "{0}", "Derive", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        RegisterHeaders(context);
        var declarations = context.SyntaxProvider.ForAttributeWithMetadataName("DeriveAttribute",
            static (_, _) => true, static (c, _) => c);
        context.RegisterSourceOutput(declarations, static (c, target) =>
        {
            try { Generate(c, target); }
            catch (Rejected e) { c.ReportDiagnostic(Diagnostic.Create(Unsupported, e.Location, e.Message)); }
        });
    }

    internal static void RegisterHeaders(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(c => c.AddSource("DeriveAttribute.g.cs", """
            [global::System.AttributeUsage(global::System.AttributeTargets.Class)]
            internal sealed class DeriveAttribute : global::System.Attribute { }
            """));
        context.RegisterPostInitializationOutput(c =>
        {
            using var stream = typeof(DeriveGenerator).Assembly.GetManifestResourceStream("Batches.cs")!;
            using var reader = new StreamReader(stream);
            c.AddSource("Batches.g.cs", "#nullable enable\n" + reader.ReadToEnd());
        });
    }

    // An isolated experiment can link this generator and supply an aggregate lowering.
    // The call is erased when compiling the scalar experiment on its own.
    static partial void TryAggregate(SourceProductionContext context, GeneratorAttributeSyntaxContext target, ref bool handled);

    private static void Generate(SourceProductionContext context, GeneratorAttributeSyntaxContext target)
    {
        var (type, symbol) = Validate(target);
        bool handled = false;
        TryAggregate(context, target, ref handled);
        if (handled) return;
        var (input, nodes, properties) = Analyze(type, target.SemanticModel);
        context.AddSource(symbol.ToDisplayString() + ".g.cs", Emitter.Emit(
            symbol.ContainingNamespace.IsGlobalNamespace ? null : symbol.ContainingNamespace.ToDisplayString(),
            symbol.Name, input, nodes, properties));
    }

    internal static (ClassDeclarationSyntax, INamedTypeSymbol) Validate(GeneratorAttributeSyntaxContext target)
    {
        if (target.TargetNode is not ClassDeclarationSyntax type ||
            target.TargetSymbol is not INamedTypeSymbol { IsStatic: true, Arity: 0, ContainingType: null } symbol ||
            symbol.IsFileLocal || symbol.DeclaringSyntaxReferences.Length != 1 ||
            !type.Modifiers.Any(SyntaxKind.PartialKeyword) || type.Members.Count == 0 ||
            type.Members.Any(m => m is not MethodDeclarationSyntax))
            throw new Rejected(target.TargetNode, "Use one non-file-local static partial class of methods.");

        return (type, symbol);
    }

    internal static (string Input, Formula[] Nodes, string[] Properties) Analyze(
        ClassDeclarationSyntax type, SemanticModel model, bool indexed = false)
    {
        var nodes = type.Members.Cast<MethodDeclarationSyntax>().Select((m, i) =>
        {
            if (model.GetDeclaredSymbol(m) is not { IsStatic: true, Arity: 0, IsAsync: false,
                    ReturnsByRef: false, ReturnsByRefReadonly: false, Parameters: [{ RefKind: RefKind.None }] } method ||
                m.AttributeLists.Count != 0 || method.IsExtensionMethod || !Output(method.ReturnType) ||
                method.Parameters[0].GetAttributes().Length != 0)
                throw new Rejected(m, "Expected static int, bool or pair with one input and no method attributes.");
            if (method.Name.StartsWith("__", StringComparison.Ordinal) ||
                method.Name is "value__" or "None" or "Snapshot" or "Node" or "Input" or "Stage" or "Dependencies"
                    or "Capture" or "CaptureParallel" or "Approval" or "Ran" or "Changed" or "Parallelizable"
                    or "Forked" or "UpdateAuto" or "Approve" or "Update" or "UpdateStatic" or "UpdateParallel" or "Difference" or "Reads" or "Split")
                throw new Rejected(m, "This formula name conflicts with a generated API member.");
            return new Formula(method, m, i);
        }).ToArray();
        if (nodes.Select(n => n.Name).Distinct().Count() != nodes.Length)
            throw new Rejected(type, "Use distinct formula names.");

        if (nodes[0].Method.Parameters[0].Type is not INamedTypeSymbol { IsReadOnly: true, IsValueType: true,
                IsRecord: true, Arity: 0, ContainingType: null, DeclaringSyntaxReferences: [var declaration] } input ||
            input.IsFileLocal ||
            declaration.GetSyntax() is not RecordDeclarationSyntax { AttributeLists.Count: 0, ParameterList: { } list, Members.Count: 0 } ||
            nodes.Any(n => !SymbolEqualityComparer.Default.Equals(n.Method.Parameters[0].Type, input)))
            throw new Rejected(type, "Use one positional readonly record struct with no custom members.");

        var properties = list.Parameters.Select(p =>
        {
            if (input.GetMembers(p.Identifier.ValueText) is not [IPropertySymbol property] ||
                property.Name is "None" or "Input" or "value__" || !Scalar(property.Type) || p.AttributeLists.Count != 0)
                throw new Rejected(p, "Only int and bool positional inputs are supported.");
            return property;
        }).ToArray();
        if (properties.Length + nodes.Length > 63)
            throw new Rejected(type, "The prototype has 63 slots for inputs and formulas.");

        foreach (var n in nodes) n.Bit = 1UL << (properties.Length + n.Index);
        var index = indexed ? new SymbolIndex(nodes, properties) : null;
        foreach (var n in nodes)
        {
            var lowering = new Lowering(model, n, nodes, properties, index);
            n.Body = lowering.Body();
            n.Work = lowering.Estimate();
        }

        // A static edge is still an ordering constraint, even in a currently dead branch.
        int Visit(Formula n)
        {
            if (n.Stage < 0) throw new Rejected(n.Syntax, "Cyclic formulas are unsupported.");
            if (n.Stage > 0) return n.Stage;
            n.Stage = -1;
            int stage = 1;
            n.AllInputs = n.Inputs;
            foreach (var child in n.Calls)
            {
                stage = Math.Max(stage, Visit(child) + 1);
                n.AllInputs |= child.AllInputs;
            }
            return n.Stage = stage;
        }
        foreach (var n in nodes) Visit(n);
        return (input.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), nodes,
            properties.Select(p => p.Name).ToArray());
    }

    internal static bool Scalar(ITypeSymbol? t) => t?.SpecialType is SpecialType.System_Int32 or SpecialType.System_Boolean;
    private static bool Output(ITypeSymbol t) => Scalar(t) ||
        t is INamedTypeSymbol { IsTupleType: true, TupleElements: [var x, var y] } && Scalar(x.Type) && Scalar(y.Type);
}

internal sealed class Rejected(SyntaxNode node, string message) : Exception(message)
{
    public Location Location => node.GetLocation();
}

internal sealed class Formula(IMethodSymbol method, MethodDeclarationSyntax syntax, int index) : IFormula
{
    public IMethodSymbol Method => method;
    public MethodDeclarationSyntax Syntax => syntax;
    public int Index => index;
    public string Name => method.Name;
    public string Type => method.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    public string Body { get; set; } = "";
    public string? Work { get; set; }
    public ulong Bit { get; set; }
    public ulong Inputs;
    public ulong AllInputs { get; set; }
    public int Stage { get; set; }
    public readonly List<Formula> Calls = [];
    public ulong Direct => Calls.Aggregate(Inputs, (mask, n) => mask | n.Bit);
}
