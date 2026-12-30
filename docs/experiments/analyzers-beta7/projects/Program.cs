using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

// Run one trusted analyzer in a fresh process. Keep all 128 caller trees.
// Edit the producer project and supply a live reference to each new snapshot.
var folder = args[0];
var library = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(library.GetType("Immutive.Purity.PurityAnalyzer", true)!)!;
var generator = (IIncrementalGenerator)Activator.CreateInstance(library.GetType("Immutive.Purity.MarkerGenerator", true)!)!;
var analyzers = ImmutableArray.Create(analyzer);
bool clockFirst = bool.Parse(args[2]);
var files = Directory.GetFiles(folder, "Order*.cs").Order().ToArray();
if (files.Length != 128) throw new InvalidOperationException("Expected 128 callers");
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or
        "System.Linq.dll" or "System.Collections.Immutable.dll" or "System.Collections.dll")
    .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
SyntaxTree Read(string file) => CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: Path.GetFileName(file));
var callers = files.Select(Read).ToArray();
var model = Read(Path.Combine(folder, "Line.cs"));
var policy = Read(Path.Combine(folder, "Selection.cs"));
var helper = Read(Path.Combine(folder, "Adjuster.cs"));
var source = helper.GetText().ToString();
var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
using var proc = Process.GetCurrentProcess();
var start = Stopwatch.GetTimestamp();
var client = Generate(CSharpCompilation.Create("Orders", callers.Append(policy).Append(model), references, options));
var producer = Generate(CSharpCompilation.Create("Pricing", [helper, policy], references, options));
var generateMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

var initial = await Edit(false);
await Edit(true);
await Edit(false);
var edits = new List<object>();
for (int i = 0; i < 3; ++i)
{
    edits.Add(await Edit(clockFirst));
    edits.Add(await Edit(!clockFirst));
}
await Task.WhenAll(Edit(false), Edit(true), Edit(false), Edit(true));
Console.WriteLine(JsonSerializer.Serialize(new
{
    roslyn = typeof(CSharpCompilation).Assembly.GetName().Version?.ToString(),
    runtime = Environment.Version.ToString(), processors = Environment.ProcessorCount,
    generate_ms = generateMs, initial, edits, concurrent_snapshots = 4
}));

Compilation Generate(Compilation input)
{
    CSharpGeneratorDriver.Create(generator).RunGeneratorsAndUpdateCompilation(input, out var output, out var errors);
    if (!errors.IsEmpty) throw new InvalidOperationException("Marker generation failed");
    return output;
}

async Task<object> Edit(bool clock)
{
    var edit = Stopwatch.GetTimestamp();
    var next = CSharpSyntaxTree.ParseText(clock ? source.Replace("n + delta", "n + System.Environment.TickCount") : source,
        path: helper.FilePath);
    var pricing = producer.ReplaceSyntaxTree(helper, next);
    var compilation = client.AddReferences(pricing.ToMetadataReference());
    if (pricing.GetDiagnostics().Concat(compilation.GetDiagnostics()).Any(d => d.Severity == DiagnosticSeverity.Error))
        throw new InvalidOperationException("Edited producer or caller did not compile");
    var analysis = compilation.WithAnalyzers(analyzers);
    var entry = compilation.GetSemanticModel(callers[0]);
    var bindMs = Stopwatch.GetElapsedTime(edit).TotalMilliseconds;

    var docCpu = proc.TotalProcessorTime;
    long before = GC.GetTotalAllocatedBytes(true);
    long stamp = Stopwatch.GetTimestamp();
    var live = await analysis.GetAnalyzerSemanticDiagnosticsAsync(entry, null, CancellationToken.None);
    var docMs = Stopwatch.GetElapsedTime(stamp).TotalMilliseconds;
    long docBytes = GC.GetTotalAllocatedBytes(true) - before;
    var docCpuMs = (proc.TotalProcessorTime - docCpu).TotalMilliseconds;

    var buildCpu = proc.TotalProcessorTime;
    before = GC.GetTotalAllocatedBytes(true);
    stamp = Stopwatch.GetTimestamp();
    var build = await analysis.GetAnalyzerDiagnosticsAsync();
    var buildMs = Stopwatch.GetElapsedTime(stamp).TotalMilliseconds;
    long buildBytes = GC.GetTotalAllocatedBytes(true) - before;
    var buildCpuMs = (proc.TotalProcessorTime - buildCpu).TotalMilliseconds;

    if (live.Length != (clock ? 1 : 0) || build.Length != (clock ? callers.Length : 0) ||
        clock && (live[0].Location.SourceTree != callers[0] ||
            !build.Select(d => d.Location.SourceTree).ToHashSet().SetEquals(callers)) ||
        live.Concat(build).Any(d => d.Id != "PURE001" || d.Severity != DiagnosticSeverity.Error ||
            d.Location.SourceTree?.GetText().ToString(d.Location.SourceSpan) != "Adjuster.Change(x.Quantity, extra)" ||
            !d.GetMessage(CultureInfo.InvariantCulture).Contains("Adjuster.Change", StringComparison.Ordinal)))
        throw new InvalidOperationException("Unexpected diagnostics: " + string.Join(", ", live.Concat(build).Take(3)));
    string Position(Location location) => location.SourceTree?.FilePath + " " + location.SourceSpan;
    var details = live.Concat(build.OrderBy(d => d.Location.SourceTree?.FilePath, StringComparer.Ordinal)).Select(d =>
        $"{d.Id} {d.Severity} {Position(d.Location)} {d.GetMessage(CultureInfo.InvariantCulture)} " +
        string.Join(", ", d.AdditionalLocations.Select(Position)));
    var proof = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", details))));
    return new { clock, bind_ms = bindMs, document_ms = docMs, document_cpu_ms = docCpuMs,
        document_allocated_bytes = docBytes, subsequent_build_ms = buildMs, subsequent_build_cpu_ms = buildCpuMs,
        subsequent_build_allocated_bytes = buildBytes, diagnostics = build.Length, proof };
}
