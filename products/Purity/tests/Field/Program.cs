using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

// An opt-in experiment with checkout sources. Do not install anything in
// those projects or change their compilation inputs in place.
var repo = new DirectoryInfo(Environment.CurrentDirectory);
while (repo != null && !File.Exists(Path.Combine(repo.FullName, "eng/products.json"))) repo = repo.Parent;
if (repo == null) throw new InvalidOperationException("Run in the Immutive checkout.");
var (analyzer, markers) = LoadAnalyzer(args);
var analyzers = ImmutableArray.Create(analyzer);
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(file => Path.GetDirectoryName(file) == Path.TrimEndingDirectorySeparator(RuntimeEnvironment.GetRuntimeDirectory()))
    .Append(typeof(Compilation).Assembly.Location).Append(typeof(CSharpCompilation).Assembly.Location)
    .Select(file => MetadataReference.CreateFromFile(file)).ToArray();
var options = new CSharpParseOptions(LanguageVersion.CSharp14, preprocessorSymbols:
    ["NET", "NET10_0", "NET5_0_OR_GREATER", "NET6_0_OR_GREATER", "NET7_0_OR_GREATER", "NET8_0_OR_GREATER",
     "NET9_0_OR_GREATER", "NET10_0_OR_GREATER"]);
Console.WriteLine($"Purity {analyzer.GetType().Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}" +
                  $" / Roslyn {typeof(CSharpCompilation).Assembly.GetName().Version} / .NET {Environment.Version}");
int covered = 0;
foreach (var project in new[]
{
    "StructuralView/src/Immutive.Invariants",
    "StructuralView/src/StructuralView",
    "ValueCollections/src/Immutive.ValueCollections",
    "Immutability/src/Immutive.Immutability"
})
{
    var folder = Path.Combine(repo.FullName, "products", project);
    var csproj = XDocument.Load(Directory.GetFiles(folder, "*.csproj").Single());
    var linked = csproj.Descendants("Compile").Select(node =>
        Path.GetFullPath((string)node.Attribute("Include")!, folder));
    var files = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
        .Where(file => !Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj"))
        .Concat(linked).Order(StringComparer.Ordinal);
    var trees = files.Select(Load).ToArray();
    await Measure(Path.GetFileName(project), trees,
        project == "StructuralView/src/StructuralView" ? [markers, JsonGenerator()] : [markers]);
}

// The separate sample cohort includes all static Boolean model rules,
// including block-bodied string and Unicode validators.
foreach (var app in new[] { "BusinessDataManagement", "ConfigurationEditor", "FactorySimulator" })
{
    var file = Load(Path.Combine(repo.FullName, "examples", app, "Model.cs"));
    var methods = Methods(file).Where(m => m.Modifiers.Any(SyntaxKind.StaticKeyword) &&
        m.ReturnType is PredefinedTypeSyntax p && p.Keyword.IsKind(SyntaxKind.BoolKeyword))
        .Select(m => m.WithAttributeLists(default)).ToArray();
    if (methods.Length == 0) throw new InvalidOperationException($"No sample rules in {file.FilePath}");
    var wrapper = ClassDeclaration("Model").AddModifiers(Token(SyntaxKind.StaticKeyword)).AddMembers(methods);
    await Measure(app, [CSharpSyntaxTree.Create(CompilationUnit().AddMembers(wrapper), options, file.FilePath)], [markers]);
}
if (covered == 0) throw new InvalidOperationException("No eligible methods.");
Console.WriteLine($"PASS Field checked {covered} injected clock reads");

SyntaxTree Load(string path) => CSharpSyntaxTree.ParseText(File.ReadAllText(path), options,
    Path.GetRelativePath(repo.FullName, path).Replace('\\', '/'));

async Task Measure(string label, SyntaxTree[] files, ISourceGenerator[] generators)
{
    const string usings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;
    var config = CSharpSyntaxTree.ParseText(usings +
        "\n[assembly: Immutive.Purity.PureByDefault]", options, "Policy.cs");
    var raw = CSharpCompilation.Create(label, files.Append(config), references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    CSharpGeneratorDriver.Create(generators, parseOptions: options)
        .RunGeneratorsAndUpdateCompilation(raw, out var clean, out var failures);
    if (failures.Length != 0) throw new InvalidOperationException(string.Join("\n", failures));

    var models = files.ToDictionary(tree => tree, tree => clean.GetSemanticModel(tree));
    var census = files.SelectMany(Methods).Where(m =>
        models[m.SyntaxTree].GetDeclaredSymbol(m)?.MethodKind == MethodKind.Ordinary).ToArray();
    var eligible = census.Where(m => Eligible(models[m.SyntaxTree].GetDeclaredSymbol(m)!)).ToArray();
    var diagnostics = await Inspect(clean);
    Console.WriteLine($"{label} methods={census.Length} {Counts(census)} eligible={eligible.Length} {Counts(eligible)}");
    foreach (var m in eligible)
    {
        var diagnostic = diagnostics.GetValueOrDefault(m);
        Console.WriteLine($"  {m.SyntaxTree.FilePath} {(m.Parent is TypeDeclarationSyntax t ? t.Identifier.Text : "")}.{m.Identifier}" +
            $" {diagnostic?.Id ?? "clean"} {diagnostic?.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}");
    }

    string Counts(MethodDeclarationSyntax[] methods)
    {
        int Count(string? id) => methods.Count(m => diagnostics.GetValueOrDefault(m)?.Id == id);
        return $"clean={Count(null)} effect={Count("PURE001")} risk={Count("PURE002")} unknown={Count("PURE003")}";
    }

    // Inject an effect at the start of each eligible method before other
    // expressions. Check its exact span, so a caller finding cannot mask a miss.
    if (eligible.Length == 0) return;
    var changed = clean;
    var probes = new List<MethodDeclarationSyntax>();
    foreach (var group in eligible.GroupBy(m => m.SyntaxTree))
    {
        var root = group.Key.GetRoot().ReplaceNodes(group, (m, _) => Inject(m));
        var tree = group.Key.WithRootAndOptions(root, options);
        changed = changed.ReplaceSyntaxTree(group.Key, tree);
        probes.AddRange(Methods(tree).Where(m => m.HasAnnotations("ClockProbe")));
    }
    var injected = await Inspect(changed);
    foreach (var m in probes)
        if (injected.GetValueOrDefault(m) is not { Id: "PURE001", Severity: DiagnosticSeverity.Error } d ||
            d.Location.SourceTree?.GetText().ToString(d.Location.SourceSpan) != "global::System.Environment.TickCount")
            throw new InvalidOperationException($"Clock not found at {m.SyntaxTree.FilePath} {m.Identifier}");
    if (probes.Count != eligible.Length) throw new InvalidOperationException("Changed probe population.");
    Console.WriteLine($"  injected clocks detected at source={probes.Count}/{eligible.Length}");
    covered += probes.Count;
}

async Task<Dictionary<MethodDeclarationSyntax, Diagnostic>> Inspect(Compilation input)
{
    var errors = input.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length > 0)
        throw new InvalidOperationException($"{errors.Length} compiler errors:\n" + string.Join("\n", errors.Take(10)));
    var map = new Dictionary<MethodDeclarationSyntax, Diagnostic>();
    foreach (var d in await input.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync())
    {
        if (d.Id is not ("PURE001" or "PURE002" or "PURE003")) throw new InvalidOperationException(d.ToString());
        var owner = d.Location.SourceTree!.GetRoot().FindToken(d.Location.SourceSpan.Start).Parent?
            .FirstAncestorOrSelf<MethodDeclarationSyntax>();
        // Constructors and getters have separate obligations in assembly mode.
        if (owner != null) map.Add(owner, d);
    }
    return map;
}

static IEnumerable<MethodDeclarationSyntax> Methods(SyntaxTree tree) =>
    tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Body != null || m.ExpressionBody != null);

// This selection is independent of the analyzer under test.
static bool Eligible(IMethodSymbol m) =>
    m is { IsStatic: true, IsGenericMethod: false, IsAsync: false, ContainingType.IsGenericType: false,
        RefKind: RefKind.None } && Scalar(m.ReturnType) &&
    m.Parameters.All(p => p.RefKind == RefKind.None && Scalar(p.Type));

static bool Scalar(ITypeSymbol t) => t.TypeKind == TypeKind.Enum ||
    t.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String or
        SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or
        SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or
        SpecialType.System_Decimal or SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_DateTime;

static MethodDeclarationSyntax Inject(MethodDeclarationSyntax method)
{
    var body = method.Body ?? Block(method.ExpressionBody!.Expression is ThrowExpressionSyntax error
        ? ThrowStatement(error.Expression) : ReturnStatement(method.ExpressionBody.Expression));
    var probe = ParseStatement("if (global::System.Environment.TickCount == 0) throw new global::System.InvalidOperationException();");
    return method.WithBody(body.WithStatements(body.Statements.Insert(0, probe))).WithExpressionBody(null)
        .WithSemicolonToken(default).WithAdditionalAnnotations(new SyntaxAnnotation("ClockProbe"));
}

static (DiagnosticAnalyzer, ISourceGenerator) LoadAnalyzer(string[] command)
{
    if (command.Length == 0) return (new PurityAnalyzer(), new MarkerGenerator().AsSourceGenerator());
    if (command is not ["--package", var package]) throw new ArgumentException("Expected --package <local .nupkg>.");
    using var archive = ZipFile.OpenRead(package);
    using var stream = archive.GetEntry("analyzers/dotnet/cs/Immutive.Purity.Analyzers.dll")!.Open();
    using var bytes = new MemoryStream();
    stream.CopyTo(bytes);
    var assembly = Assembly.Load(bytes.ToArray());
    return ((DiagnosticAnalyzer)Activator.CreateInstance(assembly.GetType("Immutive.Purity.PurityAnalyzer", true)!)!,
        ((IIncrementalGenerator)Activator.CreateInstance(assembly.GetType("Immutive.Purity.MarkerGenerator", true)!)!).AsSourceGenerator());
}

static ISourceGenerator JsonGenerator()
{
    var packs = Path.GetFullPath("../../../packs/Microsoft.NETCore.App.Ref", RuntimeEnvironment.GetRuntimeDirectory());
    var pack = Directory.GetDirectories(packs, "11.0.*").MaxBy(p => Version.Parse(Path.GetFileName(p)))!;
    var assembly = Assembly.LoadFrom(Path.Combine(pack, "analyzers/dotnet/cs/System.Text.Json.SourceGeneration.dll"));
    var generator = assembly.GetTypes().Single(t => t.GetCustomAttribute<GeneratorAttribute>() != null);
    return ((IIncrementalGenerator)Activator.CreateInstance(generator)!).AsSourceGenerator();
}
