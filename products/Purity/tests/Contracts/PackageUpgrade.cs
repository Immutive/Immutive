using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

// Compare two trusted local builds on a common consumer. Do not infer
// compatibility from the development project's output directory.
internal static class PackageUpgrade
{
    public static async Task Compare(string baseline, PortableExecutableReference[] framework)
    {
        using var package = ZipFile.OpenRead(baseline);
        using var source = package.Entries.Single(e => e.FullName ==
            "analyzers/dotnet/cs/Immutive.Purity.Analyzers.dll").Open();
        using var image = new MemoryStream();
        source.CopyTo(image);
        var old = Assembly.Load(image.ToArray());
        var current = typeof(PurityAnalyzer).Assembly;
        if (old == current || old.ManifestModule.ModuleVersionId == current.ManifestModule.ModuleVersionId)
            throw new Exception("Expected a distinct previous analyzer");
        var previous = await Snapshot(old);
        var next = await Snapshot(current);
        if (previous != next) throw new Exception($"Upgrade contract changed: {previous} -> {next}");
        Console.WriteLine("PASS package upgrade (generated source, diagnostic descriptors, unchanged consumer)");

        async Task<(string Markers, string Rules, string Findings)> Snapshot(Assembly assembly)
        {
            var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(
                assembly.GetType("Immutive.Purity.PurityAnalyzer", throwOnError: true)!)!;
            var generator = (IIncrementalGenerator)Activator.CreateInstance(
                assembly.GetType("Immutive.Purity.MarkerGenerator", throwOnError: true)!)!;
            var tree = CSharpSyntaxTree.ParseText("""
                using Immutive.Purity;
                [assembly: PureByDefault]
                static class Sales
                {
                    public static int Price(int units) => units * 5;
                    public static int Split(int n) => 9 / n;
                    public static int Clock() => System.Environment.TickCount;
                    [Impure] public static int Read() => System.Environment.TickCount;
                    public static int ReadAgain() => Read();
                    public static object Unknown() => null;
                }
                """);
            var input = CSharpCompilation.Create("Upgrade", [tree], framework,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var driver = CSharpGeneratorDriver.Create(generator).RunGeneratorsAndUpdateCompilation(
                input, out var output, out var failures);
            if (!failures.IsEmpty || output.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                throw new Exception("Upgrade input failed to compile");
            var markers = driver.GetRunResult().GeneratedTrees.Single().GetText().ToString();
            var rules = analyzer.SupportedDiagnostics.OrderBy(d => d.Id, StringComparer.Ordinal)
                .Select(d => $"{d.Id} {d.DefaultSeverity} {d.IsEnabledByDefault} {d.Category} {d.Title} {d.MessageFormat}");
            var diagnostics = await output.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
            if (diagnostics.Length != 4 || diagnostics.Count(d => d.Id == "PURE001") != 2 ||
                diagnostics.Count(d => d.Id == "PURE002") != 1 || diagnostics.Count(d => d.Id == "PURE003") != 1)
                throw new Exception("Upgrade control failed: " + string.Join(", ", diagnostics));
            var findings = diagnostics.OrderBy(d => d.Location.SourceSpan.Start)
                .Select(d => $"{d.Id} {d.Severity} {d.Location.SourceSpan} {d.GetMessage()}");
            return (markers, string.Join("\n", rules), string.Join("\n", findings));
        }
    }
}
