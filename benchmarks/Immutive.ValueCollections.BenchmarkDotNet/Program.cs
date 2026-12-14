using BenchmarkDotNet.Running;
using Immutive.ValueCollections.Benchmarks;

if (args.Length == 0)
{
    Console.Error.WriteLine("Choose a workload with --filter, or list methods with --list flat. See benchmarks/README.md.");
    return 2;
}

var summaries = BenchmarkSwitcher.FromAssembly(typeof(DictionaryConstructionBenchmarks).Assembly).Run(args).ToArray();
if (args.Any(arg => arg is "--list" or "--help" or "-h" || arg.StartsWith("--list=", StringComparison.Ordinal)))
    return 0;

// A failed child build/execution can still produce a BenchmarkDotNet summary.
return summaries.Length == 0 || summaries.Any(summary =>
    summary.HasCriticalValidationErrors || summary.Reports.Length == 0 ||
    summary.Reports.Any(report => !report.Success || report.ResultStatistics is null)) ? 1 : 0;
