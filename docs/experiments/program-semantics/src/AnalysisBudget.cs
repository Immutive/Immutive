using System.Diagnostics;

namespace Immutive.SemanticsAnalysis;

// Structural lookups and linking share the logical and elapsed-time limits
// of the precise domains, without constructing a decision diagram.
internal class AnalysisBudget(AnalysisOptions options, CancellationToken token, Action<int>? sharedBudget = null)
{
    private readonly long started = Stopwatch.GetTimestamp();

    internal long Work { get; private set; }

    internal void Charge(int cost = 1)
    {
        sharedBudget?.Invoke(cost);
        token.ThrowIfCancellationRequested();
        if ((Work += cost) > options.WorkLimit) throw new Unsupported("Work limit");
        if (options.TimeLimit is { } limit && Stopwatch.GetElapsedTime(started) >= limit)
            throw new Unsupported("Time limit");
    }
}
