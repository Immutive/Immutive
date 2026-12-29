using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

if (args is ["--legacy-output", var binary])
{
    Legacy.Verify(binary);
    return;
}
var folder = args.Single();
bool legacy = File.Exists(Path.Combine(folder, "LegacyOrders.csproj"));
var files = Directory.GetFiles(folder, "Order*.cs").Order().ToArray();
if (files.Length == 0) throw new InvalidOperationException("Missing live-edit workload");
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or
        "System.Linq.dll" or "System.Collections.Immutable.dll" or "System.Collections.dll")
    .Select(p => MetadataReference.CreateFromFile(p));
var settings = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(folder, "Selection.cs")));
var records = legacy
    ? CSharpSyntaxTree.ParseText(Legacy.Marker(folder), path: "Immutive.ImmutableAttribute.g.cs")
    : CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(folder, "Line.cs")));
var callers = (legacy ? Array.Empty<string>() : files)
    .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), path: Path.GetFileName(f))).ToArray();
var editFile = legacy ? "Order.cs" : "Adjuster.cs";
var helperSource = File.ReadAllText(Path.Combine(folder, editFile));
var helper = CSharpSyntaxTree.ParseText(helperSource, path: editFile);
var original = legacy ? "Price * Quantity" : "n + delta";
var changed = legacy ? "System.Environment.TickCount" : "n + System.Environment.TickCount";
var input = CSharpCompilation.Create("Orders", callers.Append(settings).Append(records).Append(helper), references,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
    input, out var output, out var generatorErrors);
if (!generatorErrors.IsEmpty || output.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
    throw new InvalidOperationException("Invalid benchmark compilation");
var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new PurityAnalyzer());

// Report the first diagnostic requests separately. Their costs may include
// JIT and analyzer startup. All requests exclude compilation preparation,
// marker generation and IDE UI. Allocations cover all managed threads.
var initial = await Analyze(original);
await Analyze(changed);
await Analyze(original);
var traces = new List<object>();
for (int i = 0; i < 3; ++i)
{
    traces.Add(await Analyze(changed));
    traces.Add(await Analyze(original));
}

// Cancellation is a contract, not a timing threshold. Reuse the analyzer in
// concurrent, conflicting snapshots after observing the cancelled request.
using (var stop = new CancellationTokenSource())
{
    stop.Cancel();
    try
    {
        await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync(stop.Token);
        throw new InvalidOperationException("Expected cancellation");
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
}
var edits = new[] { original, changed, original, changed };
await Task.WhenAll(edits.Select(edit => Task.Run(() => Analyze(edit))));
Console.WriteLine(JsonSerializer.Serialize(new
{
    roslyn = typeof(CSharpCompilation).Assembly.GetName().Version?.ToString(),
    runtime = Environment.Version.ToString(), processors = Environment.ProcessorCount,
    warmup_edits = 3, initial, edits = traces, precancelled = true, concurrent_snapshots = edits.Length
}));

async Task<object> Analyze(string expression)
{
    var replacement = CSharpSyntaxTree.ParseText(helperSource.Replace(original, expression), path: helper.FilePath);
    var compilation = output.ReplaceSyntaxTree(helper, replacement);
    if (compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
        throw new InvalidOperationException("Edit failed to compile");
    var analysis = compilation.WithAnalyzers(analyzers);
    var model = compilation.GetSemanticModel(legacy ? replacement : callers[0]);
    long startBytes = GC.GetTotalAllocatedBytes(precise: true);
    long start = Stopwatch.GetTimestamp();
    var live = await analysis.GetAnalyzerSemanticDiagnosticsAsync(model, null, CancellationToken.None);
    var documentMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    long documentBytes = GC.GetTotalAllocatedBytes(precise: true) - startBytes;

    startBytes = GC.GetTotalAllocatedBytes(precise: true);
    start = Stopwatch.GetTimestamp();
    var build = await analysis.GetAnalyzerDiagnosticsAsync();
    var fullMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    long fullBytes = GC.GetTotalAllocatedBytes(precise: true) - startBytes;

    bool clock = expression.Contains("TickCount", StringComparison.Ordinal);
    if (legacy)
    {
        Legacy.Validate(live, replacement, clock);
        Legacy.Validate(build, replacement, clock);
    }
    else if (live.Length != (clock ? 1 : 0) || build.Length != (clock ? callers.Length + 1 : 0) ||
        live.Concat(build).Any(d => d.Id != "PURE001" || d.Severity != DiagnosticSeverity.Error) ||
        clock && (live[0].Location.SourceTree != callers[0] ||
            !live[0].AdditionalLocations.Any(location => location.SourceTree == replacement) ||
            !build.Select(d => d.Location.SourceTree).ToHashSet().SetEquals(callers.Append(replacement))))
        throw new InvalidOperationException("Edited diagnostics do not match the current snapshot");
    return new { clock, document_ms = documentMs, document_allocated_bytes = documentBytes,
        subsequent_build_ms = fullMs, subsequent_build_allocated_bytes = fullBytes,
        diagnostics = build.Length };
}
