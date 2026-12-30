using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static ProductCensus;

// An opt-in experiment with checkout sources. Do not install anything in
// those projects or change their compilation inputs in place.
var repo = new DirectoryInfo(Environment.CurrentDirectory);
while (repo != null && !File.Exists(Path.Combine(repo.FullName, "eng/products.json"))) repo = repo.Parent;
if (repo == null) throw new InvalidOperationException("Run in the Immutive checkout.");
Prevention? prevention = null;
if (args is ["--prevention", var probesPath, .. var next])
{
    prevention = new Prevention(probesPath);
    args = next;
}
ProductCensus? report = null;
if (args is ["--census", var path, .. var rest])
{
    report = new ProductCensus(path);
    args = rest;
}
var (analyzer, markers) = LoadAnalyzer(args);
ExternalBody.Check();
ProjectSources.Check();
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
var controls = new[]
{
    (Name: "clock", Site: "global::System.Environment.TickCount", Test: " == 0"),
    (Name: "guid", Site: "global::System.Guid.NewGuid()", Test: " == global::System.Guid.Empty"),
    (Name: "mutable", Site: "global::EffectProbe.Data", Test: " == 0"),
    (Name: "indirect", Site: "global::EffectProbe.Indirect()", Test: " == 0")
};
var hits = controls.ToDictionary(c => c.Name, _ => 0);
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
    var trees = ProjectSources.Read(folder).Select(Load).ToArray();
    await Measure(Path.GetFileName(project), trees,
        project == "StructuralView/src/StructuralView" ? [markers, JsonGenerator()] : [markers], report);
}

if (prevention != null)
{
    prevention.Save();
    report?.Write(analyzer.GetType().Assembly);
    return;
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
if (covered != 17 || hits.Values.Any(n => n != covered))
    throw new InvalidOperationException("The original 17-method sample changed. Review the cohorts before comparing.");
await Transfer();
report?.Write(analyzer.GetType().Assembly);
Console.WriteLine("PASS Controls " + string.Join(" ", controls.Select(c => $"{c.Name}={hits[c.Name]}")));
Console.WriteLine($"PASS Field checked {covered} injected clock reads");

SyntaxTree Load(string path) => CSharpSyntaxTree.ParseText(File.ReadAllText(path), options,
    Path.GetRelativePath(repo.FullName, path).Replace('\\', '/'));

Compilation Compile(string label, SyntaxTree[] files, ISourceGenerator[] generators)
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

    return clean;
}

async Task Measure(string label, SyntaxTree[] files, ISourceGenerator[] generators, ProductCensus? products = null)
{
    products?.RecordSources(label, files);
    var clean = Compile(label, files, generators);
    var models = files.ToDictionary(tree => tree, tree => clean.GetSemanticModel(tree));
    var census = files.SelectMany(Methods).Where(m =>
        models[m.SyntaxTree].GetDeclaredSymbol(m)?.MethodKind == MethodKind.Ordinary).ToArray();
    var eligible = census.Where(m => Eligible(models[m.SyntaxTree].GetDeclaredSymbol(m)!)).ToArray();
    // Record the call boundary from the compilation before observing Purity.
    var scopes = eligible.ToDictionary(m => m, m => DirectCalls(models[m.SyntaxTree], m));
    var diagnostics = await Inspect(clean, explain: products != null);
    if (products != null)
        foreach (var m in census)
            products.Add(label, m, models[m.SyntaxTree].GetDeclaredSymbol(m)!, diagnostics.GetValueOrDefault(m));
    if (prevention != null)
    {
        await prevention.Run(label, clean, census, diagnostics, changed => Inspect(changed));
        return;
    }
    if (label == "Immutive.Immutability")
        await CheckReview(clean, eligible.Single(m => m.Identifier.ValueText == "Identifier"), diagnostics);
    Console.WriteLine($"{label} methods={census.Length} {Counts(census)} eligible={eligible.Length} {Counts(eligible)}");
    foreach (var m in eligible)
    {
        var diagnostic = diagnostics.GetValueOrDefault(m);
        Console.WriteLine($"Scope {label} {scopes[m]} {diagnostic?.Id ?? "clean"}");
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
    var helper = CSharpSyntaxTree.ParseText(
        "internal static class EffectProbe { public static int Data; public static int Indirect() => Data; }",
        options, "EffectProbe.cs");
    foreach (var (name, site, test) in controls)
    {
        var changed = clean.AddSyntaxTrees(helper);
        var probes = new List<MethodDeclarationSyntax>();
        foreach (var group in eligible.GroupBy(m => m.SyntaxTree))
        {
            var root = group.Key.GetRoot().ReplaceNodes(group, (m, _) => Inject(m, site + test));
            var tree = group.Key.WithRootAndOptions(root, options);
            changed = changed.ReplaceSyntaxTree(group.Key, tree);
            probes.AddRange(Methods(tree).Where(m => m.HasAnnotations("EffectProbe")));
        }
        var injected = await Inspect(changed);
        foreach (var m in probes)
        {
            var first = m.Body!.Statements[0].DescendantNodes().Single(n => n.ToString() == site);
            if (injected.GetValueOrDefault(m) is not { Id: "PURE001", Severity: DiagnosticSeverity.Error } d ||
                d.Location.SourceTree != m.SyntaxTree || d.Location.SourceSpan != first.Span)
                throw new InvalidOperationException($"{name} not found at {m.SyntaxTree.FilePath} {m.Identifier}");
        }
        if (probes.Count != eligible.Length) throw new InvalidOperationException("Changed probe population.");
        hits[name] += probes.Count;
    }
    covered += eligible.Length;
}

async Task<ImmutableArray<Diagnostic>> Analyze(Compilation input, bool explain = false)
{
    var errors = input.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length > 0)
        throw new InvalidOperationException($"{errors.Length} compiler errors:\n" + string.Join("\n", errors.Take(10)));
    var checks = explain
        ? input.WithAnalyzers(analyzers, new AnalyzerOptions([], new ExplainOptions()))
        : input.WithAnalyzers(analyzers);
    var diagnostics = await checks.GetAnalyzerDiagnosticsAsync();
    foreach (var d in diagnostics)
        if (d.Id is not ("PURE001" or "PURE002" or "PURE003" or "PURE004" or "PURE005"))
            throw new InvalidOperationException(d.ToString());
    return diagnostics;
}

async Task<Dictionary<MethodDeclarationSyntax, Diagnostic>> Inspect(Compilation input, bool explain = false)
{
    var map = new Dictionary<MethodDeclarationSyntax, Diagnostic>();
    foreach (var d in await Analyze(input, explain))
    {
        if (d.Id is "PURE004" or "PURE005") throw new InvalidOperationException(d.ToString());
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

// This is a fixed study of direct calls, not a proof about transitive dependencies.
static string DirectCalls(SemanticModel model, MethodDeclarationSyntax method)
{
    var core = model.Compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly;
    var id = model.GetDeclaredSymbol(method)!.GetDocumentationCommentId();
    var body = model.GetOperation(method) ?? throw new InvalidOperationException($"Cannot bind {id}");
    var external = body.DescendantsAndSelf().OfType<IInvocationOperation>()
        .Where(call => !call.IsImplicit).Select(call => call.TargetMethod.OriginalDefinition)
        .Where(target => !SymbolEqualityComparer.Default.Equals(target.ContainingAssembly, model.Compilation.Assembly)
            && !SymbolEqualityComparer.Default.Equals(target.ContainingAssembly, core))
        .Select(target => $"{target.ContainingAssembly.Name}/{target.GetDocumentationCommentId()}")
        .Order(StringComparer.Ordinal).ToArray();
    return id + " " + (external.Length == 0 ? "local" : string.Join(";", external));
}

static MethodDeclarationSyntax Inject(MethodDeclarationSyntax method, string condition)
{
    var body = method.Body ?? Block(method.ExpressionBody!.Expression is ThrowExpressionSyntax error
        ? ThrowStatement(error.Expression) : ReturnStatement(method.ExpressionBody.Expression));
    var probe = ParseStatement($"if ({condition}) throw new global::System.InvalidOperationException();");
    return method.WithBody(body.WithStatements(body.Statements.Insert(0, probe))).WithExpressionBody(null)
        .WithSemicolonToken(default).WithAdditionalAnnotations(new SyntaxAnnotation("EffectProbe"));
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

// The baseline is immutable. Add a separate policy tree only for this counterfactual.
async Task CheckReview(Compilation clean, MethodDeclarationSyntax identifier,
    Dictionary<MethodDeclarationSyntax, Diagnostic> baseline)
{
    const string reviewed = "a5ad2489-3eb3-4320-a49e-7699aa8cc747";
    var actual = typeof(SyntaxFacts).Module.ModuleVersionId;
    if (actual != Guid.Parse(reviewed))
    {
        Console.WriteLine($"SKIP SyntaxFacts unreviewed mvid={actual:D}");
        return;
    }
    ExternalBody.CheckSdk();
    if (clean.Assembly.GetTypeByMetadataName("Immutive.Purity.AssumePureAttribute")?
            .GetMembers("ModuleVersionId").Length != 1)
    {
        Console.WriteLine("SKIP SyntaxFacts analyzer lacks pin support");
        return;
    }
    var call = identifier.DescendantNodes().OfType<InvocationExpressionSyntax>().Single();
    bool OnCall(Diagnostic d) => d.Location.SourceTree == call.SyntaxTree && d.Location.SourceSpan == call.Span;
    if (!baseline.TryGetValue(identifier, out var original) || original.Id != "PURE003" || !OnCall(original))
        throw new InvalidOperationException("Expected an unverified external keyword lookup without a policy.");

    foreach (var id in new[] { reviewed, "00000000-0000-0000-0000-000000000001" })
    {
        var policy = CSharpSyntaxTree.ParseText($"""
            [assembly: Immutive.Purity.AssumePure(typeof(Microsoft.CodeAnalysis.CSharp.SyntaxFacts),
                "GetKeywordKind", typeof(string), ModuleVersionId = "{id}")]
            """, options, "Review.cs");
        var all = await Analyze(clean.AddSyntaxTrees(policy));
        var result = all.Single(OnCall);
        if (id == reviewed)
        {
            if (result.Id != "PURE005" || !result.AdditionalLocations.Any(l => l.SourceTree == policy) ||
                all.Any(d => d.Id == "PURE004"))
                throw new InvalidOperationException("Expected the review site to be visible in the audit.");
        }
        else if (result.Id != "PURE003" || all.Any(d => d.Id == "PURE005") ||
            all.Single(d => d.Id == "PURE004").Location.SourceTree != policy)
            throw new InvalidOperationException("The stale policy must be rejected.");
    }
    Console.WriteLine($"PASS SyntaxFacts reviewed=1 stale=1 assumed=1 mvid={reviewed}");
}

// New applications stay outside the original 17 methods, including their denominators.
async Task Transfer()
{
    var folder = Path.Combine(repo.FullName, "products", "StructuralView");
    var order = Load(Path.Combine(folder, "examples/LegacyOrders/Order.cs"));
    var app = Load(Path.Combine(folder, "site/Playground/App.razor.cs"));
    var methods = Methods(app).Where(m => m.Modifiers.Any(SyntaxKind.StaticKeyword)).ToArray();
    var wrapper = ClassDeclaration("App").AddModifiers(Token(SyntaxKind.StaticKeyword)).AddMembers(methods);
    var unit = CompilationUnit().AddUsings(UsingDirective(ParseName("System.Globalization"))).AddMembers(wrapper);
    var playground = CSharpSyntaxTree.Create(unit, options, app.FilePath);
    var policy = CSharpSyntaxTree.ParseText("[assembly: Immutive.Immutability.ModelContracts.ByDefault]", options, "Immutable.cs");
    await Report("LegacyOrders", order, 5, Compile("Orders", [order], [markers]));
    await Report("LegacyOrdersOptIn", order, 5, Compile("Orders", [order, policy],
        [markers, new Immutive.Immutability.MarkerGenerator().AsSourceGenerator()]));
    await Report("Playground", playground, 2, Compile("Playground", [playground], [markers]));

    // Same bodies, exposed as a public library so a second project can call
    // them. The only change between the two consumers is the reference form.
    var exports = wrapper.AddModifiers(Token(SyntaxKind.PublicKeyword))
        .WithMembers(List<MemberDeclarationSyntax>(methods.Select(m => m.WithModifiers(
            TokenList(Token(SyntaxKind.PublicKeyword), Token(SyntaxKind.StaticKeyword))))));
    var library = CSharpSyntaxTree.Create(unit.WithMembers(SingletonList<MemberDeclarationSyntax>(exports)), options, app.FilePath);
    var producer = Compile("Display", [library], [markers]);
    var calls = CSharpSyntaxTree.ParseText("""
        static class DisplayClient
        {
            public static string Format(decimal value) => App.Number(value);
            public static string State(bool value) => App.Pressed(value);
        }
        """, options, "DisplayClient.cs");
    var client = Compile("DisplayClient", [calls], [markers]);
    await Report("DisplaySource", calls, 2, client.AddReferences(producer.ToMetadataReference()));
    using var image = new MemoryStream();
    var emitted = producer.Emit(image);
    if (!emitted.Success) throw new InvalidOperationException(string.Join(", ", emitted.Diagnostics));
    var dll = ImmutableArray.Create(image.ToArray());
    await Report("DisplayDll", calls, 2, client.AddReferences(MetadataReference.CreateFromImage(dll)));
    // Independent inspection, including the very same bytes passed above.
    // This cannot prove which implementation a consumer loads.
    var pressed = LeafBody.Inspect(dll, "App", "Pressed");
    var number = LeafBody.Inspect(dll, "App", "Number");
    if (pressed != "within-subset" || number != "signature")
        throw new InvalidOperationException($"Unexpected IL for Pressed={pressed}, Number={number}");
    Console.WriteLine($"Offline Display.dll Pressed={pressed} Number={number}");

    async Task Report(string label, SyntaxTree tree, int count, Compilation consumer)
    {
        var diagnostics = await Analyze(consumer);
        if (diagnostics.Any(d => d.Id is "PURE004" or "PURE005" || d.Location.SourceTree != tree))
            throw new InvalidOperationException($"Unexpected diagnostic in {label}");
        var members = tree.GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>()
            .Where(n => n is MethodDeclarationSyntax or ConstructorDeclarationSyntax or
                PropertyDeclarationSyntax { ExpressionBody: not null } or TypeDeclarationSyntax { ParameterList: not null })
            .ToArray();
        if (members.Length != count) throw new InvalidOperationException($"Review changed declarations in {label}");
        var findings = diagnostics.ToDictionary(d =>
            d.Location.SourceTree!.GetRoot().FindToken(d.Location.SourceSpan.Start).Parent!
                .FirstAncestorOrSelf<MemberDeclarationSyntax>()!);
        if (findings.Keys.Any(m => !members.Contains(m)))
            throw new InvalidOperationException($"Unexpected diagnostic owner in {label}");
        int Count(string id) => diagnostics.Count(d => d.Id == id);
        Console.WriteLine($"Transfer {label} total={count} clean={count - findings.Count} effect={Count("PURE001")}" +
                          $" risk={Count("PURE002")} unknown={Count("PURE003")}");
        foreach (var member in members)
        {
            var name = member switch
            {
                TypeDeclarationSyntax t => t.Identifier,
                ConstructorDeclarationSyntax c => c.Identifier,
                PropertyDeclarationSyntax p => p.Identifier,
                MethodDeclarationSyntax m => m.Identifier,
                _ => throw new InvalidOperationException()
            };
            var d = findings.GetValueOrDefault(member);
            Console.WriteLine($"  {tree.FilePath} {name} {d?.Id ?? "clean"} " +
                d?.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
