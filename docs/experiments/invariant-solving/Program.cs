// Adapted from #54, pdd/followup/contracts/Program.cs. Only compile this spike's fixtures.
using System.Reflection;
using System.Text.Json;
using Immutive.Invariants;
using Immutive.Invariants.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

var options = new CSharpParseOptions(LanguageVersion.CSharp14);
var models = CSharpSyntaxTree.ParseText(File.ReadAllText("Models.cs"), options, "Models.cs");
// Reuse the actual inventory example without pulling in its UI project or unrelated models.
var example = CSharpSyntaxTree.ParseText(File.ReadAllText("../../../examples/BusinessDataManagement/Model.cs"));
var allocation = example.GetRoot().DescendantNodes().OfType<RecordDeclarationSyntax>()
    .Single(r => r.Identifier.ValueText == "Allocation").ToString()
    .Replace("[Immutable, GenerateInvariantFactory]", "[GenerateInvariantFactory]");
var stock = CSharpSyntaxTree.ParseText("using Immutive.Invariants; using System.ComponentModel.DataAnnotations;\n" +
    allocation, options, "Allocation.cs");
var trees = new List<SyntaxTree> { stock, models };
void Include(string directory, params string[] paths)
{
    foreach (var path in paths)
        trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(directory, path)), options, path));
}

if (args is ["frontier-extract"] or ["frontier-run"])
{
    Include("frontier", "Cases.cs");
    if (args[0] == "frontier-run")
        Include("frontier", "Generated.cs", "StaticChecks.cs", "OnlineChecks.cs", "BitChecks.cs",
            "LoopChecks.cs", "Checks.cs", "obj/Aux.cs");
}
else if (args is ["replay"])
    Include(".", "Generated.cs", "Checks.cs", "obj/Witnesses.cs");
else if (args is ["tables"])
    Include(".", "Tables.cs");
else if (args is not ["extract"])
    throw new ArgumentException("Use extract, tables, replay, frontier-extract or frontier-run.");

var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Select(path => MetadataReference.CreateFromFile(path));
var compilation = CSharpCompilation.Create("Fixtures", trees, references,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
CSharpGeneratorDriver.Create([new Factory().AsSourceGenerator()], parseOptions: options)
    .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics);
var failures = generated.GetDiagnostics().Concat(diagnostics)
    .Where(d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785").ToList();
if (failures.Count > 0) throw new Exception(string.Join("\n", failures.Take(10)));

if (args is not (["extract"] or ["frontier-extract"]))
{
    using var stream = new MemoryStream();
    var emit = generated.Emit(stream);
    if (!emit.Success) throw new Exception(emit.Diagnostics.First().ToString());
    Assembly.Load(stream.ToArray()).GetType("Fixture")!.GetMethod("Run")!.Invoke(null, null);
    return;
}

var output = new Dictionary<string, object>();
foreach (var tree in trees)
{
    var semantic = generated.GetSemanticModel(tree);
    foreach (var node in tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>())
    {
        var type = semantic.GetDeclaredSymbol(node)!;
        if (!type.GetMembers("TryCreate").Any()) throw new Exception($"Missing factory on {type.Name}");
        try { output.Add(type.Name, Read(type, semantic)); }
        catch (NotSupportedException ex) { output.Add(type.Name, new { unsupported = ex.Message }); }
    }
}
Console.WriteLine(JsonSerializer.Serialize(output));

static object Read(INamedTypeSymbol model, SemanticModel semantic)
{
    var axes = new Dictionary<string, string>();
    var rules = new Dictionary<string, object>();
    foreach (var p in model.GetMembers().OfType<IPropertySymbol>()
        .Where(p => !p.IsStatic && !p.IsImplicitlyDeclared).OrderBy(p => p.Locations[0].SourceSpan.Start))
    {
        if (p.Type.SpecialType != SpecialType.System_Int32 ||
            p.GetAttributes() is not [var a] ||
            a.AttributeClass?.ToDisplayString() != "System.ComponentModel.DataAnnotations.RangeAttribute" ||
            a.NamedArguments.Length != 0 || a.ConstructorArguments is not [{ Value: int lo }, { Value: int hi }])
            throw new NotSupportedException($"Expected one integer Range on {p.Name}");
        axes.Add(p.Name, "int");
        rules.Add(p.Name + ".min", new object[] { "GreaterThanOrEqual", p.Name, lo });
        rules.Add(p.Name + ".max", new object[] { "LessThanOrEqual", p.Name, hi });
    }

    foreach (var method in model.GetMembers().OfType<IMethodSymbol>())
    {
        foreach (var attr in method.GetAttributes().Where(a =>
                     a.AttributeClass?.ToDisplayString() == typeof(InvariantAttribute).FullName))
        {
            if (method.DeclaringSyntaxReferences.Single().GetSyntax() is not MethodDeclarationSyntax syntax ||
                !method.IsStatic || syntax.ExpressionBody is not { } body ||
                attr.ConstructorArguments is not [{ Kind: TypedConstantKind.Array } names])
                throw new NotSupportedException($"Unsupported rule: {method.Name}");
            var expression = body.Expression is CheckedExpressionSyntax c ? c.Expression : body.Expression;
            rules.Add(method.Name, Translate(semantic.GetOperation(expression),
                names.Values.Select(v => (string)v.Value!).ToArray()));
        }
    }
    return new { axes, rules };
}

static object Translate(IOperation? op, string[] names)
{
    if (op?.Type?.SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Boolean))
        throw new NotSupportedException("operand");
    return op switch
    {
        IParameterReferenceOperation p => names[p.Parameter.Ordinal],
        ILiteralOperation { ConstantValue.Value: int or bool } l => l.ConstantValue.Value!,
        IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, OperatorMethod: null } u =>
            new object[] { "Not", Translate(u.Operand, names) },
        IBinaryOperation { IsLifted: false, OperatorMethod: null } b when
            b.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals or
            BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThan or
            BinaryOperatorKind.GreaterThanOrEqual or BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr ||
            (!b.IsChecked && b.OperatorKind is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply) =>
            new object[] { b.OperatorKind.ToString(), Translate(b.LeftOperand, names), Translate(b.RightOperand, names) },
        _ => throw new NotSupportedException(op.Syntax.ToString())
    };
}
