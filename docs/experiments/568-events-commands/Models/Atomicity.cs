using System;
using System.Collections.Generic;
using System.Linq;

namespace Trial;

internal static class Atomicity
{
    private enum Policy { Atomic, Locked, Instance, Unlocked, Split, UnlockedSnapshot }
    private enum Stage { Read, Write, Publish, Release, Done }
    private sealed record Writer(Stage Next, string Plan = "");
    private static readonly Writer Done = new(Stage.Done);

    // Each event appends its tag to the state and emits one command bearing the tag.
    // A single consumer reads state and tries to take one command, in either order.
    // Null = not run, "" = observed empty. The observations are separate operations.
    private sealed record Node(Writer A, Writer B, string State = "", string Fifo = "",
        string? Seen = null, string? Taken = null);

    // Independent sequential oracle. Position the two observations around the two
    // whole events. Count how many events finished before each observation.
    private static IEnumerable<Node> Sequential(bool takeFirst)
    {
        foreach (var order in new[] { "AB", "BA" })
        for (int read = 0; read <= 2; read++)
        for (int take = 0; take <= 2; take++)
        {
            if (takeFirst ? take > read : read > take) continue;
            int consumed = take == 0 ? 0 : 1;
            yield return new(Done, Done, order, order[consumed..], order[..read], order[..consumed]);
        }
    }

    private static IEnumerable<(string Action, Node Target)> Moves(Policy policy, Node n, bool takeFirst)
    {
        // Instance.Handle holds the gate across read -> enqueue -> write -> release.
        // TryRead can already take the batch before the write. Snapshot must wait.
        // UnlockedSnapshot changes only the last condition.
        bool publishFirst = policy is Policy.Instance or Policy.UnlockedSnapshot;
        // Acquisition is fused with the read. Locked releases after publication.
        // Split releases after the state write and reacquires to enqueue one tag.
        bool Holds(Writer w) => policy switch
        {
            Policy.Locked => w.Next is Stage.Write or Stage.Publish,
            Policy.Split => w.Next == Stage.Write,
            Policy.Instance or Policy.UnlockedSnapshot => w.Next is Stage.Publish or Stage.Write or Stage.Release,
            _ => false
        };

        foreach (char id in "AB")
        {
            if (Holds(id == 'A' ? n.B : n.A)) continue;
            var writer = id == 'A' ? n.A : n.B;
            Node Advance(Writer w) => id == 'A' ? n with { A = w } : n with { B = w };
            switch (writer.Next)
            {
                case Stage.Read when policy == Policy.Atomic:
                    yield return ($"{id}.commit", Advance(Done) with { State = n.State + id, Fifo = n.Fifo + id });
                    break;
                case Stage.Read:
                    var first = publishFirst ? Stage.Publish : Stage.Write;
                    yield return ($"{id}.read({Show(n.State)})", Advance(new(first, n.State + id)));
                    break;
                case Stage.Write:
                    var afterWrite = new Writer(publishFirst ? Stage.Release : Stage.Publish);
                    yield return ($"{id}.write({writer.Plan})", Advance(afterWrite) with { State = writer.Plan });
                    break;
                case Stage.Publish:
                    var afterPublish = publishFirst ? new Writer(Stage.Write, writer.Plan) : Done;
                    yield return ($"{id}.enqueue", Advance(afterPublish) with { Fifo = n.Fifo + id });
                    break;
                case Stage.Release:
                    yield return ($"{id}.release", Advance(Done));
                    break;
            }
        }

        bool busy = Holds(n.A) || Holds(n.B);
        if (n.Seen == null && (!takeFirst || n.Taken != null) && (!busy || policy == Policy.UnlockedSnapshot))
            yield return ($"C.snapshot({Show(n.State)})", n with { Seen = n.State });
        if (n.Taken == null && (takeFirst || n.Seen != null) && (!busy || publishFirst))
        {
            var taken = n.Fifo[..Math.Min(1, n.Fifo.Length)];
            yield return ($"C.take({Show(taken)})", n with { Taken = taken, Fifo = n.Fifo[taken.Length..] });
        }
    }

    private static string Show(string text) => text.Length == 0 ? "empty" : text;

    [Flags]
    private enum Fault { None = 0, LostUpdate = 1, Reordered = 2, EmptyAfterCommit = 4, StaleSnapshot = 8 }

    public static void Run()
    {
        foreach (bool takeFirst in new[] { false, true })
        {
            string order = takeFirst ? "take -> snapshot" : "snapshot -> take";
            var legal = Sequential(takeFirst).ToHashSet();
            if (legal.Count != (takeFirst ? 10 : 8)) throw new InvalidOperationException("Unexpected reference outcomes.");
            Console.WriteLine($"Two events, one reader ({order}) | 12 sequential schedules, {legal.Count} outcomes");
            var split = Fault.Reordered | (takeFirst ? Fault.None : Fault.EmptyAfterCommit);
            Explore(Policy.Atomic, Fault.None, legal, takeFirst);
            Explore(Policy.Locked, Fault.None, legal, takeFirst);
            Explore(Policy.Instance, Fault.None, legal, takeFirst);
            Explore(Policy.Unlocked, Fault.LostUpdate | split, legal, takeFirst);
            Explore(Policy.Split, split, legal, takeFirst);
            Explore(Policy.UnlockedSnapshot, takeFirst ? Fault.StaleSnapshot : Fault.None, legal, takeFirst);
        }
        Console.WriteLine("Finite model of two successful single-tag events and one reader. " +
            "Assumes sequentially consistent steps and atomic FIFO operations.");
    }

    private static void Explore(Policy policy, Fault expected, HashSet<Node> legal, bool takeFirst)
    {
        var start = new Node(new(Stage.Read), new(Stage.Read));
        var paths = new Dictionary<Node, int> { [start] = 1 };
        var frontier = new Queue<(Node State, string Trace)>();
        frontier.Enqueue((start, ""));
        var witnesses = new Dictionary<Fault, string>();
        var found = Fault.None;
        string? earlyTake = null;
        int edges = 0, schedules = 0, invalid = 0;

        while (frontier.TryDequeue(out var item))
        {
            var (n, trace) = item;
            var fault = Fault.None;
            if (policy == Policy.Instance && n.State == "" && n.Taken is { Length: > 0 })
                earlyTake ??= trace;
            if (!takeFirst && n.Seen is { Length: > 0 } && n.Taken == "")
                fault |= Fault.EmptyAfterCommit;
            if (takeFirst && n.Taken is { Length: > 0 } && n.Seen == "")
                fault |= Fault.StaleSnapshot;
            if (n.A == Done && n.B == Done)
            {
                // Once writers finish, reconstruct their publication order even if C took a tag.
                if (!legal.Any(x => x.State == n.State))
                    fault |= Fault.LostUpdate;
                else if (n.Taken + n.Fifo != n.State)
                    fault |= Fault.Reordered;
            }
            foreach (var kind in new[] { Fault.LostUpdate, Fault.Reordered, Fault.EmptyAfterCommit, Fault.StaleSnapshot })
                if ((fault & kind) != 0)
                    witnesses.TryAdd(kind, trace);
            found |= fault;

            int before = edges;
            foreach (var (action, target) in Moves(policy, n, takeFirst))
            {
                edges++;
                // In each policy, each actor advances one step and never retries.
                // All paths to a node have equal length, so BFS has counted them
                // all by the time we dequeue it. Keep just one trace for display.
                if (paths.TryAdd(target, 0))
                    frontier.Enqueue((target, trace == "" ? action : $"{trace} -> {action}"));
                paths[target] += paths[n];
            }
            if (edges != before) continue;
            if (n.A != Done || n.B != Done || n.Taken == null || n.Seen == null)
                throw new InvalidOperationException($"Deadlock in {policy} after {trace}");
            if (legal.Contains(n) != (fault == Fault.None))
                throw new InvalidOperationException($"Unexplained outcome in {policy} after {trace}");
            schedules += paths[n];
            if (!legal.Contains(n)) invalid++;
        }

        Console.WriteLine($"{policy,-16} {paths.Count} states, {edges} transitions, " +
            $"{schedules} schedules, {invalid} distinct illegal terminal outcomes");
        if (policy == Policy.Instance)
        {
            if (earlyTake == null) throw new InvalidOperationException("Missing take before state write.");
            Console.WriteLine($"  Allowed take before state write | {earlyTake}");
        }
        foreach (var (kind, trace) in witnesses)
            Console.WriteLine($"  {kind} | {trace}");
        if (!legal.IsSubsetOf(paths.Keys) || found != expected)
            throw new InvalidOperationException($"Unexpected coverage or violations under {policy}.");
    }
}
