using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
if (args is not [var repo, var package]) throw new ArgumentException("Supply a checkout and one local .nupkg.");
using var archive = ZipFile.OpenRead(package);
using var stream = archive.GetEntry("analyzers/dotnet/cs/Immutive.Purity.Analyzers.dll")!.Open();
using var bytes = new MemoryStream();
stream.CopyTo(bytes);
var assembly = Assembly.Load(bytes.ToArray());
var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(assembly.GetType("Immutive.Purity.PurityAnalyzer", true)!)!;
var markers = (IIncrementalGenerator)Activator.CreateInstance(assembly.GetType("Immutive.Purity.MarkerGenerator", true)!)!;
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(file => Path.GetDirectoryName(file) == Path.TrimEndingDirectorySeparator(RuntimeEnvironment.GetRuntimeDirectory()))
    .Select(file => MetadataReference.CreateFromFile(file)).ToArray();
var options = new CSharpParseOptions(LanguageVersion.CSharp14);
Console.WriteLine($"{Path.GetFileName(package)} / Roslyn {typeof(CSharpCompilation).Assembly.GetName().Version} / .NET {Environment.Version}");
Console.WriteLine($"Analyzer SHA256 {Convert.ToHexString(SHA256.HashData(bytes.ToArray()))}");
const string path = "products/StateMachines/src/Immutive.StateMachines/Decision.cs";
var original = File.ReadAllText(Path.Combine(repo, path));
Console.WriteLine($"{path} SHA256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(repo, path))))}");
const string scenario = """
    using Immutive.StateMachines;
    readonly record struct Rule(bool Left)
    {
        public T Select<T>(T x, T y) => Left ? x : y;
        public U Apply<T,U>(T x, Func<T,U> f) => f(x);
    }
    static class Client
    {
        static Decision<T> Choose<T>(T next) where T : notnull => Decision<T>.Accept(next);
        static Decision<int> Value(int next) => Choose(next);
        static Decision<string> Text(string next) => Choose(next);
        static int UseRule(Rule rule) => rule.Select(2, 3);
        static int Call(Rule rule) => rule.Apply(2, i => i + 4);
        static int ClockInCallback(Rule rule) => rule.Apply(2, i => Environment.TickCount);
        static int ClockInReceiver() => new Rule(Environment.TickCount > 0).Select(2, 3);
        static int Mutable() { Choose(new int[1]); return 0; }
    }
    """;
await Check("Original", original);
await Check("Clock", original.Replace("return new(true, next, null);",
    "var stamp = Environment.TickCount; return new(true, next, null);"));

async Task Check(string label, string input)
{
    var subject = CSharpSyntaxTree.ParseText(input, options, path);
    var app = CSharpSyntaxTree.ParseText(scenario, options, "Scenario.cs");
    var policy = CSharpSyntaxTree.ParseText("global using System; [assembly: Immutive.Purity.PureByDefault]", options, "Mode.cs");
    var compilation = CSharpCompilation.Create("Demo", [subject, app, policy], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    CSharpGeneratorDriver.Create([markers.AsSourceGenerator()], parseOptions: options)
        .RunGeneratorsAndUpdateCompilation(compilation, out var analyzed, out var generated);
    var errors = analyzed.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated).ToArray();
    if (errors.Any()) throw new Exception(string.Join(", ", errors.AsEnumerable()));
    var findings = await analyzed.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
    if (findings.Any(d => d.Id is not ("PURE001" or "PURE002" or "PURE003")))
        throw new Exception(string.Join(", ", findings));
    foreach (var tree in new[] {subject, app})
    {
        var symbols = analyzed.GetSemanticModel(tree);
        var results = findings.Where(d => d.Location.SourceTree == tree)
            .ToDictionary(d => tree.GetRoot().FindToken(d.Location.SourceSpan.Start).Parent!.FirstAncestorOrSelf<MemberDeclarationSyntax>()!);
        var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
        if (methods.Length != (tree == subject ? 5 : 10))
            throw new InvalidOperationException("Review changed declarations");
        foreach (var method in methods)
        {
            var result = results.TryGetValue(method, out var d) ? d.Id : "clean";
            Console.WriteLine($"{label} {(tree == subject ? "Source" : "Added")} {result} {symbols.GetDeclaredSymbol(method)}");
        }
    }
}
