using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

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

// Keep the vendor library as written. No generator, annotations or assumptions in the producer.
var vendor = Load("products/Purity/examples/ExternalRules/Vendor/Rules.cs");
await Compare(vendor, """
    static class Shopper
    {
        public static long Tax(int price, int rate) => Vendor.Pricing.Tax(price, rate);
        public static long DefaultTax(int price) => Vendor.Pricing.Tax(price);
        public static int ReadRate() => Vendor.Pricing.DefaultRate;
        public static bool Match(string a, string b, Vendor.CodeMode mode) => Vendor.Codes.Match(a, b, mode);
    }
    """);

// Same extraction as tests/Field's DisplaySource, with the producer's generator and policy omitted.
var app = Load("products/StructuralView/site/Playground/App.razor.cs");
var methods = app.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
    .Where(m => m.Modifiers.Any(SyntaxKind.StaticKeyword)).ToArray();
if (methods.Length != 2 || !methods.Select(m => m.Identifier.Text).Order().SequenceEqual(["Number", "Pressed"]))
    throw new InvalidOperationException("Review the playground sample.");
var exports = ClassDeclaration("App").AddModifiers(Token(SyntaxKind.PublicKeyword), Token(SyntaxKind.StaticKeyword))
    .AddMembers(methods.Select(m => m.WithModifiers(TokenList(Token(SyntaxKind.PublicKeyword), Token(SyntaxKind.StaticKeyword)))).ToArray());
var unit = CompilationUnit().AddUsings(UsingDirective(ParseName("System.Globalization"))).AddMembers(exports);
await Compare(CSharpSyntaxTree.Create(unit, options, app.FilePath), """
    static class DisplayClient
    {
        public static string Format(decimal value) => App.Number(value);
        public static string State(bool value) => App.Pressed(value);
    }
    """);

SyntaxTree Load(string path)
{
    var file = Path.Combine(repo, path);
    Console.WriteLine($"{path} SHA256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))}");
    return CSharpSyntaxTree.ParseText(File.ReadAllText(file), options, path);
}

async Task Compare(SyntaxTree input, string code)
{
    var settings = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true);
    var source = CSharpCompilation.Create("Library", [input], references, settings);
    using var image = new MemoryStream();
    var emitted = source.Emit(image);
    if (!emitted.Success) throw new Exception(string.Join(", ", emitted.Diagnostics));
    var calls = CSharpSyntaxTree.ParseText("[assembly: Immutive.Purity.PureByDefault]\n" + code, options, "Client.cs");
    var client = CSharpCompilation.Create("Client", [calls], references, settings);
    CSharpGeneratorDriver.Create([markers.AsSourceGenerator()], parseOptions: options)
        .RunGeneratorsAndUpdateCompilation(client, out var analyzed, out var generated);
    if (generated.Any()) throw new Exception(string.Join(", ", generated));
    await Check("Source", source.ToMetadataReference());
    await Check("Binary", MetadataReference.CreateFromImage(image.ToArray()));

    async Task Check(string kind, MetadataReference reference)
    {
        var bound = analyzed.AddReferences(reference);
        var errors = bound.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Any()) throw new Exception(string.Join(", ", errors.AsEnumerable()));
        var findings = await bound.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
        if (findings.Any(d => d.Id is not ("PURE001" or "PURE002" or "PURE003") || d.Location.SourceTree != calls))
            throw new Exception(string.Join(", ", findings));
        var results = findings.ToDictionary(d =>
            calls.GetRoot().FindToken(d.Location.SourceSpan.Start).Parent!.FirstAncestorOrSelf<MethodDeclarationSyntax>()!.Identifier.Text);
        foreach (var member in calls.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            var name = member.Identifier.Text;
            var verdict = results.TryGetValue(name, out var diagnostic) ? $"{diagnostic.Id} {diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}" : "clean";
            Console.WriteLine($"{kind} {name} {verdict}");
        }
    }
}
