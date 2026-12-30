using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

Counts.HelperHits = !args.Contains("--no-helper");
Counts.StorageHits = !args.Contains("--no-storage");
var framework = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll")
    .Select(p => MetadataReference.CreateFromFile(p));
var analyzer = ImmutableArray.Create<DiagnosticAnalyzer>(new PurityAnalyzer());
var driver = new CompilationWithAnalyzersOptions(new AnalyzerOptions([]), null, false, false);
Console.WriteLine("callers,edit,attempts,bodyVisits,rowScans,formattedNames,effects");
foreach (int callers in new[] { 8, 128 })
{
    // Reuse the caller nodes. Change the helper and then restore it.
    var files = Enumerable.Range(0, callers).Select(i =>
        CSharpSyntaxTree.ParseText($$"""
            static class Order{{i}}
            {
                [Immutive.Purity.Pure] public static int Cost(Line line) => Rate.Add(line.Quantity);
            }
            """, path: $"Order{i}.cs"));
    var line = CSharpSyntaxTree.ParseText("public readonly record struct Line(int Quantity);", path: "Line.cs");
    var input = CSharpCompilation.Create("Sales", files.Append(line), framework,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(input, out var root, out _);
    foreach (var edit in new[] { "clean", "clock", "restore" })
    {
        var extra = edit == "clock" ? "System.Environment.TickCount" : "1";
        var helper = CSharpSyntaxTree.ParseText($"static class Rate {{ public static int Add(int n) => n + {extra}; }}",
            path: "Rate.cs");
        var work = root.AddSyntaxTrees(helper);
        if (work.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error)) throw new Exception("Invalid input");
        Counts.Checks = Counts.Bindings = Counts.Scans = Counts.Labels = 0;
        var diagnostics = await work.WithAnalyzers(analyzer, driver).GetAnalyzerDiagnosticsAsync();
        if (diagnostics.Length != (edit == "clock" ? callers : 0) ||
            diagnostics.Any(d => d.Id != "PURE001" || d.Location.SourceTree != helper ||
                            !d.GetMessage().Contains("Rate.Add")) || Counts.Checks != callers)
            throw new Exception($"Unexpected results for {edit} {callers} ({diagnostics.Length} / {Counts.Checks})");
        Console.WriteLine($"{callers},{edit},{Counts.Checks},{Counts.Bindings},{Counts.Scans},{Counts.Labels},{diagnostics.Length}");
    }
}

internal static class Counts
{
    public static bool HelperHits, StorageHits;
    public static int Checks, Bindings, Scans, Labels;
}
