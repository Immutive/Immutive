using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Demo.Structural;

// Compact and Hand share the summary algorithm. Only the field accessors differ.
internal static class SnapshotComparison
{
    private static readonly string[] Modes = ["Full", "Compact", "Hand"];

    private struct FindLate : ISink
    {
        public int Found;
        public void Late(int team, int job, int end, int close) =>
            Found += (team, job, end, close) == (0, 64, 50, 40) ? 1 : 2;
        public void Over(int team, long sum, int limit) => Found += 2;
    }

    public static void Run()
    {
        Console.WriteLine("teams,scenario,mode,ns,allocated_B,retained_B");
        Compare(8);
        Compare(128);
    }

    private static Plan Create(int teams, int workers) => new(60, Shared<Team>.Create(teams, t =>
        new Team(t + 1, 99, Shared<Job>.Create(96, j => t == 0 && j == 64
            ? new Job(j + 1, workers, 50, 0) : new Job(j + 1, 1, 10, 0)))));

    private static CompactSnapshot<Plan, Team, Job, Comparison.Hand> CaptureHand(Plan plan) => new(plan);

    private static void Compare(int teams)
    {
        var plan = Create(teams, 1);
        var team = plan.Teams[0];
        var job = team.Jobs[64];
        Plan Replace(Job value) => plan with
        {
            Teams = plan.Teams.SetItem(0, team with { Jobs = team.Jobs.SetItem(64, value) })
        };
        var full = Rules.Capture(plan);
        var compact = Rules.CaptureCompact(plan);
        var hand = CaptureHand(plan);

        Measure("capture", 5120 / teams, true, () => Rules.Capture(plan).Valid,
            () => Rules.CaptureCompact(plan).Valid, () => CaptureHand(plan).Valid);
        Step("parent", plan with { Close = 40 }, 200_000, valid: false);
        Step("worker", Replace(job with { Workers = 2 }), 4_000);
        Step("memo", Replace(job with { Memo = 1 }), 20_000);
        Step("remove_max", Replace(job with { End = 10 }), 4_000);
        Step("rebuild", Create(teams, 2), 8192 / teams); // Same as worker, with no shared pages.

        int copies = teams == 8 ? 128 : 24;
        var retained = ParentComparison.Sample(m => (m switch
        {
            0 => Retained(copies, () => Rules.Capture(plan)),
            1 => Retained(copies, () => Rules.CaptureCompact(plan)),
            _ => Retained(copies, () => CaptureHand(plan))
        }, 0d));
        for (int m = 0; m < Modes.Length; ++m)
            Console.WriteLine(FormattableString.Invariant($"{teams},retention,{Modes[m]},,,{retained[m].Value:F1}"));
        GC.KeepAlive(plan.Teams);

        var earlier = plan with { Close = 40 };
        Measure("report", 10_000, true,
            () => { FindLate sink = default; full.Update(earlier).Report(ref sink); return sink.Found == 1; },
            () => { FindLate sink = default; compact.Update(earlier).Report(ref sink); return sink.Found == 1; },
            () => { FindLate sink = default; hand.Update(earlier).Report(ref sink); return sink.Found == 1; });

        void Step(string name, Plan next, int n, bool valid = true)
        {
            // A stale summary might still pass at the original thresholds. Test
            // the updated sum and maximum at tighter bounds outside the clock.
            void Probe(Plan probe)
            {
                bool expected = Rules.Capacity(probe) && Rules.Closing(probe);
                if (full.Update(next).Update(probe).Valid != expected ||
                    compact.Update(next).Update(probe).Valid != expected ||
                    hand.Update(next).Update(probe).Valid != expected)
                    throw new InvalidOperationException($"Stale summary after {name}.");
            }
            Probe(next with { Close = 10 });
            Probe(next with { Close = 60, Teams = next.Teams.SetItem(0, next.Teams[0] with { Limit = 96 }) });
            Measure(name, n, valid, () => full.Update(next).Valid, () => compact.Update(next).Valid,
                () => hand.Update(next).Valid);
        }

        void Measure(string name, int n, bool expected, params Func<bool>[] check)
        {
            var samples = ParentComparison.Sample(m =>
            {
                var validate = check[m];
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < n; ++i)
                    if (validate() != expected) throw new InvalidOperationException($"{name}/{Modes[m]}");
                return (Stopwatch.GetElapsedTime(start).TotalNanoseconds / n,
                    (GC.GetAllocatedBytesForCurrentThread() - before) / (double)n);
            });
            for (int m = 0; m < Modes.Length; ++m)
                Console.WriteLine(FormattableString.Invariant(
                    $"{teams},{name},{Modes[m]},{samples[m].Value:F1},{samples[m].Bytes:F1},"));
        }
    }

    // The source is shared and already live. Include the struct slots and their
    // caches, with no boxing and no previous sample kept alive by the caller.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double Retained<T>(int copies, Func<T> capture) where T : struct
    {
        long before = GC.GetTotalMemory(true);
        var snapshots = new T[copies];
        for (int i = 0; i < snapshots.Length; ++i) snapshots[i] = capture();
        long after = GC.GetTotalMemory(true);
        GC.KeepAlive(snapshots);
        return (after - before) / (double)copies;
    }
}
