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

// Keep the helper and its 128 callers in one compilation. Replace only the
// helper syntax tree and compare document diagnostics with whole snapshots.
string folder = args[0];
var library = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(library.GetType("Immutive.Purity.PurityAnalyzer", true)!)!;
var generator = (IIncrementalGenerator)Activator.CreateInstance(library.GetType("Immutive.Purity.MarkerGenerator", true)!)!;
var analyzers = ImmutableArray.Create(analyzer);
bool clockFirst = bool.Parse(args[2]), stress = bool.Parse(args[3]);
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or
        "System.Linq.dll" or "System.Collections.Immutable.dll" or "System.Collections.dll")
    .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
SyntaxTree Read(string file) => CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: Path.GetFileName(file));
var callers = Directory.GetFiles(folder, "Order*.cs").Order().Select(Read).ToArray();
if (callers.Length != 128) throw new InvalidOperationException("Expected 128 callers");
var model = Read(Path.Combine(folder, "Line.cs"));
var policy = Read(Path.Combine(folder, "Selection.cs"));
var helper = Read(Path.Combine(folder, "Adjuster.cs"));
string source = helper.GetText().ToString();
var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);

using var host = Process.GetCurrentProcess();
var start = Begin(host);
var client = CSharpCompilation.Create("Orders", callers.Append(policy).Append(model).Append(helper), references, options);
CSharpGeneratorDriver.Create(generator).RunGeneratorsAndUpdateCompilation(client, out var original, out var errors);
var generation = End(host, start);
if (!errors.IsEmpty) throw new InvalidOperationException("Marker generation failed");

var initial = await Edit(false);
await Edit(true);
await Edit(false);
var edits = new List<object>();
for (int i = 0; i < 3; ++i)
{
    edits.Add(await Edit(clockFirst));
    edits.Add(await Edit(!clockFirst));
}
using (var stop = new CancellationTokenSource())
{
    stop.Cancel();
    try
    {
        await original.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync(stop.Token);
        throw new InvalidOperationException("Expected cancellation");
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
}
if (stress)
    await Task.WhenAll(new[] { false, true, false, true }.Select(clock => Task.Run(() => Edit(clock))));
Console.WriteLine(JsonSerializer.Serialize(new
{
    roslyn = typeof(CSharpCompilation).Assembly.GetName().Version?.ToString(),
    runtime = Environment.Version.ToString(), processors = Environment.ProcessorCount,
    generate_ms = generation.Ms, generate_cpu_ms = generation.Cpu, generate_allocated_bytes = generation.Bytes,
    initial, edits, precancelled = true, concurrent_snapshots = stress ? 4 : 0
}));

static (TimeSpan Cpu, long Bytes, long Stamp) Begin(Process p) =>
    (p.TotalProcessorTime, GC.GetTotalAllocatedBytes(true), Stopwatch.GetTimestamp());

static (double Ms, double Cpu, long Bytes) End(Process p, (TimeSpan Cpu, long Bytes, long Stamp) from)
{
    var ms = Stopwatch.GetElapsedTime(from.Stamp).TotalMilliseconds;
    long bytes = GC.GetTotalAllocatedBytes(true) - from.Bytes;
    return (ms, (p.TotalProcessorTime - from.Cpu).TotalMilliseconds, bytes);
}

async Task<object> Edit(bool clock)
{
    using var process = Process.GetCurrentProcess();
    var before = Begin(process);
    var next = CSharpSyntaxTree.ParseText(clock ? source.Replace("n + delta", "n + System.Environment.TickCount") : source,
        path: helper.FilePath);
    var compilation = original.ReplaceSyntaxTree(helper, next);
    if (compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
        throw new InvalidOperationException("Edited compilation failed");
    var analysis = compilation.WithAnalyzers(analyzers);
    var entry = compilation.GetSemanticModel(callers[0]);
    var bind = End(process, before);

    before = Begin(process);
    var live = await analysis.GetAnalyzerSemanticDiagnosticsAsync(entry, null, CancellationToken.None);
    var doc = End(process, before);

    before = Begin(process);
    var build = await analysis.GetAnalyzerDiagnosticsAsync();
    var full = End(process, before);

    static string? Text(Location location) => location.SourceTree?.GetText().ToString(location.SourceSpan);
    bool Cause(Location location) => location.SourceTree == next && Text(location) == "System.Environment.TickCount";
    bool Valid(Diagnostic d) => d.Id == "PURE001" && d.Severity == DiagnosticSeverity.Error &&
        (Cause(d.Location) || Text(d.Location) == "Adjuster.Change(x.Quantity, extra)" && d.AdditionalLocations.Any(Cause));
    if (live.Length != (clock ? 1 : 0) || build.Length != (clock ? callers.Length + 1 : 0) ||
        clock && (live[0].Location.SourceTree != callers[0] ||
            !build.Select(d => d.Location.SourceTree).ToHashSet().SetEquals(callers.Append(next))) ||
        !live.Concat(build).All(Valid))
        throw new InvalidOperationException("Unexpected diagnostics: " + string.Join(", ", live.Concat(build).Take(3)));

    static string Position(Location location) => location.SourceTree?.FilePath + " " + location.SourceSpan;
    var details = live.Concat(build.OrderBy(d => d.Location.SourceTree?.FilePath, StringComparer.Ordinal)).Select(d =>
        $"{d.Id} {d.Severity} {Position(d.Location)} {d.GetMessage(CultureInfo.InvariantCulture)} " +
        string.Join(", ", d.AdditionalLocations.Select(Position)));
    var proof = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", details))));
    return new { clock, bind_ms = bind.Ms, bind_cpu_ms = bind.Cpu, bind_allocated_bytes = bind.Bytes,
        document_ms = doc.Ms, document_cpu_ms = doc.Cpu, document_allocated_bytes = doc.Bytes,
        subsequent_build_ms = full.Ms, subsequent_build_cpu_ms = full.Cpu, subsequent_build_allocated_bytes = full.Bytes,
        diagnostics = build.Length, proof };
}
