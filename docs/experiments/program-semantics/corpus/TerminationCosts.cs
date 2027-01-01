using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.TerminationKind;

internal sealed class TerminationCosts
{
    private readonly List<(byte[] Bytes, List<string> Methods)> images = [];
    internal void Add(byte[] bytes, List<string> methods) => images.Add((bytes, methods));

    private sealed record Batch(AnalysisSession[] Sessions, TerminationSummary[] Results);

    private Batch Run(int limit, Batch? previous)
    {
        var options = new AnalysisOptions(limit);
        var sessions = new AnalysisSession[images.Count];
        var results = new List<TerminationSummary>();
        for (int i = 0; i < images.Count; i++)
        {
            var (image, methods) = images[i];
            var session = sessions[i] = previous == null ? new(implementation: image, options: options)
                : previous.Sessions[i].Update(implementation: image, options: options);
            foreach (string method in methods) results.Add(session.AnalyzeTermination(method));
        }
        return new(sessions, results.ToArray());
    }

    internal void Measure()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (images.Count != 7 || images.Sum(x => x.Methods.Count) != 32)
            throw new InvalidOperationException("Review int(int) candidates");
        int[] budgets = [2_000, 50_000];
        var reference = budgets.Select(limit => Run(limit, null)).ToArray();
        var full = reference[1].Results;
        if (full.Count(s => s.Complete) != 8) throw new InvalidOperationException("Review termination coverage");
        foreach (var result in full.Where(s => s.Complete))
        {
            bool loop = result.Method.EndsWith(".CalculateSegmentShift(int)", StringComparison.Ordinal);
            ulong diverge = loop ? 1UL << 31 : 0;
            if (result.Count(Overflow) != 0 || result.Count(Diverge) != diverge ||
                result.Count(Return) != (1UL << 32) - diverge || result.BackwardJumpBound != (loop ? 30 : 0))
                throw new InvalidOperationException("Review " + result.Method);
        }
        foreach (var result in reference[0].Results)
            if (result.Complete && !full.Any(s => s.Complete && result.Dependencies.SequenceEqual(s.Dependencies)))
                throw new InvalidOperationException("Inconsistent budgets");

        Console.WriteLine("round\tlimit\tmode\tms\tprocess_alloc_B\tmanaged_delta_B\tcomplete\treused");
        for (int i = 0; i < budgets.Length; i++) Sample(0, budgets[i], true, reference[i]);
        for (int round = 1; round <= 12; round++)
        for (int offset = 0; offset < 4; offset++)
        {
            int mode = (round + offset) % 4;
            Sample(round, budgets[mode / 2], mode % 2 != 0, reference[mode / 2]);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Sample(int round, int limit, bool reuse, Batch baseline)
    {
        long before = GC.GetTotalMemory(true);
        long startBytes = GC.GetTotalAllocatedBytes(true);
        long start = Stopwatch.GetTimestamp();
        var batch = Run(limit, reuse ? baseline : null);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long allocated = GC.GetTotalAllocatedBytes(true) - startBytes;
        long retained = GC.GetTotalMemory(true) - before;
        int complete = batch.Results.Count(r => r.Complete);
        int reused = batch.Sessions.Sum(s => s.Reused);
        if (reused != (reuse ? complete : 0)) throw new InvalidOperationException("Review reuse");
        for (int i = 0; i < batch.Results.Length; i++)
        {
            var a = batch.Results[i];
            var b = baseline.Results[i];
            if (a.Method != b.Method || a.Reason != b.Reason || a.BackwardJumpBound != b.BackwardJumpBound ||
                !a.Dependencies.SequenceEqual(b.Dependencies)) throw new InvalidOperationException(a.Method);
            if (!a.Complete) continue;
            foreach (var kind in Enum.GetValues<TerminationKind>())
            {
                var x = a.Condition(kind);
                var y = b.Condition(kind);
                if (x.Root != y.Root || x.Count != y.Count || !x.Nodes.SequenceEqual(y.Nodes))
                    throw new InvalidOperationException("Classification changed");
            }
        }
        if (round > 0)
            Console.WriteLine($"{round}\t{limit}\t{(reuse ? "Same" : "Fresh")}\t{elapsed:F3}\t{allocated}\t{retained}\t{complete}\t{reused}");
        GC.KeepAlive(batch);
    }
}
