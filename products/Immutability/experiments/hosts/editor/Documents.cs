using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

internal static partial class Reanalysis
{
    const int LocalParents = 5;

    // Measure explicit host requests, not the scheduling policy of an IDE.
    // Check the two disjoint slices and the complete project on the same edit.
    internal static async Task Documents(Project template, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const int models = 1000, parents = 50;
        using var workspace = new AdhocWorkspace();
        var target = Open(workspace, template, null, models, parents, split: true);
        var project = workspace.CurrentSolution.GetProject(target.id.ProjectId)!;
        var closedId = project.Documents.Single(d => d.Name == "Batches.cs").Id;
        var rows = new List<object>();
        for (int round = -2; round < 20; ++round)
        for (int i = 0; i < Types.Length; ++i)
        {
            var (before, change, old) = await Prepare(target, i);
            var start = Stopwatch.GetTimestamp();
            var compilation = (await Apply(workspace, before, change, old))!;
            var current = workspace.CurrentSolution;
            var local = (await current.GetDocument(target.id)!.GetSyntaxTreeAsync())!;
            var closed = (await current.GetDocument(closedId)!.GetSyntaxTreeAsync())!;
            var editMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (!workspace.IsDocumentOpen(target.id) || workspace.IsDocumentOpen(closedId))
                throw new InvalidOperationException("The document state changed.");

            start = Stopwatch.GetTimestamp();
            var compiler = compilation.GetDiagnostics();
            var compilerMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (compiler.Any(d => d.Severity >= DiagnosticSeverity.Warning))
                throw new InvalidOperationException("Unexpected compiler diagnostic.");

            long bytes = GC.GetTotalAllocatedBytes(true);
            start = Stopwatch.GetTimestamp();
            var driver = LoggedAnalysis(compilation, analyzers);
            var edited = await driver.GetAnalyzerSemanticDiagnosticsAsync(
                compilation.GetSemanticModel(local), null, CancellationToken.None);
            var afterLocal = Stopwatch.GetTimestamp();
            var dependent = await driver.GetAnalyzerSemanticDiagnosticsAsync(
                compilation.GetSemanticModel(closed), null, CancellationToken.None);
            var afterClosed = Stopwatch.GetTimestamp();
            var all = await driver.GetAnalyzerDiagnosticsAsync();
            var end = Stopwatch.GetTimestamp();
            long allocated = GC.GetTotalAllocatedBytes(true) - bytes;
            var info = await driver.GetAnalyzerTelemetryInfoAsync(analyzers.Single(), CancellationToken.None);

            var localCount = await Verify(workspace, target.id, edited, i, LocalParents, true, LocalParents);
            var closedCount = await Verify(workspace, target.id, dependent, i, parents, true, LocalParents, closedOnly: true);
            var total = await Verify(workspace, target.id, all, i, parents, true, LocalParents);
            if (round >= 0) rows.Add(new
            {
                round, type = Types[i], localCount, closedCount, total, editMs, compilerMs,
                localMs = Stopwatch.GetElapsedTime(start, afterLocal).TotalMilliseconds,
                closedMs = Stopwatch.GetElapsedTime(afterLocal, afterClosed).TotalMilliseconds,
                fullMs = Stopwatch.GetElapsedTime(afterClosed, end).TotalMilliseconds,
                callbackMs = info.ExecutionTime.TotalMilliseconds, allocated
            });
        }
        Console.WriteLine(JsonSerializer.Serialize(new { models, parents, rows }));
    }
}
