using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

// Use the same analyzer for separate compilations containing identically named symbols.
var library = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[0]));
var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(library.GetType("Immutive.Purity.PurityAnalyzer", true)!)!;
var generator = (IIncrementalGenerator)Activator.CreateInstance(library.GetType("Immutive.Purity.MarkerGenerator", true)!)!;
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(path => Path.GetFileName(path) is "System.Private.CoreLib.dll" or "System.Runtime.dll")
    .Select(path => MetadataReference.CreateFromFile(path)).ToArray();
var outcomes = new Dictionary<string, string>();

await Check("root-cycle", "PURE003", """
    [Pure] static int Call(int n) => Call(n);
    """);
await Check("helper-cycle", "PURE003", """
    [Pure] static int Call(int n) => A(n);
    static int A(int n) => B(n);
    static int B(int n) => A(n);
    """);
await Check("effect-after-cycle", "PURE001", """
    [Pure] static int Call(int n) => Call(n) + Id(n) + Id(n) + Clock();
    static int Id(int n) => n;
    static int Clock() => Environment.TickCount;
    """);
await Check("cyclic-storage", "PURE003", """
    [Immutive.Immutability.Immutable] sealed record Node(Node Next, int N);
    [Pure] static int Call(Node n) => n.N;
    """);
await Check("different-members", "PURE001", """
    readonly record struct Left(int N);
    readonly record struct Right(int Value) { public int N => Environment.TickCount; }
    [Pure] static int Call(Left a, Right b) => a.N + a.N + b.N;
    """);
await Check("two-storage-types", "", """
    readonly record struct Left(int N);
    readonly record struct Right(int N);
    [Pure] static int Call(Left a, Right b) => a.N + b.N + a.N + b.N;
    """);
await Check("generic-substitution", "PURE003", """
    readonly record struct Box<T>(T Data);
    [Pure] static int Call(Box<int> a, Box<int[]> b) => a.Data + a.Data;
    """);
await Check("tuple-owner", "", """
    readonly record struct Pair((int N, int M) Values);
    [Pure] static int Call(Pair x) => x.Values.N + x.Values.M;
    """);
foreach (int size in new[] { 255, 256 })
{
    var fields = string.Join(" ", Enumerable.Range(0, size).Select(i => $"public readonly int F{i};"));
    await Check($"budget-{size}", size == 255 ? "" : "PURE003",
        $"readonly struct Row {{ {fields} }} [Pure] static int Call(Row x) => x.F0;");
}
Console.WriteLine(JsonSerializer.Serialize(outcomes));

async System.Threading.Tasks.Task Check(string label, string expected, string members)
{
    var syntax = CSharpSyntaxTree.ParseText("""
        using System;
        using Immutive.Purity;
        namespace Immutive.Immutability { sealed class ImmutableAttribute : Attribute { } }
        """ + " static class Test { " + members + " }");
    var client = CSharpCompilation.Create("Orders", [syntax], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    CSharpGeneratorDriver.Create(generator).RunGeneratorsAndUpdateCompilation(client, out var compilation, out var errors);
    if (!errors.IsEmpty || compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
        throw new InvalidOperationException(label + " " + string.Join(", ", compilation.GetDiagnostics()));
    var found = await compilation.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
    if (string.Join(",", found.Select(d => d.Id)) != expected)
        throw new InvalidOperationException(label + " " + string.Join(", ", found));
    static string At(Location site) => site.SourceSpan.ToString();
    outcomes[label] = string.Join("\n", found.Select(d =>
        $"{d.Id} {d.Severity} {At(d.Location)} {d.GetMessage(CultureInfo.InvariantCulture)} " +
        string.Join(", ", d.AdditionalLocations.Select(At))).Select(s => s.TrimEnd()));
}
