using System.Diagnostics;
using System.Runtime.CompilerServices;
using RetryMemory;

internal static class Measure
{
    public static void Search<T>(TextWriter file, string job, Goal<T> goal, Result<T> expected) where T : struct
    {
        var cost = Sample(() => Synthesis.Find(goal, Boundary.Atomic, 2), result =>
        {
            if (result.Status != Status.Found || result.Checked != expected.Checked || result.Excluded != expected.Excluded)
                throw new InvalidOperationException($"Inconsistent search for {job}");
        });
        file.WriteLine(FormattableString.Invariant(
            $"Find,{job},Atomic,{expected.Checked},{expected.Excluded},1,{cost.Us:F1},{cost.Bytes},"));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Decision Decide(Receiver<Retry.Print> machine, bool query, ref byte memory)
    {
        var row = machine.Decide(memory, query ? Input.Query : Input.Delivery);
        memory = row.Next;
        return row.Decision;
    }

    public static void Decisions(TextWriter file, Receiver<Retry.Print> machine)
    {
        const int jobs = 100_000;
        int Run()
        {
            int score = 0;
            for (int i = 0; i < jobs; i++)
            {
                byte memory = 0;
                var first = Decide(machine, false, ref memory);
                var answer = Decide(machine, true, ref memory);
                var late = Decide(machine, false, ref memory);
                if (first == Decision.Apply) score++;
                if (answer == Decision.Confirm) score++;
                if (late == Decision.Apply) score++;
            }
            return score;
        }
        var cost = Sample(Run, score =>
        {
            if (score != jobs * 2) throw new InvalidOperationException("Unexpected checksum");
        });
        file.WriteLine(FormattableString.Invariant(
            $"Decide,Print,Atomic,,,{jobs},{cost.Us:F1},{cost.Bytes},{jobs * 2}"));
    }

    private static (double Us, long Bytes) Sample<T>(Func<T> run, Action<T> verify)
    {
        for (int i = 0; i < 2; i++) verify(run());
        const int samples = 11;
        double[] us = new double[samples];
        long[] bytes = new long[samples];
        for (int i = 0; i < samples; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            T result = run();
            us[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            bytes[i] = GC.GetAllocatedBytesForCurrentThread() - before;
            verify(result);
        }
        Array.Sort(us);
        Array.Sort(bytes);
        return (us[samples / 2], bytes[samples / 2]);
    }
}
