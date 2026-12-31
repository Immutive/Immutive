using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Batch compilation amortizes compiler startup across independent small projects.
// The per-project manifest explicitly lists all references permitted for this step.
var cache = new Dictionary<string, MetadataReference>();
MetadataReference Metadata(string path) =>
    cache.TryGetValue(path, out var r) ? r : cache[path] = MetadataReference.CreateFromFile(path);
foreach (var job in JsonSerializer.Deserialize<Job[]>(File.ReadAllText(args[0]))!)
{
    var parse = new CSharpParseOptions(preprocessorSymbols: job.Symbols);
    var sources = job.Files.Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), parse)).ToList();
    sources.Add(CSharpSyntaxTree.ParseText($$"""
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        [assembly: System.Reflection.AssemblyVersion("{{job.Version}}.0")]
        """, parse));
    var options = new CSharpCompilationOptions(job.Exe ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
        optimizationLevel: OptimizationLevel.Release, deterministic: true, nullableContextOptions: NullableContextOptions.Enable,
        generalDiagnosticOption: ReportDiagnostic.Error);
    var build = CSharpCompilation.Create(job.Name, sources, job.References.Select(Metadata), options);
    var output = build.Emit(job.Output);
    if (!output.Success) throw new Exception(job.Name + "\n" + string.Join("\n", output.Diagnostics));
}

record Job(string Name, string Version, bool Exe, string[] Files, string[] Symbols, string[] References, string Output);
