namespace Immutive.Optimize;

/// <summary>Successful aggregate evaluations on the current thread in explain mode.</summary>
/// <param name="Scans">New snapshots evaluated without a reusable answer.</param>
/// <param name="Hits">Answers reused on the very same snapshot.</param>
/// <param name="Updates">Answers derived from one verified edit.</param>
/// <param name="Bypasses">Calls delegated to LINQ without caching.</param>
public readonly record struct OptimizationCounts(long Scans, long Hits, long Updates, long Bypasses);

/// <summary>Diagnostics for calls compiled with ImmutiveOptimize=explain.</summary>
public static class Optimization
{
    [ThreadStatic] private static OptimizationCounts counts;

    /// <summary>Cumulative counts for this thread. Subtract snapshots to measure an operation.</summary>
    public static OptimizationCounts Current => counts;

    internal static void Scan() => counts = counts with { Scans = counts.Scans + 1 };
    internal static void Hit() => counts = counts with { Hits = counts.Hits + 1 };
    internal static void Update() => counts = counts with { Updates = counts.Updates + 1 };
    internal static void Bypass() => counts = counts with { Bypasses = counts.Bypasses + 1 };
}
