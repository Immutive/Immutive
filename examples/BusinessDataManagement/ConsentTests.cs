using System.Diagnostics;

namespace BusinessDataManagement;

internal static class ConsentTests
{
    // Independent oracle for valid inputs, using subtraction instead of either factory.
    private static Choice Hand(int stock, int reserved, int requested, bool canOmit, int minimum)
    {
        int free = stock - reserved;
        if (free >= requested) return new Resolve(requested);
        Choice fallback = new Resolve(null);
        if (canOmit) fallback = new Ask(Permission.Omit, new Resolve(0), fallback);
        return free >= minimum ? new Ask(Permission.Reduce, new Resolve(free), fallback) : fallback;
    }

    internal static void Run()
    {
        // The third fact selects which of the first two matters. Asking it first
        // requires two answers on every path. Asking either data bit can take three.
        static string Plan(bool[] values) => QuestionTree.Build<bool, string>(values, x => x ? "T" : "F",
            (bit, yes, no) => $"{bit}({yes},{no})");
        var mux = Plan([false, true, false, true, false, false, true, true]);
        if (mux != "2(1(T,F),0(T,F))") throw new InvalidOperationException(mux);
        // For C || (A && B) the worst depth is three regardless of the first
        // question. Choosing C first costs 14 questions over all eight vectors.
        var gate = Plan([false, false, false, true, true, true, true, true]);
        if (gate != "2(T,0(1(T,F),F))") throw new InvalidOperationException(gate);

        int[] counts = new int[3];
        int[] requests = [1, 2, 3, 4, 5, 6, 7, 8, 9, 100, 101, 10_000];
        foreach (int stock in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 40, 100 })
        foreach (int reserved in Enumerable.Range(0, stock + 1))
        foreach (int requested in requests)
        foreach (bool canOmit in new[] { false, true })
        foreach (int minimum in new[] { 1, 3 })
        {
            Choice tree = minimum == 1 ? Consent.Decide(stock, reserved, requested, canOmit)
                : Consent.Decide(stock, reserved, requested, canOmit, minimum);
            if (tree != Hand(stock, reserved, requested, canOmit, minimum))
                throw new InvalidOperationException($"Consent {stock}/{reserved}/{requested}/{canOmit}/{minimum}");
            for (int answers = 0; answers < 4; answers++)
            {
                int depth = 0;
                Choice node = tree;
                while (node is Ask q)
                {
                    depth++;
                    node = (answers & (1 << (int)q.Permission)) != 0 ? q.Yes : q.No;
                }
                counts[depth]++;
            }
        }
        foreach (var (stock, held, request) in new[] { (-1, 0, 1), (101, 0, 1), (2, -1, 1),
                     (2, 3, 1), (2, 0, 0), (2, 0, 10_001), (2, 0, int.MaxValue) })
            if (Consent.Decide(stock, held, request, true) != new Resolve(null))
                throw new InvalidOperationException("Invalid data must never offer omission");

        if (Consent.Decide(3, 1, 5, true) is not Ask(Permission.Reduce, Resolve(2), Ask(Permission.Omit, _, _))
            || Consent.Decide(3, 1, 5, true, 3) is not Ask(Permission.Omit, Resolve(0), Resolve(null)))
            throw new InvalidOperationException("Minimum lot must remove the reduction question");
        int paths = counts.Sum();
        Console.WriteLine($"Consent: {paths / 4} trees matched hand oracle, {paths} answer combinations. " +
            $"0/1/2 questions = {counts[0]}/{counts[1]}/{counts[2]}, total {counts[1] + 2 * counts[2]} vs {2 * paths} always asking both.");
        Console.WriteLine("Available 2 of 5: ask reduce, then omit only if refused. Minimum lot 3: ask omit only.");
        Measure();
    }

    private static void Measure()
    {
        const int n = 2000;
        static (double Ms, long Bytes) Sample(Func<int, int, int, bool, Choice> make)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            int checksum = 0;
            for (int i = 0; i < n; i++)
                if (make(40, i % 41, 20, (i & 1) == 0) is Ask) checksum++;
            var time = Stopwatch.GetElapsedTime(start);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (checksum == 0) throw new InvalidOperationException("Missing questions");
            return (time.TotalMilliseconds, bytes);
        }

        var hand = new (double Ms, long Bytes)[5];
        var built = new (double Ms, long Bytes)[5];
        for (int round = -2; round < 5; round++)
        {
            var a = Sample((s, r, q, omit) => Hand(s, r, q, omit, 1));
            var b = Sample(Consent.Decide);
            if (round >= 0) (hand[round], built[round]) = (a, b);
        }
        static string Median((double Ms, long Bytes)[] runs) =>
            $"{runs.OrderBy(x => x.Ms).ElementAt(2).Ms:F2} ms / {runs.OrderBy(x => x.Bytes).ElementAt(2).Bytes} B";
        Console.WriteLine($"Consent construction, {n} trees, median of 5: hand {Median(hand)}, generated {Median(built)}");
    }
}
