using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Domain;
using static Immutive.StateMachines.Verification.Verdict;

enum Fault
{
    None, Guard, RejectAll, WrongTarget, Trapped, MissingPlan, Duplicate,
    WrongQuantity, LeakOnReject, AfterReject
}

static class Checks
{
    // The broken guard lives in each transition definition. The remaining
    // mutations deliberately corrupt the observations at the common boundary.
    static Result Observe(Fault fault, int state, int units, bool rejected, Result actual) => fault switch
    {
        Fault.RejectAll => new(state, false),
        Fault.WrongTarget when state == 0 && units == 2 => actual with { State = 1 },
        Fault.Trapped when state == 2 => new(state, false),
        Fault.MissingPlan when actual.Accepted => actual with { Calls = 0, Payload = 0 },
        Fault.Duplicate when actual.Accepted => actual with { Calls = 2 },
        Fault.WrongQuantity when actual.Accepted => actual with { Payload = -units },
        Fault.LeakOnReject when !actual.Accepted => actual with { Calls = 1, Payload = 1 },
        Fault.AfterReject when rejected && actual.Accepted => actual with { Payload = 99 },
        _ => actual
    };

    static bool Matches(Result expected, Result actual, bool plans) => plans ? expected == actual :
        (expected.State, expected.Accepted) == (actual.State, actual.Accepted);

    static bool Happy(Engine engine, Fault fault)
    {
        var session = Start(engine, fault == Fault.Guard);
        foreach (var units in new[] { 1, 1, -2 })
        {
            var before = session.State;
            if (!Matches(Expected(before, units),
                Observe(fault, before, units, false, session.Adjust(units)), plans: false)) return false;
        }
        return true;
    }

    // Recover a mutable machine entirely through its public event API.
    static ISession Replay(Engine engine, bool bypass, int[] path)
    {
        var session = Start(engine, bypass);
        foreach (var units in path) session.Adjust(units);
        return session;
    }

    static int[]? Search(Engine engine, Fault fault, bool plans, bool history)
    {
        var pending = new Queue<(int State, bool Rejected, int[] Path)>();
        var seen = new HashSet<(int State, bool Rejected)> { (0, false) };
        pending.Enqueue((0, false, []));
        int edges = 0, accepted = 0;
        while (pending.TryDequeue(out var node))
        {
            foreach (var units in Inputs)
            {
                var session = Replay(engine, fault == Fault.Guard, node.Path);
                Require(session.State == node.State);
                var raw = session.Adjust(units);
                var result = Observe(fault, node.State, units, node.Rejected, raw);
                if (!Matches(Expected(node.State, units), result, plans))
                    return [.. node.Path, units];
                edges++;
                if (result.Accepted) accepted++;
                bool refused = history && !result.Accepted;
                if (seen.Add((result.State, refused)))
                    pending.Enqueue((result.State, refused, [.. node.Path, units]));
            }
        }
        Require((seen.Count, edges, accepted) == (history ? (6, 42, 12) : (3, 21, 6)));
        return null;
    }

    static void Mutations(Engine engine)
    {
        foreach (var fault in Enum.GetValues<Fault>())
        {
            bool happy = !Happy(engine, fault);
            bool state = Search(engine, fault, false, false) != null;
            bool plans = Search(engine, fault, true, false) != null;
            var trace = Search(engine, fault, true, true);
            Require(happy == (fault is Fault.RejectAll or Fault.Trapped));
            Require(state == (fault is Fault.Guard or Fault.RejectAll or Fault.WrongTarget or Fault.Trapped));
            Require(plans == (fault is not (Fault.None or Fault.AfterReject)));
            Require((trace != null) == (fault != Fault.None));
            string witness = "-";
            if (trace != null)
            {
                var session = Start(engine, fault == Fault.Guard);
                bool rejected = false;
                for (int i = 0; i < trace.Length; i++)
                {
                    int before = session.State;
                    var observed = Observe(fault, before, trace[i], rejected, session.Adjust(trace[i]));
                    Require((observed != Expected(before, trace[i])) == (i == trace.Length - 1));
                    rejected = !observed.Accepted;
                }
                witness = string.Join(",", trace);
            }
            Console.WriteLine($"{engine}\t{fault}\t{happy}\t{state}\t{plans}\t{trace != null}\t{witness}");
        }
    }

    // No real I/O. Only a *known* failure before delivery is retried.
    static void Failures(Engine engine)
    {
        int failed = 0, retried = 0, refused = 0;
        foreach (var prefix in new int[][] { [], [1], [2] })
        foreach (int units in Inputs)
        {
            var committed = Replay(engine, false, prefix);
            int before = committed.State;
            var trial = Replay(engine, false, prefix);
            var plan = trial.Adjust(units);
            Require(plan == Expected(before, units));
            if (!plan.Accepted)
            {
                Require(plan.Calls == 0 && trial.State == before);
                refused++;
                continue;
            }
            // A throw from the simulated receiver leaves the trial advanced.
            // Publishing that session immediately would be a false commit.
            try { FailBeforeSend(plan.Payload); }
            catch (IOException) { failed++; }
            Require(trial.State != before && committed.State == before);
            var retry = committed.Adjust(units);
            Require(plan == retry);
            retried++;
        }
        Require((failed, retried, refused) == (6, 6, 15));
        Console.WriteLine($"{engine}: failure-before-send={failed}, retry={retried}, refused-without-plan={refused}");
        static void FailBeforeSend(int quantity) => throw new IOException($"Not delivered: {quantity}");
    }

    static void Product()
    {
        var ok = Existing.Build(false);
        var graph = ok.Explore(Inputs, maxStates: 3);
        Require(graph.IsComplete && graph.StateCount == 3 && graph.TransitionCount == 21);
        Require(graph.EveryStep((s, u, r) => Existing.Read(r) == Expected(s, u)).Verdict == Satisfied);
        Require(graph.CanReach(s => s == 2).Trace.SequenceEqual([2]));
        Require(graph.CanReach(s => s == 3).Verdict == Violated);
        Require(graph.CanReachFromEveryState(s => s == 0).Verdict == Satisfied);
        var shortRun = ok.Explore(Inputs, maxStates: 2);
        Require(!shortRun.IsComplete && shortRun.CanReach(s => s == 2).Verdict == Inconclusive);

        var broken = Existing.Build(true);
        var full = broken.Explore(Inputs, maxStates: 4);
        var missing = broken.Explore(Inputs.Where(u => u != 1).ToArray(), maxStates: 4);
        var breach = full.CanReach(s => s == 3);
        Require(breach.Verdict == Satisfied && breach.Trace.SequenceEqual([2, 1]));
        Require(missing.IsComplete && missing.CanReach(s => s == 3).Verdict == Violated);
        var protectedStep = Existing.Build(true, invariant: true).Step(2, 1);
        Require(!protectedStep.Accepted && protectedStep.State == 2);
        try
        {
            _ = protectedStep.Effect;
            throw new Exception("Refused effect was available.");
        }
        catch (InvalidOperationException) { }
        var history = ok.Explore(Inputs, false, (_, _, r) => !r.Accepted, maxStates: 6);
        var bad = history.EveryStep((s, u, r) =>
            Observe(Fault.AfterReject, s.State, u, s.Memory, Existing.Read(r)) == Expected(s.State, u));
        Require(history.IsComplete && history.TransitionCount == 42 && bad.Verdict == Violated);
        Require(bad.Trace.SequenceEqual([-3, 1]));
        Console.WriteLine("Immutive: states=3, edges=21, can empty from every state, overflow unreachable.");
        Console.WriteLine("Broken guard: 2,1 reaches overflow. Omit +1: false assurance. Invariant blocks invalid plan.");
        Console.WriteLine("Two-state cutoff: Inconclusive. With last rejection: 42 edges, bad effect at -3,1.");
    }

    // Negative control: executing a fallible action *inside* a transition is
    // different from obtaining a plan and committing later.
    static void CallbackFailure()
    {
        static void Fail() => throw new IOException();
        static void ExpectThrow(Action invoke)
        {
            try { invoke(); }
            catch (IOException) { return; }
            throw new InvalidOperationException("Expected action to fail");
        }

        int state = 0;
        var hand = Hand.Plan(state, 1, false);
        var proposal = Existing.Build(false).Step(state, 1);
        ExpectThrow(() => { Fail(); state = hand.State; });
        ExpectThrow(() => { Fail(); state = proposal.State; });
        Require(state == 0 && hand.State == 1 && proposal.State == 1);

        var fluent = new Fluent(false) { BeforeSend = Fail };
        ExpectThrow(() => fluent.Adjust(1));
        var diagram = Stock.Make(false);
        diagram.BeforeSend = Fail;
        ExpectThrow(() => ((ISession)diagram).Adjust(1));
        Require(fluent.State == 1 && diagram.stateId == Stock.StateId.ROOT);
        Console.WriteLine($"Failure before commit: Hand/Immutive retain {state}. Inside callback: Stateless={fluent.State}, StateSmith={diagram.stateId}.");
    }

    public static bool ReplayGraph(Engine engine) => Search(engine, Fault.None, true, false) == null;

    public static void Run()
    {
        Console.WriteLine("engine\tfault\thappy\tstate\tplans\thistory\tshortest-history-witness");
        foreach (var engine in Enum.GetValues<Engine>()) Mutations(engine);
        foreach (var engine in Enum.GetValues<Engine>()) Failures(engine);
        Product();
        CallbackFailure();
    }
}
