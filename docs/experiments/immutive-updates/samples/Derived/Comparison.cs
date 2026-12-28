using System.Diagnostics;

namespace Demo.Structural;

// Only the accessors differ between Derived and Hand. Both discover changes
// from the same pair of immutable versions, without a supplied edit location.
internal static class Comparison
{
    internal readonly struct Hand : IShape<Plan, Team, Job>
    {
        public static Shared<Team> Teams(Plan p) => p.Teams;
        public static Shared<Job> Rows(Team t) => t.Jobs;
        public static int Bound(Plan p) => p.Close;
        public static int Limit(Team t) => t.Limit;
        public static int Weight(Job j) => j.Workers;
        public static int End(Job j) => j.End;
    }

    private static readonly string[] Modes = ["Linq", "Derived", "Hand"];
    private static readonly int[][] Orders =
        [[0, 1, 2], [1, 2, 0], [2, 0, 1], [0, 2, 1], [2, 1, 0], [1, 0, 2]];

    private static Plan Create(int workers) => new(60, Shared<Team>.Create(128, t =>
        new Team(t + 1, 99, Shared<Job>.Create(96, j => t == 0 && j == 64
            ? new Job(j + 1, workers, 50, 0) : new Job(j + 1, 1, 10, 0)))));

    private static Plan Replace(Plan plan, Job job)
    {
        var t = plan.Teams[0];
        return plan with { Teams = plan.Teams.SetItem(0, t with { Jobs = t.Jobs.SetItem(64, job) }) };
    }

    private static bool Linq(Plan p) => Rules.Capacity(p) & Rules.Closing(p);

    internal static void CompareAccessors()
    {
        var names = typeof(IShape<Plan, Team, Job>).GetMethods().Select(m => m.Name).ToArray();
        static byte[] IL(Type type, string name) => type.GetMethod(name)!.GetMethodBody()!.GetILAsByteArray()!;
        int equal = names.Count(name => IL(typeof(Rules.Shape), name).SequenceEqual(IL(typeof(Hand), name)));
        Console.WriteLine($"Generated accessors with the same IL as handwritten: {equal}/{names.Length}");
    }

    public static void Run()
    {
        var plan = Create(1);
        var job = plan.Teams[0].Jobs[64];
        var derived = Rules.Capture(plan);
        var hand = new ValidationTree<Plan, Team, Job, Hand>(plan);
        Console.WriteLine("scenario,mode,ns,allocated_B");
        Measure("capture", true, 120, 60, () => Linq(plan), () => Rules.Capture(plan).Valid,
            () => new ValidationTree<Plan, Team, Job, Hand>(plan).Valid);

        // All one-step comparisons start at the original snapshot. The plans
        // passed to both Update methods and LINQ are built outside the timer.
        void Step(string name, Plan next, bool valid = true, int repeats = 2048) =>
            Measure(name, valid, 160, repeats, () => Linq(next), () => derived.Update(next).Valid,
                () => hand.Update(next).Valid);
        Step("parent", plan with { Close = 40 }, valid: false, repeats: 8192);
        Step("memo", Replace(plan, job with { Memo = 1 }));
        Step("workers", Replace(plan, job with { Workers = 2 }));
        Step("end", Replace(plan, job with { End = 40 }));
        Step("same_value", Replace(plan, job));
        Step("rebuild", Create(2), repeats: 96); // Same values as workers, no shared nodes.

        // Report the entire chain, starting with a cold capture. The first
        // team needs 95 + (1 + i % 5) workers, exceeding 99 at i = 4, 9, 14.
        var versions = new Plan[16];
        versions[0] = plan;
        for (int i = 1; i < versions.Length; ++i)
            versions[i] = Replace(versions[i - 1], job with { Workers = 1 + i % 5 });
        Measure("versions16", true, 10, 48, () =>
        {
            for (int i = 0; i < versions.Length; ++i)
                if (Linq(versions[i]) != (i % 5 != 4)) return false;
            return true;
        }, () =>
        {
            var current = Rules.Capture(versions[0]);
            if (!current.Valid) return false;
            for (int i = 1; i < versions.Length; ++i)
            {
                current = current.Update(versions[i]);
                if (current.Valid != (i % 5 != 4)) return false;
            }
            return true;
        }, () =>
        {
            var current = new ValidationTree<Plan, Team, Job, Hand>(versions[0]);
            if (!current.Valid) return false;
            for (int i = 1; i < versions.Length; ++i)
            {
                current = current.Update(versions[i]);
                if (current.Valid != (i % 5 != 4)) return false;
            }
            return true;
        });
    }

    // Repeat the short paths more often for timer resolution. Normalize each
    // sample per call, after warming every mode, then use all six permutations.
    private static void Measure(string name, bool expected, int scans, int trees, params Func<bool>[] run)
    {
        var ns = Modes.Select(_ => new double[Orders.Length]).ToArray();
        var bytes = Modes.Select(_ => new double[Orders.Length]).ToArray();
        for (int round = -1; round < Orders.Length; ++round)
        foreach (int mode in Orders[Math.Max(0, round)])
        {
            int n = mode == 0 ? scans : trees;
            var validate = run[mode];
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; ++i)
                if (validate() != expected) throw new InvalidOperationException($"{name}/{Modes[mode]}");
            if (round < 0) continue;
            ns[mode][round] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
            bytes[mode][round] = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)n;
        }

        static double Median(double[] samples)
        {
            Array.Sort(samples);
            return (samples[(samples.Length - 1) / 2] + samples[samples.Length / 2]) / 2;
        }
        for (int i = 0; i < Modes.Length; ++i)
            Console.WriteLine(FormattableString.Invariant($"{name},{Modes[i]},{Median(ns[i]):F1},{Median(bytes[i]):F1}"));
    }
}
