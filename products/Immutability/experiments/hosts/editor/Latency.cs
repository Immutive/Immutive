using System.Collections.Immutable;
using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

// Isolate the request path with the same package, edit sequence and independent workspaces.
// The serial settings are local to this experiment. Do not change the P4 acceptance workload.
internal static partial class Reanalysis
{
    internal static async Task Latency(Project template, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const int models = 1000, parents = 50;
        var marker = await (await template.GetSourceGeneratedDocumentsAsync()).Single().GetTextAsync();
        var dispatch = new DispatchProbe(analyzers.Single());
        string[] names = ["control", "twin", "generator", "dispatch", "all", "serial", "split", "single"];
        var hosts = names.Select(_ => new AdhocWorkspace()).ToArray();
        try
        {
            var targets = names.Select((name, i) => Open(hosts[i],
                name == "single" ? template.WithCompilationOptions(template.CompilationOptions!.WithConcurrentBuild(false)) : template,
                name is "control" or "twin" ? marker : null, models, parents)).ToArray();
            Console.WriteLine($"Processors {Environment.ProcessorCount}");
            Console.WriteLine("round,edit,mode,applyMs,compilerMs,requestMs,totalMs,bytes,count");
            for (int round = -2; round < 20; round++)
            for (int edit = 0; edit < Types.Length; edit++)
            {
                // Alternate forward/reverse orders and rotate the starting arm.
                int offset = ((round + 2) / 2 + edit * 3) % names.Length;
                for (int step = 0; step < names.Length; step++)
                {
                    int arm = (offset + (round % 2 == 0 ? step : names.Length - 1 - step)) % names.Length;
                    var name = names[arm];
                    var (workspace, id) = targets[arm];
                    var (before, change, old) = await Prepare(targets[arm], edit);
                    var bytes = GC.GetTotalAllocatedBytes(true);
                    var start = Stopwatch.GetTimestamp();
                    var compilation = (await Apply(workspace, before, change, old))!;
                    var applied = Stopwatch.GetTimestamp();
                    bool compilerFirst = name is "control" or "twin" or "generator" or "split";
                    var diagnostics = compilerFirst ? compilation.GetDiagnostics() : ImmutableArray<Diagnostic>.Empty;
                    var compiled = Stopwatch.GetTimestamp();
                    if (name == "split")
                        diagnostics = diagnostics.AddRange(await compilation.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync());
                    else if (!compilerFirst)
                    {
                        var analysis = name switch
                        {
                            "dispatch" => compilation.WithAnalyzers([dispatch]),
                            "serial" => compilation.WithAnalyzers(analyzers, new CompilationWithAnalyzersOptions(
                                new AnalyzerOptions([]), null, concurrentAnalysis: false, logAnalyzerExecutionTime: false,
                                reportSuppressedDiagnostics: false)),
                            _ => compilation.WithAnalyzers(analyzers)
                        };
                        diagnostics = await analysis.GetAllDiagnosticsAsync();
                    }
                    var end = Stopwatch.GetTimestamp();
                    bytes = GC.GetTotalAllocatedBytes(true) - bytes;
                    if (name == "dispatch" && dispatch.TakeCount() != models)
                        throw new InvalidOperationException("Incomplete dispatch.");
                    int count = await Verify(workspace, id, diagnostics, edit, parents,
                        name is "all" or "serial" or "split" or "single");
                    if (round >= 0)
                        Console.WriteLine(FormattableString.Invariant($"LAT,{round},{edit},{name},{Ms(start,applied):F4},{Ms(applied,compiled):F4},{Ms(compiled,end):F4},{Ms(start,end):F4},{bytes},{count}"));
                }
            }
        }
        finally
        {
            foreach (var workspace in hosts) workspace.Dispose();
        }
        static double Ms(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;
    }
}
