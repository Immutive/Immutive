using System.Diagnostics;
using System.Globalization;
using Immutive.SemanticsAnalysis;

// Measure the same, already-read image bytes. Include snapshot construction,
// identity validation and both queries. Exclude file IO, forced GC and comparisons.
internal sealed class Reanalysis
{
    private readonly List<(byte[] Image, List<string> Keys)> inputs = [];
    private sealed record Batch(AnalysisSession[] Sessions, (Summary Paths, AffineSummary Formula)[] Answers);
    private enum Mode { Fresh, Update, Same }

    internal void Add(byte[] image, List<string> keys) => inputs.Add((image, keys));

    private Batch Run(Mode mode, Batch? previous = null)
    {
        var sessions = new AnalysisSession[inputs.Count];
        var answers = new List<(Summary, AffineSummary)>();
        for (int i = 0; i < inputs.Count; i++)
        {
            var (image, keys) = inputs[i];
            var session = sessions[i] = mode switch
            {
                Mode.Fresh => new AnalysisSession(implementation: image),
                Mode.Update => previous!.Sessions[i].Update(implementation: image),
                Mode.Same => previous!.Sessions[i],
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };
            foreach (string key in keys) answers.Add((session.Analyze(key), session.AnalyzeAffine(key)));
        }
        return new(sessions, [.. answers]);
    }

    private static void Compare(Batch reference, Batch trial)
    {
        if (trial.Answers.Length != reference.Answers.Length) throw new InvalidOperationException("Missing answer");
        foreach (var ((p, f), (q, g)) in trial.Answers.Zip(reference.Answers))
        {
            if (p.Method != q.Method || p.Reason != q.Reason ||
                !p.Dependencies.ToHashSet().SetEquals(q.Dependencies) ||
                p.Complete && p.Compare(q, Observe.All).Verdict != Verdict.Proved ||
                f.Method != g.Method || f.Reason != g.Reason ||
                !f.Dependencies.ToHashSet().SetEquals(g.Dependencies) ||
                f.Complete && f.Compare(g).Verdict != Verdict.Proved)
                throw new InvalidOperationException("Full analysis mismatch at " + p.Method);
        }
    }

    internal void Measure()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var baseline = Run(Mode.Fresh);
        if (inputs.Count != 7 || baseline.Answers.Length != 48 ||
            baseline.Answers.Count(x => x.Paths.Complete) != 3 ||
            baseline.Answers.Count(x => x.Formula.Complete) != 3)
            throw new InvalidOperationException("Review SDK fixtures and coverage");
        Compare(baseline, Run(Mode.Update, baseline));
        Compare(baseline, Run(Mode.Same, baseline));
        Console.WriteLine($"# IL bytes {inputs.Sum(x => x.Image.Length)}, {baseline.Answers.Length} selectors");
        Console.WriteLine("round\tmode\tms\tprocess_alloc_B\tmanaged_delta_B\thits");
        Mode[] order = [Mode.Fresh, Mode.Update, Mode.Same];
        for (int round = 0; round < 12; round++)
        for (int position = 0; position < order.Length; position++)
        {
            // Rotate the first mode, alternating forward and reverse orders.
            var mode = order[(round + (round % 2 == 0 ? position : -position) + 3) % 3];
            int previousHits = mode == Mode.Same ? baseline.Sessions.Sum(x => x.Reused) : 0;
            long before = GC.GetTotalMemory(true);
            long allocated = GC.GetTotalAllocatedBytes(true);
            long start = Stopwatch.GetTimestamp();
            var result = Run(mode, baseline);
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long allocation = GC.GetTotalAllocatedBytes(true) - allocated;
            long retained = GC.GetTotalMemory(true) - before;
            Compare(baseline, result);
            int hits = result.Sessions.Sum(x => x.Reused) - previousHits;
            Console.WriteLine($"{round + 1}\t{mode}\t{elapsed:F3}\t{allocation}\t{retained}\t{hits}");
            GC.KeepAlive(result);
        }
    }
}
