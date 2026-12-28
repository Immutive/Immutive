using System.Numerics;
using static Studio;

// A second use of the exact same generator. Three 1 kW loads and a capacity upgrade.
internal readonly record struct Power(int A, int B, int C, int Capacity);

[Derive]
internal static partial class Circuit
{
    public static int Demand(Power p) => p.A + p.B + p.C;
    public static bool Safe(Power p) => Demand(p) <= p.Capacity;
}

internal static class Check
{
    internal static readonly Node[] Outputs = Enum.GetValues<Node>().Where(n => n != Node.None).ToArray();
    internal const Node Review = Node.Sound | Node.Picture | Node.Monitor | Node.Fits;

    internal static void Run()
    {
        var cases = (from opening in Enumerable.Range(2, 3)
                     from talk in Enumerable.Range(2, 3)
                     from song in new[] { 3, 4 }
                     from remote in new[] { false, true }
                     from delay in new[] { 0, 5 }
                     from limit in new[] { 9, 10 }
                     select new Show(opening, talk, song, remote, delay, limit)).ToArray();
        int total = 0, skipped = 0, equal = 0, changed = 0, staticRuns = 0, pairs = 0, bundled = 0;
        var approval = Capture(cases[0]).Approve(Review);
        foreach (var start in cases)
        {
            var a = Capture(start);
            Match(start, a);
            Match(start, CaptureParallel(start));
            foreach (var end in cases)
            {
                var b = a.Update(end);
                var s = a.UpdateStatic(end);
                var p = a.UpdateParallel(end);
                var automatic = a.UpdateAuto(end);
                Match(end, automatic);
                Require(automatic.Ran == b.Ran && automatic.Changed == b.Changed && automatic.Forked == Node.None);
                Require(p.Forked == b.Parallelizable && b.Forked == Node.None);
                Match(end, b);
                Match(end, s);
                Match(end, p);
                var diff = Difference(start, end);
                Require(diff == b.Changed && diff == s.Changed && diff == p.Changed);
                Require((diff & ~b.Ran) == 0 && (b.Ran & ~s.Ran) == 0 && b.Ran == p.Ran);
                Require(approval.Pending(b) == (Difference(cases[0], end) & Review));
                Require(a.Approve(Review).Pending(b) == (diff & Review));
                var undone = b.Update(start);
                Match(start, undone);
                Require(undone.Changed == diff && a.Approve(Review).Pending(undone) == Node.None);
                total++;
                skipped += Outputs.Length - Count(b.Ran);
                staticRuns += Count(s.Ran);
                equal += Count(b.Ran & ~diff);
                changed += Count(diff);
                if (b.Parallelizable != 0) pairs++;
                // Restrict the partition oracle to a 2^6 cube, including unreachable
                // intermediate combinations that violate a selected observation.
                if (start.Opening <= 3 && start.Talk <= 3 && end.Opening <= 3 && end.Talk <= 3)
                    bundled += VerifySplit(start, end, a, Review & ~diff);
            }
            Match(start, a);
        }
        Console.WriteLine($"{total} updates: direct, capture, static, dynamic, parallel, auto, pending agree; {pairs} with independent jobs.");
        Console.WriteLine($"{total * Outputs.Length} node visits: {staticRuns} static runs; dynamic {skipped} skips, {equal} equal, {changed} changes.");
        Console.WriteLine($"4096 partitions checked against exhaustive set partitions; {bundled} required bundling to retain unchanged reviews.");

        var initial = Circuit.Capture(new Power(0, 0, 0, 2));
        var plan = initial.Split(new Power(1, 1, 1, 3), Circuit.Node.Safe);
        Require(plan is { Length: 3 } && plan.Any(g => (g & Circuit.Input.Capacity) != 0 && CountBits(g) == 2));
        Require(initial.Split(new Power(1, 1, 1, 2), Circuit.Node.Safe) == null);
        Console.WriteLine($"Power: all pairs and final safe, three loads alone unsafe. Any order: [{string.Join("] [", plan!)}]");
        static int CountBits(Circuit.Input x) => BitOperations.PopCount((ulong)x);
        static int Count(Node x) => BitOperations.PopCount((ulong)x);
    }

    private static void Match(Show s, Snapshot a)
    {
        Require((a.Start, a.Sound, a.Picture, a.End, a.Monitor, a.Fits) ==
            (Start(s), Sound(s), Picture(s), End(s), Monitor(s), Fits(s)));
        var reads = Input.Opening | Input.Talk | Input.Remote | (s.Remote ? Input.Delay : Input.None);
        Require(a.Reads(Node.Monitor) == reads && Dependencies(Node.Monitor) == (reads | Input.Delay));
    }

    private static Node Difference(Show a, Show b) =>
        (Start(a) == Start(b) ? 0 : Node.Start) | (Sound(a) == Sound(b) ? 0 : Node.Sound) |
        (Picture(a) == Picture(b) ? 0 : Node.Picture) | (End(a) == End(b) ? 0 : Node.End) |
        (Monitor(a) == Monitor(b) ? 0 : Node.Monitor) | (Fits(a) == Fits(b) ? 0 : Node.Fits);

    // Independent oracle: assign fields to labelled groups, then apply each subset
    // using the original C# methods only. No dependency pruning or generated patch.
    private static int VerifySplit(Show x, Show y, Snapshot basis, Node keep)
    {
        Input changes = (x.Opening != y.Opening ? Input.Opening : 0) | (x.Talk != y.Talk ? Input.Talk : 0) |
            (x.Song != y.Song ? Input.Song : 0) | (x.Remote != y.Remote ? Input.Remote : 0) |
            (x.Delay != y.Delay ? Input.Delay : 0) | (x.Limit != y.Limit ? Input.Limit : 0);
        var fields = Enum.GetValues<Input>().Where(f => (changes & f) != 0).ToArray();
        var actual = basis.Split(y, keep) ?? throw new Exception("Final state is feasible");
        var cover = Input.None;
        foreach (var group in actual)
        {
            Require(group != 0 && (cover & group) == 0);
            cover |= group;
        }
        Require(cover == changes && Valid(actual));
        var parts = new Input[fields.Length];
        int best = 0;
        Visit(0, 0);
        Require(best == actual.Length);
        return actual.Length < fields.Length ? 1 : 0;

        void Visit(int i, int used)
        {
            if (i == fields.Length)
            {
                if (used > best && Valid(parts.AsSpan(0, used))) best = used;
                return;
            }
            for (int j = 0; j <= used; j++)
            {
                parts[j] |= fields[i];
                Visit(i + 1, Math.Max(used, j + 1));
                parts[j] ^= fields[i];
            }
        }

        bool Valid(ReadOnlySpan<Input> parts)
        {
            for (int subset = 0; subset < 1 << parts.Length; subset++)
            {
                Input f = 0;
                for (int i = 0; i < parts.Length; i++) if ((subset & (1 << i)) != 0) f |= parts[i];
                var trial = new Show(
                    (f & Input.Opening) != 0 ? y.Opening : x.Opening,
                    (f & Input.Talk) != 0 ? y.Talk : x.Talk,
                    (f & Input.Song) != 0 ? y.Song : x.Song,
                    (f & Input.Remote) != 0 ? y.Remote : x.Remote,
                    (f & Input.Delay) != 0 ? y.Delay : x.Delay,
                    (f & Input.Limit) != 0 ? y.Limit : x.Limit);
                if ((Difference(x, trial) & keep) != 0) return false;
            }
            return true;
        }
    }

    private static void Require(bool ok, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!ok) throw new InvalidOperationException($"Check failed at line {line}");
    }
}
