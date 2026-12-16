using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using Immutive.ValueCollections.Benchmarks;

if (args is ["--competition-smoke"])
{
    CompetitiveDictionaryChecks.Run();
    CompetitiveSequenceSetChecks.Run();
    ArrayEqualityPathChecks.Run();
    OwnershipChecks.Run();
    new AnalysisWorkload(128, 16).Verify();
    Console.WriteLine("Competitive workload contracts passed.");
    return 0;
}
if (args is ["--ownership-allocation"])
{
    OwnershipAllocationProbe.Run();
    return 0;
}
if (args.Length > 0 && args[0] == "--competition-retained")
{
    CompetitiveRetainedMemory.Run(args);
    return 0;
}

if (args.Length > 0 && args[0] == "--analysis-retained")
{
    AnalysisRetention.Run(args);
    return 0;
}

if (args.Length == 0)
{
    Console.Error.WriteLine("Choose a workload with --filter, or list methods with --list flat. See benchmarks/README.md.");
    return 2;
}

// BDN disables directory targets in its generated runner project. Restore that
// import so the repository's SHA-256 Source Link mapping also covers the runner.
// Referenced product projects already import these targets by default.
var config = DefaultConfig.Instance.AddJob(Job.Default
    .WithMsBuildArguments("/p:ImportDirectoryBuildTargets=true")
    .AsMutator());
var summaries = BenchmarkSwitcher.FromAssembly(typeof(DictionaryConstructionBenchmarks).Assembly).Run(args, config).ToArray();
if (args.Any(arg => arg is "--list" or "--help" or "-h" || arg.StartsWith("--list=", StringComparison.Ordinal)))
    return 0;

// A failed child build/execution can still produce a BenchmarkDotNet summary.
return summaries.Length == 0 || summaries.Any(summary =>
    summary.HasCriticalValidationErrors || summary.Reports.Length == 0 ||
    summary.Reports.Any(report => !report.Success || report.ResultStatistics is null)) ? 1 : 0;
