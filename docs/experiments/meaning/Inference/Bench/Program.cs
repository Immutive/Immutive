using System.Diagnostics;
using Node = Formulas.Node;

Console.WriteLine($"Logical CPUs: {Environment.ProcessorCount}. Median ns/op and process-wide allocated B/op.");
Console.WriteLine("16 inputs per batch. Last column is parallel throughput across snapshots.");
Console.WriteLine("   loops    change       direct     hand reuse       capture        static        update  par. capture   par. update   auto update   4x4 updates");
const Node lanes = Node.Left | Node.Right | Node.Top | Node.Bottom;
int[] iterations = [0, 32, 544, 33312];
for (int load = 0; load < iterations.Length; load++)
{
    var origin = new Inputs(5, 7, true, 11, 23, 41, 59, 83, load);
    var snapshot = Formulas.Capture(origin);
    var before = Direct(origin);
    Require(Read(snapshot) == before);
    // The decision depends on the new workload and only the runnable lanes.
    var resized = origin with { Load = 3 - load };
    var changedLoad = snapshot.UpdateAuto(resized);
    Require(Read(changedLoad) == Direct(resized));
    Require(changedLoad.Forked == (ShouldFork(4, resized.Load) ? lanes : Node.None));
    var pair = origin with { LeftSeed = 2, RightSeed = 4 };
    var changedPair = snapshot.UpdateAuto(pair);
    Require(Read(changedPair) == Direct(pair));
    Require(changedPair.Forked == (ShouldFork(2, load) ? Node.Left | Node.Right : Node.None));
    foreach (var name in new[] { "all", "one", "cancel", "hidden" })
    {
        // Every change forks from the same snapshot. Inputs prepared outside the timer.
        var cases = Enumerable.Range(1, 16).Select(i => name switch
        {
            "all" => origin with { A = origin.A + i },
            "one" => origin with { LeftSeed = origin.LeftSeed + i },
            "cancel" => origin with { A = origin.A + i, B = origin.B - i },
            _ => origin with { Fallback = origin.Fallback + i }
        }).ToArray();
        foreach (var s in cases)
        {
            var expected = Direct(s);
            var conservative = snapshot.UpdateStatic(s);
            var next = snapshot.Update(s);
            var parallel = snapshot.UpdateParallel(s);
            var automatic = snapshot.UpdateAuto(s);
            Require(Read(automatic) == expected && automatic.Ran == next.Ran && automatic.Changed == next.Changed);
            Require(automatic.Forked == (name == "all" && ShouldFork(4, load) ? lanes : Node.None));
            Require(expected.Total == Formulas.Total(s) && Hand(origin, before, s) == expected);
            Require(Read(conservative) == expected && Read(next) == expected && Read(parallel) == expected);
            Require(Read(snapshot) == before && next.Changed == conservative.Changed);
            Require(Read(Formulas.Capture(s)) == expected && Read(Formulas.CaptureParallel(s)) == expected);
            Require(next.Ran == parallel.Ran && next.Changed == parallel.Changed);
            if (name == "one") Require(next.Ran == (Node.Left | Node.Total));
            if (name == "cancel") Require(next.Changed == 0 && next.Ran == Node.Signal);
            if (name == "hidden") Require(next.Changed == 0 && next.Ran == 0 && conservative.Ran == lanes);
            Require(next.Parallelizable == (name == "all" ? lanes : Node.None));
        }
        // Same 16 outputs. Compare parallelizing within a single edit against
        // evaluating four groups of four independent, serial edits concurrently.
        var results = new Values[cases.Length];
        var truth = cases.Select(Direct).ToArray();
        string Trial(Action batch)
        {
            Array.Clear(results);
            var stats = Measure(cases.Length, batch);
            Require(results.SequenceEqual(truth));
            return stats;
        }
        string Time(Func<Inputs, Values> run) => Trial(() =>
        {
            for (int i = 0; i < cases.Length; i++) results[i] = run(cases[i]);
        });
        void Chunk(int group)
        {
            for (int i = group * 4; i < group * 4 + 4; i++) results[i] = Read(snapshot.Update(cases[i]));
        }
        Console.WriteLine($"{iterations[load],8} {name,9} {Time(Direct)} {Time(s => Hand(origin, before, s))} " +
            $"{Time(s => Read(Formulas.Capture(s)))} {Time(s => Read(snapshot.UpdateStatic(s)))} " +
            $"{Time(s => Read(snapshot.Update(s)))} {Time(s => Read(Formulas.CaptureParallel(s)))} " +
            $"{Time(s => Read(snapshot.UpdateParallel(s)))} {Time(s => Read(snapshot.UpdateAuto(s)))} " +
            $"{Trial(() => Parallel.For(0, 4, Chunk))}");
    }
}

bool ShouldFork(int width, int load) =>
    Environment.ProcessorCount > 1 && (width - 1) * iterations[load] >= 16_384;

// A branch can change its dependencies while leaving every output identical.
// Even the skipped reduction must reflect its children's new reads.
var equal = new Inputs(5, 7, true, 3, 3, 3, 3, 3, 0);
var selected = Formulas.Capture(equal);
var switched = selected.Update(equal with { Enabled = false });
Require(switched.Changed == Node.None && switched.Ran == lanes);
Require((selected.Reads(Node.Total) & Formulas.Input.Fallback) == 0);
Require((switched.Reads(Node.Total) & Formulas.Input.Fallback) != 0);
var altered = equal with { Enabled = false, Fallback = 4 };
Require(Read(switched.Update(altered)) == Direct(altered));

// Retain a change to the unread branch, then switch to it on concurrent forks.
var seed = new Inputs(5, 7, true, 11, 23, 41, 59, 83, 2);
var shared = Formulas.Capture(seed);
Parallel.For(0, 128, i =>
{
    var hidden = seed with { Fallback = int.MaxValue - i };
    var live = hidden with { Enabled = false };
    var fork = shared.Update(hidden);
    Require(Read(fork.UpdateParallel(live)) == Direct(live));
    Require(Read(fork) == Read(shared));
});
Require(Read(shared) == Direct(seed));
Console.WriteLine($"256 independent edits and 128 concurrent forks matched. " +
    $"Hidden ran: {shared.Update(seed with { Fallback = 8 }).Ran}. " +
    $"Cancellation ran: {shared.Update(seed with { A = 6, B = 6 }).Ran}.");

static Values Read(Formulas.Snapshot s) => new(s.Signal, s.Left, s.Right, s.Top, s.Bottom, s.Total);

// Compute each expensive term only once, even in the full baseline.
static Values Direct(Inputs s)
{
    int a = Formulas.Left(s), b = Formulas.Right(s), c = Formulas.Top(s), d = Formulas.Bottom(s);
    return new(Formulas.Signal(s), a, b, c, d, a + b + c + d);
}

// Hand-specialized baseline. All four dependency tests must track the formulas.
static Values Hand(Inputs old, Values cached, Inputs s)
{
    int signal = Formulas.Signal(s);
    bool all = signal != cached.Signal || old.Load != s.Load || old.Enabled != s.Enabled ||
               (!s.Enabled && old.Fallback != s.Fallback);
    int a = all || old.LeftSeed != s.LeftSeed ? Formulas.Left(s) : cached.Left;
    int b = all || old.RightSeed != s.RightSeed ? Formulas.Right(s) : cached.Right;
    int c = all || old.TopSeed != s.TopSeed ? Formulas.Top(s) : cached.Top;
    int d = all || old.BottomSeed != s.BottomSeed ? Formulas.Bottom(s) : cached.Bottom;
    return new(signal, a, b, c, d, a + b + c + d);
}

static string Measure(int width, Action batch)
{
    int count = 1;
    var elapsed = new double[7];
    var bytes = new double[7];
    Sample();
    while (count < 32768 && Sample() < 5_000_000) count *= 2;
    int operations = count * width;
    for (int i = 0; i < elapsed.Length; i++)
    {
        long start = GC.GetTotalAllocatedBytes(precise: true);
        elapsed[i] = Sample() / operations;
        bytes[i] = (GC.GetTotalAllocatedBytes(precise: true) - start) / (double)operations;
    }
    Array.Sort(elapsed);
    Array.Sort(bytes);
    return $"{elapsed[3],7:F0}/{bytes[3],4:F0}";

    double Sample()
    {
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++) batch();
        return Stopwatch.GetElapsedTime(start).TotalNanoseconds;
    }
}

static void Require(bool condition)
{
    if (!condition) throw new InvalidOperationException("Unexpected inferred value or schedule");
}

internal readonly record struct Values(int Signal, int Left, int Right, int Top, int Bottom, int Total);
