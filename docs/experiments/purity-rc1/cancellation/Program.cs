using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

const int callers = 128;
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll")
    .Select(p => MetadataReference.CreateFromFile(p));
var files = Enumerable.Range(0, callers).Select(i => CSharpSyntaxTree.ParseText($$"""
    static class Order{{i}}
    {
        [Immutive.Purity.Pure] public static int Cost(Line line) => Rate.Add(line.Quantity);
    }
    """, path: $"Order{i}.cs"));
var line = CSharpSyntaxTree.ParseText("public readonly record struct Line(int Quantity);", path: "Line.cs");
SyntaxTree Helper(string extra) => CSharpSyntaxTree.ParseText(
    $"static class Rate {{ public static int Add(int n) => n + {extra}; }}", path: "Rate.cs");
var original = Helper("1");
var input = CSharpCompilation.Create("Orders", files.Append(line).Append(original), references,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(input, out var root, out var generated);
if (!generated.IsEmpty) throw new Exception("Generator diagnostics");
var gate = new Gate();
var observed = new Options();
var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new PurityAnalyzer(), gate);
var driver = new CompilationWithAnalyzersOptions(new AnalyzerOptions([], observed), null, false, false);
CompilationWithAnalyzers Start(Compilation compilation)
{
    if (compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
        throw new Exception("Compilation failed");
    return compilation.WithAnalyzers(analyzers, driver);
}

var active = Start(root);
using var cancel = new CancellationTokenSource();
var first = Task.Run(() => active.GetAnalyzerDiagnosticsAsync(cancel.Token));
var limit = TimeSpan.FromSeconds(30);
await gate.Entered.Task.WaitAsync(limit);
if (!observed.Global.Started || first.IsCompleted || cancel.IsCancellationRequested)
    throw new Exception("Expected a pending analysis and a Purity compilation-start callback");
cancel.Cancel();
try
{
    await first.WaitAsync(limit);
    throw new Exception("Expected cancellation");
}
catch (OperationCanceledException) when (first.IsCanceled)
{
    Console.WriteLine("PASS Purity start observed, 8 caller callbacks reached, diagnostic request canceled");
}

async Task Check(string stage, CompilationWithAnalyzers session, SyntaxTree? clock = null)
{
    var diagnostics = await session.GetAnalyzerDiagnosticsAsync().WaitAsync(limit);
    if (diagnostics.Length != (clock == null ? 0 : callers) || diagnostics.Any(d =>
        d.Id != "PURE001" || d.Location.SourceTree != clock ||
        d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan) != "System.Environment.TickCount" ||
        !d.GetMessage().Contains("Rate.Add")) ||
        diagnostics.Select(d => d.GetMessage()).Distinct().Count() != diagnostics.Length)
        throw new Exception($"Unexpected {stage} diagnostics: {string.Join(", ", diagnostics.Take(3))}");
    Console.WriteLine($"PASS {stage} callers={callers} PURE001={diagnostics.Length} other=0");
}
await Check("retry", active);
var clock = Helper("System.Environment.TickCount");
var changed = root.ReplaceSyntaxTree(original, clock);
await Check("clock", Start(changed), clock);
await Check("restore", Start(changed.ReplaceSyntaxTree(clock, Helper("1"))));

// Observe the actual package's compilation-start lookup without overriding its settings.
sealed class Options : AnalyzerConfigOptionsProvider
{
    internal readonly GlobalLookup Global = new();
    public override AnalyzerConfigOptions GlobalOptions => Global;
    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Global;
    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Global;
}

sealed class GlobalLookup : AnalyzerConfigOptions
{
    public volatile bool Started;
    public override bool TryGetValue(string key, out string value)
    {
        if (key == "immutive_purity_include_blockers") Started = true;
        value = "";
        return false;
    }
}

sealed class Gate : DiagnosticAnalyzer
{
    internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int callbacks;
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [new("TEST001", "Probe", "Probe", "Test", DiagnosticSeverity.Warning, true)];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxNodeAction(c =>
        {
            if (!c.Node.SyntaxTree.FilePath.StartsWith("Order", StringComparison.Ordinal) ||
                Interlocked.Increment(ref callbacks) != 8) return;
            Entered.SetResult();
            if (!c.CancellationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(30)))
                throw new TimeoutException("No cancellation observed by callback");
            c.CancellationToken.ThrowIfCancellationRequested();
        }, SyntaxKind.MethodDeclaration);
    }
}
