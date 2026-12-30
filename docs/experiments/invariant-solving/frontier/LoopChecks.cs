#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BookingJob = (int Low, int High);
using RampJob = (int Low, int High, int Step);

public static class LoopChecks
{
    const int Max = 1_000_000_000;

    static bool Book(int prev, BookingJob job, int next) =>
        Booking.TryCreate(prev, job.Low, job.High, next, out _, out _);

    static bool Move(int prev, BookingJob job, int next) =>
        Stride.TryCreate(prev, job.Low, job.High, next, out _, out _);

    static bool Change(int prev, RampJob job, int next) =>
        Ramp.TryCreate(prev, job.Low, job.High, job.Step, next, out _, out _);

    static bool SkipOne(int prev, RampJob job, int next) =>
        Gapped.TryCreate(prev, job.Low, job.High, job.Step, next, out _, out _);

    static bool Matches(int[]? actual, int[]? expected) =>
        expected is null ? actual is null : actual is not null && actual.AsSpan().SequenceEqual(expected);

    static int[]? HandBooking(int previous, BookingJob[] jobs)
    {
        if (previous is < 0 or > Max) return null;
        var result = new int[jobs.Length];
        for (int i = 0; i < jobs.Length; i++)
        {
            var (lo, hi) = jobs[i];
            if (lo < 0 || lo > hi || hi > Max) return null;
            int next = Math.Max(previous + 1, lo);
            if (next is > 20 and < 35) next = 35;
            if (next > hi) return null;
            result[i] = previous = next;
        }
        return result;
    }

    // Compute reachable prefixes forward. The least predecessor compatible
    // with a chosen successor is monotone in the successor, so the backward
    // pass recovers the componentwise minimum, including the first choice.
    static int[]? HandRamp(int initial, RampJob[] jobs)
    {
        if (initial is < 0 or > Max) return null;
        var result = new int[jobs.Length];
        int low = initial, high = initial;
        for (int i = 0; i < jobs.Length; i++)
        {
            var (lo, hi, step) = jobs[i];
            if (lo < 0 || hi > Max || step < 0 || step > Max) return null;
            low = Math.Max(lo, low - step);
            high = Math.Min(hi, high + step);
            if (low > high) return null;
            result[i] = low;
        }
        for (int i = jobs.Length - 1; i > 0; i--)
            result[i - 1] = Math.Max(result[i - 1], result[i] - jobs[i].Step);
        return result;
    }

    static void Exhaustive<T>(string name, int size, T[] alphabet, Func<int, T, int, bool> accepts,
                              Func<int, T[], int[]?> generated, Func<int, T[], int[]?>? hand = null,
                              Func<int, T[], int[]?>? baseline = null)
    {
        // Cache every transition once via the actual factory. All outputs are
        // bounded by the jobs' High fields. Enumerate all triples in lexicographic order.
        int count = alphabet.Length;
        var valid = new bool[size, count, size];
        for (int p = 0; p < size; p++)
        for (int i = 0; i < count; i++)
        for (int q = 0; q < size; q++)
            valid[p, i, q] = accepts(p, alphabet[i], q);

        int total = 0, feasible = 0, multiple = 0;
        for (int start = 0; start < size; start++)
        for (int a = 0; a < count; a++)
        for (int b = 0; b < count; b++)
        for (int c = 0; c < count; c++)
        {
            var jobs = new[] { alphabet[a], alphabet[b], alphabet[c] };
            int solutions = 0;
            int[]? expected = null;
            for (int x = 0; x < size; x++)
            for (int y = 0; y < size; y++)
            for (int z = 0; z < size; z++)
                if (valid[start, a, x] && valid[x, b, y] && valid[y, c, z])
                {
                    expected ??= [x, y, z];
                    solutions++;
                }
            if (!Matches(generated(start, jobs), expected) ||
                (hand != null && !Matches(hand(start, jobs), expected)))
                throw new Exception($"{name} from {start}: {string.Join(", ", jobs)}");
            if (baseline != null && !Matches(baseline(start, jobs), expected))
                throw new Exception($"{name} baseline from {start}: {string.Join(", ", jobs)}");
            total++;
            if (solutions > 0) feasible++;
            if (solutions > 1) multiple++;
        }
        Console.WriteLine($"{name} length 3, all axes 0..{size - 1}: {valid.Length} factory calls, " +
                          $"{total * size * size * size} output triples, {feasible}/{total} feasible, {multiple} ambiguous" +
                          (baseline == null ? "" : ", baseline matched"));
    }

    static void Boundaries()
    {
        static void BookingCase(int start, BookingJob[] jobs, int[]? expected)
        {
            if (!Matches(Generated.BookingSequence(start, jobs), expected) ||
                !Matches(HandBooking(start, jobs), expected)) throw new Exception($"Booking boundary from {start}");
        }
        static void RampCase(int start, RampJob[] jobs, int[]? expected)
        {
            if (!Matches(Generated.RampSequence(start, jobs), expected) ||
                !Matches(HandRamp(start, jobs), expected)) throw new Exception($"Ramp boundary from {start}");
        }
        BookingCase(0, [], []);
        RampCase(Max, [], []);
        foreach (int bad in new[] { -1, Max + 1 })
        {
            BookingCase(bad, [], null);
            RampCase(bad, [], null);
            RampCase(1, [(0, 2, bad)], null);
        }
        BookingCase(19, [(0, 20), (21, 35), (0, 36)], [20, 35, 36]);
        BookingCase(20, [(21, 34)], null);
        BookingCase(Max - 1, [(0, Max)], [Max]);
        BookingCase(Max, [(0, Max)], null);
        BookingCase(0, [(-1, 1)], null);
        BookingCase(0, [(0, Max + 1)], null);
        RampCase(Max, [(0, Max, Max), (Max, Max, 0)], [Max, Max]);
        RampCase(Max, [(0, Max, Max), (Max, Max, Max)], [0, Max]);
        RampCase(0, [(-1, 1, 1)], null);
        RampCase(0, [(0, Max + 1, 1)], null);
    }

    static void Holes()
    {
        // The initial state can lie inside a hole even when no earlier row could have produced it.
        static void CheckInitial(RampJob job, int[]? expected)
        {
            int[]? first = null;
            for (int next = job.Low; next <= job.High; next++)
                if (SkipOne(1, job, next)) first ??= [next];
            if (!Matches(first, expected) || !Matches(Generated.GappedSequence(1, [job]), expected))
                throw new Exception($"Gapped from 1 with {job}");
        }
        CheckInitial((1, 1, 1), null);
        CheckInitial((0, 2, 0), null);
        CheckInitial((1, 2, 1), [2]);
        CheckInitial((0, 2, 1), [0]);
        if (!Matches(Generated.GappedSequence(1, []), [])) throw new Exception("Gapped empty sequence");

        // For Stride, the missing predecessor of 2 is itself a reachable output.
        if (!Stride.TryCreate(0, 2, 2, 2, out _, out _) || Stride.TryCreate(1, 2, 2, 2, out _, out _) ||
            !Stride.TryCreate(2, 2, 2, 2, out _, out _) || !Stride.TryCreate(1, 1, 1, 1, out _, out _))
            throw new Exception("Stride predecessor counterexample");
        Console.WriteLine("Gapped: initial 1 checked separately. Stride: 1 is reachable but cannot precede 2, unlike 0 and 2.");
    }

    static void VetoSummaries()
    {
        const int width = 12;
        var blocked = new int[width];
        var distinct = new HashSet<int>();
        for (int target = 0; target < 1 << width; target++)
        {
            // Every suffix has the same length. The dummy value lies outside the tested starts.
            for (int i = 0; i < width; i++)
                blocked[i] = (target & (1 << i)) == 0 ? i : width;

            int observed = 0;
            for (int start = 0; start < width; start++)
            {
                // Reset=0 forces the same value at every step. Check all rows even after a rejection.
                bool accepted = true;
                foreach (int veto in blocked)
                    accepted &= Veto.TryCreate(start, veto, 0, start, out _, out _);
                if (accepted) observed |= 1 << start;
            }
            if (observed != target || !distinct.Add(observed))
                throw new Exception($"Veto: expected mask {target}, observed {observed}");
        }
        Console.WriteLine($"Veto: {distinct.Count} length-{width} suffixes, {distinct.Count * width} start checks, " +
                          $"{distinct.Count} distinct acceptance sets. An exact start-independent suffix summary needs at least {width} bits.");
    }

    static void Bench<T>(string name, int start, T[] jobs, int[]? expected, Func<int, T, int, bool> accepts,
                         Func<int, T[], int[]?> hand, Func<int, T[], int[]?> generated,
                         Func<int, T[], int[]?>? baseline = null)
    {
        if (expected != null)
            for (int i = 0; i < jobs.Length; i++)
                if (!accepts(i == 0 ? start : expected[i - 1], jobs[i], expected[i]))
                    throw new Exception($"{name}: factory rejected step {i}");

        (double Ms, long Bytes) Measure(Func<int, T[], int[]?> solve)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long time = Stopwatch.GetTimestamp();
            var result = solve(start, jobs);
            double ms = Stopwatch.GetElapsedTime(time).TotalMilliseconds;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (!Matches(result, expected)) throw new Exception($"{name}: unexpected sequence from {solve.Method}");
            return (ms, bytes);
        }

        // Same inputs and delegate shape, two warmups, rotating execution order.
        var methods = new List<(string Label, Func<int, T[], int[]?> Solve)> { ("hand", hand) };
        if (baseline != null) methods.Add(("baseline", baseline));
        methods.Add(("generated", generated));
        var samples = methods.Select(_ => new (double Ms, long Bytes)[5]).ToArray();
        for (int round = -2; round < 5; round++)
        for (int slot = 0; slot < methods.Count; slot++)
        {
            int index = (round + 2 + slot) % methods.Count;
            var sample = Measure(methods[index].Solve);
            if (round >= 0) samples[index][round] = sample;
        }
        static string Medians((double Ms, long Bytes)[] runs) =>
            $"{runs.OrderBy(r => r.Ms).ElementAt(2).Ms:F3} ms, {runs.OrderBy(r => r.Bytes).ElementAt(2).Bytes} B";
        var results = methods.Select((method, i) => $"{method.Label} {Medians(samples[i])}");
        Console.WriteLine($"{name} n={jobs.Length}, all results matched, medians of 5: {string.Join(", ", results)}");
    }

    static void LongSequences()
    {
        const int n = 1_000_000;
        var bookings = new BookingJob[n];
        var expected = new int[n];
        for (int i = 0; i < n; i++)
        {
            bookings[i] = (i, i + 15);
            expected[i] = i < 20 ? i + 1 : i + 15;
        }
        Bench("Booking success", 0, bookings, expected, Book, HandBooking, Generated.BookingSequence);
        bookings[^1] = (n - 1, n + 13); // One below the earliest possible last booking.
        Bench("Booking failure", 0, bookings, null, Book, HandBooking, Generated.BookingSequence);

        var ramp = new RampJob[n];
        Array.Fill(ramp, (0, 2, 0));
        ramp[0] = (0, 2, 1);
        foreach (int end in new[] { 0, 2 })
        {
            ramp[^1] = (end, end, 0);
            Array.Fill(expected, end);
            Bench($"Ramp end={end} forces first={end}", 1, ramp, expected, Change,
                  HandRamp, Generated.RampSequence, Baseline.RampSequence);
        }
        Bench("Ramp failure", 0, ramp, null, Change, HandRamp, Generated.RampSequence, Baseline.RampSequence);
    }

    public static void Run()
    {
        var booking = Enumerable.Range(0, 5).ToArray();
        var ramp = Enumerable.Range(0, 3).ToArray();
        var windows = (from l in booking from h in booking select (l, h)).ToArray();
        var jobs = (from l in ramp from h in ramp from s in ramp select (l, h, s)).ToArray();
        Exhaustive("Booking", booking.Length, windows, Book, Generated.BookingSequence, HandBooking);
        Exhaustive("Stride", booking.Length, windows, Move, Generated.StrideSequence, baseline: Baseline.StrideSequence);
        Exhaustive("Ramp", ramp.Length, jobs, Change, Generated.RampSequence, HandRamp, Baseline.RampSequence);
        Exhaustive("Gapped", ramp.Length, jobs, SkipOne, Generated.GappedSequence, baseline: Baseline.GappedSequence);
        Boundaries();
        Holes();
        VetoSummaries();
        LongSequences();
    }
}
