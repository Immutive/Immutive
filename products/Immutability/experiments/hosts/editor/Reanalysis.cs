using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

// Re-run full solution diagnostics after an in-memory edit. This measures the
// compiler and analyzer together, not the debounce time of an IDE.
internal static partial class Reanalysis
{
    const string Clean = "ImmutableArray<double>";
    static readonly string[] Types = ["double[]", "IReadOnlyList<double>", Clean];

    public static async Task Measure(Project template, ImmutableArray<DiagnosticAnalyzer> analyzers,
        int models, int rounds, string mode = "--scale")
    {
        int parents = models / 20;
        var generated = (await template.GetSourceGeneratedDocumentsAsync()).Single();
        var marker = await generated.GetTextAsync();
        using var baseline = new AdhocWorkspace();
        using var measured = new AdhocWorkspace();
        var control = Open(baseline, template, marker, models, parents);
        var package = Open(measured, template, mode == "--control" ? marker : null, models, parents);
        if (mode == "--dispatch") analyzers = [new DispatchProbe(analyzers.Single())];
        var rows = new List<object>();
        for (int round = -2; round < rounds; round++)
        {
            bool controlFirst = round % 2 == 0;
            for (int i = 0; i < Types.Length; i++)
            {
                var first = await Edit(controlFirst ? control : package, i, analyzers, parents);
                var second = await Edit(controlFirst ? package : control, i, analyzers, parents);
                if (analyzers[0] is DispatchProbe probe && probe.TakeCount() != models)
                    throw new InvalidOperationException("Expected a named-type callback for every model.");
                if (round >= 0)
                    rows.Add(new { round, type = Types[i], controlFirst,
                        control = controlFirst ? first : second, package = controlFirst ? second : first });
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new { mode, models, parents, rows }));
    }

    // Same generator, descriptors, analysis driver and symbol registration, but no rules.
    // This isolates host overhead. It is not a functioning immutability check.
    sealed class DispatchProbe(DiagnosticAnalyzer analyzer) : DiagnosticAnalyzer
    {
        private int count;
        public int TakeCount() => Interlocked.Exchange(ref count, 0);
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => analyzer.SupportedDiagnostics;
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(start =>
                start.RegisterSymbolAction(_ => Interlocked.Increment(ref count), SymbolKind.NamedType));
        }
    }

    // Isolate repeated references within one root. Run fresh analyzer drivers
    // over a warm compilation. These are not edit-to-diagnostic measurements.
    public static async Task Shared(Project template, ImmutableArray<DiagnosticAnalyzer> analyzers, string mode)
    {
        using var workspace = new AdhocWorkspace();
        var project = Open(workspace, template, null, 1000, 999, aliases: true);
        var compilation = (await workspace.CurrentSolution.GetProject(project.id.ProjectId)!.GetCompilationAsync())!;
        if (compilation.GetDiagnostics().Any(d => d.Severity >= DiagnosticSeverity.Warning))
            throw new InvalidOperationException("Invalid shared model.");
        if (mode == "--callbacks")
        {
            await Callbacks(compilation, analyzers.Single());
            return;
        }
        var rows = new List<object>();
        for (int i = -3; i < 15; i++)
        {
            var before = GC.GetTotalAllocatedBytes(true);
            var start = Stopwatch.GetTimestamp();
            var analysis = mode == "--shared-profile" ? LoggedAnalysis(compilation, analyzers)
                                                      : compilation.WithAnalyzers(analyzers);
            var diagnostics = await analysis.GetAnalyzerDiagnosticsAsync();
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var allocated = GC.GetTotalAllocatedBytes(true) - before;
            if (!diagnostics.IsEmpty) throw new InvalidOperationException(diagnostics.First().ToString());
            double? callbackMs = null;
            if (mode == "--shared-profile")
            {
                var telemetry = await analysis.GetAnalyzerTelemetryInfoAsync(analyzers.Single(), CancellationToken.None);
                callbackMs = telemetry.ExecutionTime.TotalMilliseconds;
            }
            if (i >= 0) rows.Add(new { elapsed, allocated, callbackMs });
        }
        Console.WriteLine(JsonSerializer.Serialize(rows));
    }

    // A white-box microbenchmark for the two builds with the same Rules entry point.
    // Bind once before timing. This bypasses Roslyn scheduling, never an acceptance test.
    static async Task Callbacks(Compilation compilation, DiagnosticAnalyzer analyzer)
    {
        var probe = new Probe(analyzer);
        var measured = await compilation.WithAnalyzers([probe]).GetAnalyzerDiagnosticsAsync();
        if (!measured.IsEmpty || probe.Models != 1000) throw new InvalidOperationException("Invalid probe results.");
        Console.WriteLine(JsonSerializer.Serialize(probe.Rows));
    }

    // Serial symbol actions use the real compiler context. Repeat on each warm symbol
    // to reduce stopwatch noise. The model must be clean, including the child type.
    sealed class Probe(DiagnosticAnalyzer analyzer) : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => analyzer.SupportedDiagnostics;
        public int Models { get; private set; }
        private (double elapsed, double allocated)[] Totals { get; } = new (double, double)[15];
        public IEnumerable<object> Rows => Totals.Select(x => new { x.elapsed, x.allocated });

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterCompilationStartAction(start =>
            {
                // Roslyn may fork a compilation when it builds the driver. Resolve
                // symbols in the fork whose declarations are actually being visited.
                var marker = start.Compilation.Assembly.GetTypeByMetadataName("Immutive.Immutability.ImmutableAttribute")!;
                var rules = analyzer.GetType().GetNestedType("Rules", BindingFlags.NonPublic)!;
                var target = Activator.CreateInstance(rules, start.Compilation, marker);
                var analyze = rules.GetMethod("Analyze")!.CreateDelegate<Action<SymbolAnalysisContext>>(target);
                start.RegisterSymbolAction(symbol =>
                {
                    if (symbol.Symbol.Name != "Team" && !symbol.Symbol.Name.StartsWith("Batch", StringComparison.Ordinal)) return;
                    if (!symbol.Symbol.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker)))
                        throw new InvalidOperationException("Missing marker.");
                    Measure(symbol, analyze);
                }, SymbolKind.NamedType);
            });
        }

        void Measure(SymbolAnalysisContext context, Action<SymbolAnalysisContext> analyze)
        {
            Models++;
            const int repeats = 20;
            for (int i = -3; i < Totals.Length; i++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                for (int pass = 0; pass < repeats; pass++) analyze(context);
                var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds / repeats;
                var allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)repeats;
                if (i < 0) continue;
                Totals[i].elapsed += elapsed;
                Totals[i].allocated += allocated;
            }
        }
    }

    // Separating the compiler from the analyzer changes scheduling. Keep the
    // original end-to-end measurement and its budgets independent of this probe.
    public static async Task Profile(Project template, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const int models = 1000, parents = 50;
        using var workspace = new AdhocWorkspace();
        var project = Open(workspace, template, null, models, parents);
        var rows = new List<object>();
        for (int round = -2; round < 20; round++)
            for (int i = 0; i < Types.Length; i++)
            {
                var (before, change, old) = await Prepare(project, i);
                var start = Stopwatch.GetTimestamp();
                var compilation = (await Apply(workspace, before, change, old))!;
                var editMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                start = Stopwatch.GetTimestamp();
                var errors = compilation.GetDiagnostics();
                var compilerMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (errors.Any(d => d.Severity >= DiagnosticSeverity.Warning))
                    throw new InvalidOperationException("Unexpected compiler diagnostic.");
                var bytes = GC.GetTotalAllocatedBytes(true);
                start = Stopwatch.GetTimestamp();
                var analysis = LoggedAnalysis(compilation, analyzers);
                var diagnostics = await analysis.GetAnalyzerDiagnosticsAsync();
                var analyzerMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                var allocated = GC.GetTotalAllocatedBytes(true) - bytes;
                var telemetry = await analysis.GetAnalyzerTelemetryInfoAsync(analyzers.Single(), CancellationToken.None);
                var warnings = await Verify(workspace, project.id, diagnostics, i, parents, true);
                if (round >= 0)
                    rows.Add(new { round, type = Types[i], editMs, compilerMs, analyzerMs, allocated, warnings,
                        callbackMs = telemetry.ExecutionTime.TotalMilliseconds });
            }
        Console.WriteLine(JsonSerializer.Serialize(new { models, parents, rows }));
    }

    static CompilationWithAnalyzers LoggedAnalysis(Compilation compilation, ImmutableArray<DiagnosticAnalyzer> analyzers) =>
        compilation.WithAnalyzers(analyzers, new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([]), null, concurrentAnalysis: true, logAnalyzerExecutionTime: true, reportSuppressedDiagnostics: false));

    static (Workspace workspace, DocumentId id) Open(AdhocWorkspace workspace, Project template, SourceText? marker,
        int models, int parents, bool aliases = false, bool split = false)
    {
        var project = workspace.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(),
            "WorkingHours", "WorkingHours", LanguageNames.CSharp, compilationOptions: template.CompilationOptions,
            parseOptions: template.ParseOptions, metadataReferences: template.MetadataReferences,
            analyzerReferences: marker is null ? template.AnalyzerReferences : []));
        if (marker is not null)
            workspace.AddDocument(project.Id, "Immutive.ImmutableAttribute.g.cs", marker);
        var sources = Enumerable.Range(0, models - 1).Select(n => aliases
            ? $"[Immutable] sealed record Batch{n}(Team Current, Team Backup);"
            : n < parents ? $"[Immutable] sealed record Batch{n}(ImmutableArray<Team> Teams);"
            : $"[Immutable] sealed record Booking{n}(int Id, double Value);");
        string extra = "";
        if (split)
        {
            // Keep the model graph intact. Five parents and 44 unrelated records share Team.cs.
            extra = "\n" + string.Join("\n", sources.Take(LocalParents).Concat(sources.Skip(parents).Take(44)));
            workspace.AddDocument(project.Id, "Bookings.cs", SourceText.From(
                "using Immutive.Immutability;\n" + string.Join("\n", sources.Skip(parents + 44))));
            sources = sources.Take(parents).Skip(LocalParents);
        }
        workspace.AddDocument(project.Id, "Batches.cs", SourceText.From(
            "using System.Collections.Immutable;\nusing Immutive.Immutability;\n" + string.Join("\n", sources)));
        var doc = workspace.AddDocument(project.Id, "Team.cs", SourceText.From(
            "using System.Collections.Generic;\nusing System.Collections.Immutable;\nusing Immutive.Immutability;\n" +
            $"[Immutable] sealed record Team({Clean} Shifts);" + extra));
        workspace.OpenDocument(doc.Id);
        return (workspace, doc.Id);
    }

    internal record Sample(double Milliseconds, long AllocatedBytes, int Warnings, double CpuMilliseconds);

    static async Task<(Document before, TextChange change, SourceText old)> Prepare(
        (Workspace workspace, DocumentId id) target, int index)
    {
        var (workspace, id) = target;
        var before = workspace.CurrentSolution.GetDocument(id)!;
        var previous = Types[(index + Types.Length - 1) % Types.Length];
        var old = await before.GetTextAsync();
        var start = old.ToString().IndexOf(previous, StringComparison.Ordinal);
        var change = new TextChange(new TextSpan(start, previous.Length), Types[index]);
        return (before, change, old);
    }

    static Task<Compilation?> Apply(Workspace workspace, Document before, TextChange change, SourceText old)
    {
        if (!workspace.TryApplyChanges(before.WithText(old.WithChanges(change)).Project.Solution))
            throw new InvalidOperationException("Edit failed.");
        return workspace.CurrentSolution.GetProject(before.Project.Id)!.GetCompilationAsync();
    }

    static async Task<Sample> Edit((Workspace workspace, DocumentId id) target, int index,
        ImmutableArray<DiagnosticAnalyzer> analyzers, int parents)
    {
        var (workspace, id) = target;
        var (before, change, old) = await Prepare(target, index);
        var measure = before.Project.AnalyzerReferences.Count != 0;
        var cpu = Environment.CpuUsage.TotalTime;
        var bytes = GC.GetTotalAllocatedBytes(true);
        var clock = Stopwatch.StartNew();
        var compilation = (await Apply(workspace, before, change, old))!;
        var diagnostics = measure ? await compilation.WithAnalyzers(analyzers).GetAllDiagnosticsAsync()
                                  : compilation.GetDiagnostics();
        clock.Stop();
        var allocated = GC.GetTotalAllocatedBytes(true) - bytes;
        var elapsedCpu = Environment.CpuUsage.TotalTime - cpu;

        var count = await Verify(workspace, id, diagnostics, index, parents, measure && analyzers[0] is not DispatchProbe);
        return new Sample(clock.Elapsed.TotalMilliseconds, allocated, count, elapsedCpu.TotalMilliseconds);
    }

    static async Task<int> Verify(Workspace workspace, DocumentId id, ImmutableArray<Diagnostic> diagnostics,
        int index, int parents, bool measure, int localParents = 0, bool closedOnly = false)
    {
        var issues = diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        var team = await workspace.CurrentSolution.GetDocument(id)!.GetSyntaxTreeAsync();
        var expected = new Dictionary<string, string>();
        if (measure && Types[index] != Clean)
        {
            if (!closedOnly) expected.Add("Team", "Team.Shifts");
            for (int n = closedOnly ? localParents : 0; n < parents; n++) expected.Add($"Batch{n}", $"Batch{n}.Teams<T>.Shifts");
        }
        var project = workspace.CurrentSolution.GetProject(id.ProjectId)!;
        var closed = await project.Documents.Single(d => d.Name == "Batches.cs").GetSyntaxTreeAsync();
        foreach (var issue in issues)
        {
            var name = issue.Location.SourceTree?.GetText().ToString(issue.Location.SourceSpan) ?? "";
            var reason = index == 0 ? "array double[]" : "unverified type IReadOnlyList<double>";
            var position = issue.Location.GetLineSpan().StartLinePosition;
            if (!expected.Remove(name, out var path)) throw new InvalidOperationException(issue.ToString());
            int number = name == "Team" ? -1 : int.Parse(name[5..]);
            if (issue.Id != (index == 0 ? "IMM001" : "IMM002")
                || position.Character != 26
                || (number < localParents
                    ? issue.Location.SourceTree != team || position.Line != 4 + number
                    : issue.Location.SourceTree != closed || position.Line != 2 + number - localParents)
                || issue.Severity != DiagnosticSeverity.Warning ||
                !issue.GetMessage().EndsWith($" at {path} ({reason})", StringComparison.Ordinal))
                throw new InvalidOperationException(issue.ToString());
        }
        if (expected.Count != 0) throw new InvalidOperationException("Missing diagnostics for " + string.Join(", ", expected.Keys));
        return issues.Length;
    }
}
