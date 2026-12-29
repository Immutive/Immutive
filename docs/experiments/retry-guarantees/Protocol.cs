// A single logical request. The caller sees only its own commands and replies.
// Each bit excludes specific transitions. A missing promise never forces a fault.
[Flags]
internal enum Promise
{
    None = 0, Logged = 1, Sound = 2, Durable = 4, Retained = 8,
    Dedup = 16, Current = 32, Fence = 64
}

internal enum Command { Send, Query, Hold, Done }

internal readonly record struct Policy(Command SendTimeout, Command QueryTimeout, Command Missing,
    bool Fresh = false)
{
    public string Name => Fresh ? "Fresh" : $"{SendTimeout.ToString()[0]}{QueryTimeout.ToString()[0]}{Missing.ToString()[0]}";

    public static IEnumerable<Policy> Candidates()
    {
        Command[] choices = [Command.Send, Command.Query, Command.Hold];
        yield return new(Command.Send, Command.Send, Command.Send, Fresh: true);
        foreach (Command s in choices)
        foreach (Command q in choices)
        foreach (Command m in choices)
            yield return new(s, q, m);
    }
}

internal sealed record Goal<T>(string Name, T Initial, Func<T, T> Apply, Func<T, bool> Safe,
    Func<T, bool> Complete, bool CountExecutions = false) where T : struct;

internal readonly record struct State<T>(T Value, Command Next = Command.Send, bool Recorded = false,
    bool Pending = false, int Runs = 0) where T : struct
{
    // Under reliable delivery, a delayed message drains first. A nonterminal
    // step must lower this rank or repeat the entire state.
    public int Rank => Pending ? 4 : Next switch
    {
        Command.Query => 3, Command.Send => 2, Command.Hold => 1, _ => 0
    };
}

internal readonly record struct Edge<T>(State<T> To, string Event, string Observed,
    Promise BlockedBy = Promise.None, bool Reliable = false) where T : struct;

internal sealed class Protocol<T>(Goal<T> goal, Policy policy) where T : struct
{
    public State<T> Start => new(goal.Initial);

    public string? Violation(State<T> s)
    {
        if (!goal.Safe(s.Value)) return "unsafe effect";
        if (goal.CountExecutions && s.Runs > 1) return "executed twice";
        if (s.Next == Command.Done && !goal.Complete(s.Value)) return "false confirmation";
        return null;
    }

    // Replies to an old, delayed request are discarded. Its effect still counts.
    private IEnumerable<Edge<T>> Deliver(State<T> s, bool delayed)
    {
        var basis = delayed ? s with { Pending = false } : s;
        var ack = delayed ? basis.Next : Command.Done;
        var timeout = delayed ? basis.Next : policy.SendTimeout;
        bool healthy = delayed || !s.Pending;
        string kind = delayed ? "late" : "send";
        string ok = delayed ? "-" : "Send/Ack";
        string lost = delayed ? "-" : "Send/Timeout";
        bool known = s.Recorded && !policy.Fresh;
        if (known)
        {
            yield return new(basis with { Next = ack }, $"{kind} matched", ok, Reliable: healthy);
            if (!delayed)
                yield return new(basis with { Next = timeout }, "match reply lost", lost);
        }

        // Even a second delivery with the same ID may execute in the absence
        // of Dedup. The two split writes expose opposite failure directions.
        var guard = known ? Promise.Dedup : Promise.None;
        var applied = basis with { Value = goal.Apply(s.Value), Runs = Math.Min(2, s.Runs + 1) };
        yield return new(applied with { Recorded = true, Next = ack }, $"{kind} committed", ok, guard, healthy);
        if (!delayed)
            yield return new(applied with { Recorded = true, Next = timeout }, "commit reply lost", lost, guard);
        yield return new(applied with { Next = timeout }, $"{kind} effect only", lost, guard | Promise.Logged);
        yield return new(basis with { Recorded = true, Next = timeout }, $"{kind} record only", lost,
            guard | Promise.Sound);
    }

    public IEnumerable<Edge<T>> Steps(State<T> s)
    {
        if (s.Recorded)
        {
            yield return new(s with { Recorded = false }, "restart loses record", "-", Promise.Durable);
            yield return new(s with { Recorded = false }, "record expires", "-", Promise.Retained);
        }
        if (s.Pending)
            foreach (var delivery in Deliver(s, delayed: true)) yield return delivery;
        switch (s.Next)
        {
            case Command.Send:
                yield return new(s with { Next = policy.SendTimeout }, "request lost", "Send/Timeout");
                if (!s.Pending)
                    yield return new(s with { Next = policy.SendTimeout, Pending = true }, "request delayed", "Send/Timeout");
                foreach (var delivery in Deliver(s, delayed: false)) yield return delivery;
                break;
            case Command.Query:
                yield return new(s with { Next = policy.QueryTimeout }, "query timeout", "Query/Timeout");
                if (s.Recorded)
                    yield return new(s with { Next = Command.Done }, "found", "Query/Found", Reliable: !s.Pending);
                var stale = s.Recorded ? Promise.Current : Promise.None;
                var miss = s with { Next = policy.Missing };
                yield return new(miss with { Pending = false }, s.Recorded ? "stale miss" : "miss",
                    "Query/Missing", stale, !s.Pending);
                if (s.Pending)
                    yield return new(miss, "miss leaves delayed request", "Query/Missing", stale | Promise.Fence);
                break;
            case Command.Hold:
                yield return new(s, "wait forever", "-", Reliable: !s.Pending);
                break;
            case Command.Done:
                break;
        }
    }
}
