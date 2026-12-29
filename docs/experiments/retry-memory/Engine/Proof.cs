namespace RetryMemory;

// Client, delayed messages and execution count are facts for the checker only.
internal enum Phase { Send, Query, Done }
internal readonly record struct World<T>(Snapshot<T> State, Phase Phase = Phase.Send,
    bool Pending = false, int Runs = 0) where T : struct;

internal readonly record struct Event(string Name, int Row = -1);
internal sealed record Failure(string Reason, Event[] Path, int Cycle = -1);
internal sealed class BudgetExceeded(string message) : Exception(message);

internal static class Proof
{
    // A reachable bad state or a prefix and an infinite reliable cycle
    // suffices to disqualify every table agreeing on the rows they used.
    internal static Failure? Check<T>(Goal<T> goal, Boundary boundary, Transition[] table, int limit)
        where T : struct
    {
        var receiver = new Receiver<T>(goal, table);
        var ids = new Dictionary<World<T>, int>();
        var states = new List<World<T>>();
        var via = new List<(int Parent, Event Event)>();
        var reliable = new List<(int Next, Event Event)>();

        int Intern(World<T> s, int parent, Event e)
        {
            if (ids.TryGetValue(s, out int known)) return known;
            if (states.Count >= limit) throw new BudgetExceeded("World state budget reached");
            int id = states.Count;
            states.Add(s);
            ids.Add(s, id);
            via.Add((parent, e));
            reliable.Add((-1, default));
            return id;
        }

        List<Event> Path(int id)
        {
            var path = new List<Event>();
            for (; id != 0; id = via[id].Parent) path.Add(via[id].Event);
            path.Reverse();
            return path;
        }

        Intern(new(receiver.Initial), -1, default);
        for (int id = 0; id < states.Count; id++)
        {
            var s = states[id];
            if (!goal.Safe(s.State.Value)) return new("unsafe value", Path(id).ToArray());
            if (goal.CountExecutions && s.Runs > 1) return new("second execution", Path(id).ToArray());
            if (s.Phase == Phase.Done && !goal.Complete(s.State.Value))
                return new("false confirmation", Path(id).ToArray());
            if (s.Phase == Phase.Done && !s.Pending) continue;

            void Add(World<T> next, Event e, bool healthy = false)
            {
                int dest = Intern(next, id, e);
                if (!healthy) return;
                if (reliable[id].Next >= 0) throw new InvalidOperationException("Ambiguous recovery");
                reliable[id] = (dest, e);
            }

            // NoRestart omits this edge. Atomic/Split restarts alone are
            // stutters. A volatile receiver loses all private state.
            if (boundary != Boundary.NoRestart)
                Add(s with { State = s.State with { Memory = boundary == Boundary.Volatile
                    ? (byte)0 : s.State.Memory } }, new("Restart"));

            int row = 2 * s.State.Memory;
            void Deliver(bool late)
            {
                var next = receiver.Handle(s.State, Input.Delivery);
                bool applied = next.Decision == Decision.Apply;
                string label = late ? (applied ? "Late.Apply" : "Late.Skip")
                                    : (applied ? "Send.Apply" : "Send.Skip");
                var committed = s with
                {
                    State = next.Next,
                    Runs = applied ? Math.Min(2, s.Runs + 1) : s.Runs,
                    Pending = !late && s.Pending,
                    Phase = late ? s.Phase : Phase.Done
                };
                // During recovery the queued send drains before any new one.
                Add(committed, new(label, row), !committed.Pending);
                var lost = committed with { Phase = late ? s.Phase : Phase.Query };
                if (!late) Add(lost, new(label + ".ReplyLost", row));
                if (boundary != Boundary.Split || !applied) return;
                Add(lost with { State = new(next.Next.Value, s.State.Memory) },
                    new(late ? "Late.EffectOnly" : "Send.EffectOnly", row));
                Add(lost with { State = new(s.State.Value, next.Next.Memory), Runs = s.Runs },
                    new(late ? "Late.MemoryOnly" : "Send.MemoryOnly", row));
            }

            if (s.Pending) Deliver(true);
            switch (s.Phase)
            {
                case Phase.Send:
                    Add(s with { Phase = Phase.Query }, new("RequestLost"));
                    if (!s.Pending) Add(s with { Phase = Phase.Query, Pending = true }, new("Delay"));
                    Deliver(false);
                    break;
                case Phase.Query:
                    Add(s, new("QueryLost"));
                    var reply = receiver.Handle(s.State, Input.Query);
                    var (phase, label) = reply.Decision switch
                    {
                        Decision.Confirm => (Phase.Done, "Query.Confirm"),
                        Decision.Retry => (Phase.Send, "Query.Retry"),
                        Decision.Wait => (Phase.Query, "Query.Wait"),
                        _ => throw new InvalidOperationException("Invalid query response")
                    };
                    Add(s with { State = reply.Next }, new(label + ".ReplyLost", row + 1));
                    Add(s with { State = reply.Next, Phase = phase }, new(label, row + 1), !s.Pending);
                    break;
            }
            if (reliable[id].Next == -1) throw new InvalidOperationException("Missing recovery");
        }

        // Each nonterminal vertex has exactly one reliable successor. A cycle
        // in this functional graph refutes progress from a reachable prefix.
        var colour = new int[states.Count];
        for (int start = 0; start < states.Count; start++)
        {
            int node = start;
            while (node != -1 && colour[node] == 0)
            {
                colour[node] = start + 1;
                node = reliable[node].Next;
            }
            if (node == -1 || colour[node] != start + 1) continue;
            var witness = Path(node);
            int cycle = witness.Count;
            int cursor = node;
            do
            {
                witness.Add(reliable[cursor].Event);
                cursor = reliable[cursor].Next;
            } while (cursor != node);
            return new("infinite wait", witness.ToArray(), cycle);
        }
        return null;
    }
}
