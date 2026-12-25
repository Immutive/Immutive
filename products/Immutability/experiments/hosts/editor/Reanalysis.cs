using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

// Re-run full solution diagnostics after an in-memory edit. This measures the
// compiler and analyzer together, not the debounce time of an IDE.
internal static class Reanalysis
{
    const string Clean = "ImmutableArray<double>";
    static readonly string[] Types = ["double[]", "IReadOnlyList<double>", Clean];

    public static async Task Measure(Project template, ImmutableArray<DiagnosticAnalyzer> analyzers,
        int models, int rounds, bool controlOnly = false)
    {
        int parents = models / 20;
        var generated = (await template.GetSourceGeneratedDocumentsAsync()).Single();
        var marker = await generated.GetTextAsync();
        using var baseline = new AdhocWorkspace();
        using var measured = new AdhocWorkspace();
        var control = Open(baseline, template, marker, models, parents);
        var package = Open(measured, template, controlOnly ? marker : null, models, parents);
        var rows = new List<object>();
        for (int round = -2; round < rounds; round++)
        {
            bool controlFirst = round % 2 == 0;
            for (int i = 0; i < Types.Length; i++)
            {
                var first = await Edit(controlFirst ? control : package, i, analyzers, parents);
                var second = await Edit(controlFirst ? package : control, i, analyzers, parents);
                if (round >= 0)
                    rows.Add(new { round, type = Types[i], controlFirst,
                        control = controlFirst ? first : second, package = controlFirst ? second : first });
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new { models, parents, rows }));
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
                var analysis = compilation.WithAnalyzers(analyzers, new CompilationWithAnalyzersOptions(
                    new AnalyzerOptions([]), null, concurrentAnalysis: true, logAnalyzerExecutionTime: true, reportSuppressedDiagnostics: false));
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

    static (Workspace workspace, DocumentId id) Open(AdhocWorkspace workspace, Project template, SourceText? marker,
        int models, int parents)
    {
        var project = workspace.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(),
            "WorkingHours", "WorkingHours", LanguageNames.CSharp, compilationOptions: template.CompilationOptions,
            parseOptions: template.ParseOptions, metadataReferences: template.MetadataReferences,
            analyzerReferences: marker is null ? template.AnalyzerReferences : []));
        if (marker is not null)
            workspace.AddDocument(project.Id, "Immutive.ImmutableAttribute.g.cs", marker);
        var sources = Enumerable.Range(0, models - 1).Select(n => n < parents
            ? $"[Immutable] sealed record Batch{n}(ImmutableArray<Team> Teams);"
            : $"[Immutable] sealed record Booking{n}(int Id, double Value);");
        workspace.AddDocument(project.Id, "Batches.cs", SourceText.From(
            "using System.Collections.Immutable;\nusing Immutive.Immutability;\n" + string.Join("\n", sources)));
        var doc = workspace.AddDocument(project.Id, "Team.cs", SourceText.From(
            "using System.Collections.Generic;\nusing System.Collections.Immutable;\nusing Immutive.Immutability;\n" +
            $"[Immutable] sealed record Team({Clean} Shifts);"));
        workspace.OpenDocument(doc.Id);
        return (workspace, doc.Id);
    }

    internal record Sample(double Milliseconds, long AllocatedBytes, int Warnings);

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
        var bytes = GC.GetTotalAllocatedBytes(true);
        var clock = Stopwatch.StartNew();
        var compilation = (await Apply(workspace, before, change, old))!;
        var diagnostics = measure ? await compilation.WithAnalyzers(analyzers).GetAllDiagnosticsAsync()
                                  : compilation.GetDiagnostics();
        clock.Stop();
        var allocated = GC.GetTotalAllocatedBytes(true) - bytes;

        var count = await Verify(workspace, id, diagnostics, index, parents, measure);
        return new Sample(clock.Elapsed.TotalMilliseconds, allocated, count);
    }

    static async Task<int> Verify(Workspace workspace, DocumentId id, ImmutableArray<Diagnostic> diagnostics,
        int index, int parents, bool measure)
    {
        var issues = diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        var team = await workspace.CurrentSolution.GetDocument(id)!.GetSyntaxTreeAsync();
        var expected = new Dictionary<string, string>();
        if (measure && Types[index] != Clean)
        {
            expected.Add("Team", "Team.Shifts");
            for (int n = 0; n < parents; n++) expected.Add($"Batch{n}", $"Batch{n}.Teams<T>.Shifts");
        }
        foreach (var issue in issues)
        {
            var name = issue.Location.SourceTree?.GetText().ToString(issue.Location.SourceSpan) ?? "";
            var reason = index == 0 ? "array double[]" : "unverified type IReadOnlyList<double>";
            var position = issue.Location.GetLineSpan().StartLinePosition;
            if (!expected.Remove(name, out var path) || issue.Id != (index == 0 ? "IMM001" : "IMM002")
                || position.Character != 26
                || (name == "Team"
                    ? issue.Location.SourceTree != team || position.Line != 3
                    : issue.Location.SourceTree == team || position.Line != 2 + int.Parse(name[5..]))
                || issue.Severity != DiagnosticSeverity.Warning ||
                !issue.GetMessage().EndsWith($" at {path} ({reason})", StringComparison.Ordinal))
                throw new InvalidOperationException(issue.ToString());
        }
        if (expected.Count != 0) throw new InvalidOperationException("Missing diagnostics for " + string.Join(", ", expected.Keys));
        return issues.Length;
    }
}
