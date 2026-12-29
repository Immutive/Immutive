using System.Diagnostics;

// Cost for an accepted, correct candidate. The reference and suites are
// prepared once. Measure binding from source separately from the hot paths.
internal static partial class Program
{
    static int sink;

    static void Measure()
    {
        Console.WriteLine("example,method,batch,iterations,ns,bytes");
        foreach (var name in Names)
        {
            string source = File.ReadAllText($"Reference/{name}.cs");
            Machine candidate = Purity.Bind(source);
            Machine original = Reference(name);
            int n = Bounds.Derive(original).Width, h = 2*n-1;
            var manual = Manual(name, original);
            var free = Test.Read(name, "free", original, 0);
            var capped = Test.Read(name, "capped", original, h);
            var all = All(original, h);
            bool Bound() => Bounds.Derive(candidate).Width <= n;
            bool Pass(Test[] tests) => Test.Mismatch(candidate, tests) == null;
            (string Label, Func<bool> Action)[] jobs = [
                ("manual", () => Pass(manual)),
                ("assumed", () => Pass(free)),
                ("capped", () => Pass(capped)),
                ("all", () => Pass(all)),
                ("bound", Bound),
                ("bound+free", () => Bound() && Pass(free)),
                ("bound+all", () => Bound() && Pass(all)),
                ("direct", () => Difference(original, candidate, paths: false) == null)
            ];
            int[] sizes = new int[jobs.Length];
            for (int j = 0; j < jobs.Length; j++)
            {
                Batch(jobs[j].Action, 256);
                int count = 256;
                while (Batch(jobs[j].Action, count).Ns < 12_000_000 && count < (1 << 20)) count *= 2;
                sizes[j] = count;
            }

            for (int round = 0; round < 7; round++)
            {
                for (int i = 0; i < jobs.Length; i++)
                {
                    int j = (i + round) % jobs.Length;
                    Print(jobs[j].Label, round, sizes[j], jobs[j].Action);
                }
                Print("bind", round, 1, () => Purity.Bind(source).Bits == candidate.Bits);
            }

            void Print(string method, int round, int size, Func<bool> action)
            {
                var (ns, bytes) = Batch(action, size);
                Console.WriteLine(FormattableString.Invariant(
                    $"{name},{method},{round},{size},{ns / size:F3},{(double)bytes / size:F2}"));
            }
        }
    }

    static (double Ns, long Bytes) Batch(Func<bool> action, int count)
    {
        int successes = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++)
            if (action()) successes++;
        long ticks = Stopwatch.GetTimestamp() - start;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Volatile.Write(ref sink, successes);
        if (successes != count) throw new Exception("Failed trial");
        return (ticks * 1e9 / Stopwatch.Frequency, allocated);
    }
}
