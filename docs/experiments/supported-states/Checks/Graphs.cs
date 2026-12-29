namespace Supported;

internal enum Mode { Keyed, Overwrite, Unprotected, Blind, Assumed }
internal readonly record struct Node(Phase Phase, int Writes);
internal readonly record struct Edge(Node From, string Action, Node To);

internal static class Graphs
{
    private record struct World<S, I, E>(Lane<S, I, E> Lane, MemoryPort<S, I, E> Port)
        where S : struct where I : struct where E : struct
    {
        public Node Node => new(Lane.Phase, Port.Writes);
    }

    public static void Run(string folder)
    {
        using var graph = File.CreateText(Path.Combine(folder, "graph.csv"));
        using var results = File.CreateText(Path.Combine(folder, "verdicts.csv"));
        using var traces = File.CreateText(Path.Combine(folder, "witnesses.txt"));
        graph.WriteLine("case,mode,phase,writes,action,toPhase,toWrites");
        results.WriteLine("case,mode,safe,complete,quiescent");
        List<Edge>? common = null;

        Check(Fixtures.Edit, false);
        Check(Fixtures.Device, true);
        Check(Fixtures.Import, true);
        Check(Fixtures.Report, false);
        Products.Check(common!, folder);

        void Check<S, I, E>(Example<S, I, E> example, bool once)
            where S : struct where I : struct where E : struct
        {
            Acceptance(example);
            foreach (Mode mode in Enum.GetValues<Mode>())
            {
                var edges = Explore(example, mode, once, out string? witness);
                if (mode == Mode.Keyed)
                {
                    common ??= edges;
                    Require(common.SequenceEqual(edges), "Different keyed protocol");
                }
                foreach (var (a, op, b) in edges)
                    graph.WriteLine($"{example.Name},{mode},{a.Phase},{a.Writes},{op},{b.Phase},{b.Writes}");
                var safe = witness == null;
                var complete = Converges(edges, false);
                var quiescent = Converges(edges, true);
                results.WriteLine($"{example.Name},{mode},{Bit(safe)},{Bit(complete)},{Bit(quiescent)}");
                if (!safe) traces.WriteLine($"{example.Name} {mode} | {witness}");
                if (!complete)
                {
                    var reviews = edges.Where(e => e.To.Phase == Phase.Review).Select(e => e.To.Writes).Distinct().Order();
                    traces.WriteLine($"{example.Name} {mode} | Review, actual writes could be {string.Join(" or ", reviews)}");
                }
                Require(quiescent && complete == (mode != Mode.Unprotected), "Recovery");
                Require(safe == (mode != Mode.Assumed && (!once || mode is Mode.Keyed or Mode.Unprotected)),
                    $"Unexpected safety for {example.Name}, {mode}");
            }
        }
    }

    private static List<Edge> Explore<S, I, E>(Example<S, I, E> x, Mode mode, bool once, out string? failure)
        where S : struct where I : struct where E : struct
    {
        var guarantee = mode switch
        {
            Mode.Keyed => Guarantee.Keyed,
            Mode.Overwrite => Guarantee.Overwrite,
            Mode.Blind => Guarantee.Keyed, // negative control: the claimed key is ignored
            _ => Guarantee.None
        };
        var start = new World<S, I, E>(default, new(mode == Mode.Keyed));
        var seen = new Dictionary<Node, World<S, I, E>> { [start.Node] = start };
        var queue = new Queue<(World<S, I, E>, string)>();
        queue.Enqueue((start, ""));
        var edges = new List<Edge>();
        failure = null;
        while (queue.TryDequeue(out var item))
        {
            var (world, path) = item;
            var node = world.Node;
            var saved = world.Port.Saved;
            Equivalence.Check(x, guarantee, world.Port);
            Require(world.Lane.Checkpoint == saved, "Uncommitted journal");
            if (node.Phase != Phase.Idle)
            {
                Require(saved.Key == 1 && saved.Guarantee == guarantee && Equal(saved.Input, x.Input), "Identity");
                Require(Equal(saved.Effect, x.Effect) && Equal(saved.Next, x.Expected), "Wrong plan");
                Require(Equal(saved.Current, node.Phase == Phase.Done ? x.Expected : x.Initial), "Premature state");
            }
            if (node.Writes > 0)
                Require(world.Port.ExternalKey == 1 && Equal(world.Port.Last, x.Effect), "Wrong effect");
            if (once && node.Writes > 1) failure ??= path + " (duplicate)";
            if (node.Phase == Phase.Done && node.Writes == 0) failure ??= path + " (false success)";

            void Add(World<S, I, E> next, string action)
            {
                edges.Add(new(node, action, next.Node));
                if (seen.TryAdd(next.Node, next))
                    queue.Enqueue((next, path.Length == 0 ? action : path + " -> " + action));
                else Require(seen[next.Node] == next, "Projection lost a distinction");
            }

            // Crash between any two atomic steps. No handler runs on the dying host.
            var restored = new World<S, I, E>(new(saved), world.Port);
            Add(restored, "PowerLoss");
            if (node.Phase == Phase.Ack) Add(restored, "LostReply");
            var lane = world.Lane;
            var port = world.Port;
            if (node.Phase == Phase.Idle)
            {
                Require(lane.Accept(ref port, 1, x.Initial, x.Input, x.Decide, guarantee) == null, "Rejected");
                Add(new(lane, port), "Accept");
            }
            else if (node.Phase == Phase.Uncertain && mode == Mode.Assumed)
            {
                // Mutant that assumes the unknown effect already happened.
                port.Save(saved with { Stage = Stage.Done });
                Add(new(new(port.Saved), port), "Guess");
            }
            else
            {
                var move = lane.Step(ref port);
                if (move != Move.Finished) Add(new(lane, port), move.ToString());
                else Require(lane == world.Lane && port == world.Port, "Terminal side effect");
            }
        }
        return edges;
    }

    // After faults cease the host must resume. Following its only reliable
    // step from each reachable prefix must reach the requested terminal set.
    private static bool Converges(List<Edge> edges, bool allowReview)
    {
        var next = edges.Where(e => e.Action is not ("LostReply" or "PowerLoss"))
            .ToDictionary(e => e.From, e => e.To);
        foreach (var source in edges.Select(e => e.From).Distinct())
        {
            var node = source;
            var visited = new HashSet<Node>();
            while (next.TryGetValue(node, out var target))
            {
                if (!visited.Add(node)) return false;
                node = target;
            }
            if (node.Phase != Phase.Done && !(allowReview && node.Phase == Phase.Review)) return false;
        }
        return true;
    }

    private static void Acceptance<S, I, E>(Example<S, I, E> x)
        where S : struct where I : struct where E : struct
    {
        var lane = new Lane<S, I, E>();
        var port = new MemoryPort<S, I, E>(true);
        string? Submit(long id, I input) => lane.Accept(ref port, id, x.Initial, input, x.Decide, Guarantee.Keyed);
        foreach (var (input, reason) in x.Rejected)
        {
            Require(Submit(1, input) == reason, $"Expected {reason}");
            var result = Work<S, I, E>.RunNew(ref port, 1, x.Initial, input, x.Decide, Guarantee.Keyed);
            Require(result == (Phase.Idle, reason), "Fast rejection");
            Require(lane == default && port.Saved == default && port.Writes == 0, "Rejected input persisted");
        }
        Require(Submit(0, x.Input) == "invalid key" && Submit(1, x.Input) == null, "Initial acceptance");
        Require(Submit(2, x.Input) == "occupied" && Submit(1, x.Rejected[0].Input) == "key conflict", "Conflict");
        Require(lane.Run(ref port) == Phase.Done && Equal(port.Saved.Current, x.Expected), "Execution");
        var done = port;
        lane = new(port.Saved);
        Require(Submit(1, x.Input) == null && lane.Run(ref port) == Phase.Done && port == done, "Replay");
        try
        {
            Work<S, I, E>.RunNew(ref port, 1, x.Initial, x.Input, x.Decide, Guarantee.Keyed);
            throw new InvalidOperationException("Expected reused slot to fail");
        }
        catch (InvalidOperationException e) when (e.Message == "Slot already in use")
        {
            Require(port == done, "Overwrote a completed request");
        }
    }

    private static bool Equal<T>(T a, T b) => EqualityComparer<T>.Default.Equals(a, b);
    private static int Bit(bool value) => value ? 1 : 0;
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
