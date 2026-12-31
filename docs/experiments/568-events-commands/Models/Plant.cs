using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Verification.Verdict;

namespace Trial;

// Compose the real DriveControl.Machine with explicit environmental steps.
// Two monotone start tickets, one start and at most one stop per ticket.
// Each of the four slots is distinct. Issuance order is S1,T1,S2,T2, allowing gaps.
internal static class Plant
{
    private enum Slot : byte { None, Queued, Executing, Reply, Answered, Lost, Suppressed }
    private enum What { Start1, Start2, Restart1, Restart2, Emergency, Reset1, Take, Apply, Deliver, Lose }
    private enum Defect { None, IgnoreIdleStop, IgnoreTicket, IgnoreStopTicket, IgnoreTrip }
    private readonly record struct Move(What Op, int Index = -1)
    {
        public override string ToString() => Index < 0 ? Op.ToString() :
            $"{Op}({Command(Index).Motion}{Command(Index).Ticket})";
    }
    private readonly record struct World(Drive Host, Slot S1, Slot T1, Slot S2, Slot T2,
        int Active, int StoppedThrough, bool Tripped, bool WrongAck)
    {
        public Slot At(int i) => i switch
        {
            0 => S1, 1 => T1, 2 => S2, 3 => T2, _ => throw new ArgumentOutOfRangeException(nameof(i))
        };
        public World Put(int i, Slot slot) => i switch
        {
            0 => this with { S1 = slot }, 1 => this with { T1 = slot },
            2 => this with { S2 = slot }, 3 => this with { T2 = slot },
            _ => throw new ArgumentOutOfRangeException(nameof(i))
        };
    }
    private sealed record Options(bool Fence = true, int Workers = 2, bool Loss = false,
        bool FreezeStart1 = false, Defect Bug = Defect.None, bool OmitApply = false);
    private static MotorCommand Command(int index) => new(index % 2 == 0 ? Motion.Start : Motion.Stop, index / 2 + 1);

    private static Move[] Alphabet(Options o)
    {
        var actions = new List<Move> { new(What.Start1), new(What.Start2), new(What.Emergency),
            new(What.Restart1), new(What.Restart2), new(What.Reset1), new(What.Take) };
        for (int i = 0; i < 4; ++i)
        {
            if (!o.OmitApply) actions.Add(new(What.Apply, i));
            actions.Add(new(What.Deliver, i));
            if (o.Loss) actions.Add(new(What.Lose, i));
        }
        return actions.ToArray();
    }

    private static World Input(World w, Signal input, Options o)
    {
        // The observer remembers the emergency independently of the implementation.
        if (input is Emergency)
        {
            w = w with { Tripped = true };
            if (o.Bug == Defect.IgnoreIdleStop && w.Host.Mode == Mode.Idle) return w;
        }
        var actual = DriveControl.Machine.Step(w.Host, input);
        if (o.Bug == Defect.IgnoreTicket && input is Started && w.Host.Mode == Mode.Starting)
            actual = DriveControl.Machine.Step(w.Host, new Started(w.Host.Ticket));
        if (o.Bug == Defect.IgnoreStopTicket && input is Stopped && w.Host.Mode == Mode.Stopping)
            actual = DriveControl.Machine.Step(w.Host, new Stopped(w.Host.Ticket));
        if (o.Bug == Defect.IgnoreTrip && input is Reset && w.Host.Mode == Mode.Latched)
            actual = DriveControl.Machine.Step(w.Host, new Reset(w.Host.Trip));
        if (!actual.Accepted)
        {
            if (actual.State != w.Host || !actual.Commands.IsEmpty) throw new Exception("Refusal changed state");
            return w;
        }
        if (input is Started ack && ack.Ticket != w.Host.Ticket ||
            input is Stopped stop && stop.Ticket != w.Host.Ticket ||
            input is Reset clear && clear.Trip != w.Host.Trip ||
            input is StartRequested request && request.Trip != w.Host.Trip)
            w = w with { WrongAck = true };
        if (input is Reset) w = w with { Tripped = false };
        foreach (var command in actual.Commands)
        {
            int index = (command.Ticket - 1) * 2 + (command.Motion == Motion.Start ? 0 : 1);
            if (Command(index) != command || w.At(index) != Slot.None || command.Ticket != actual.State.Ticket)
                throw new Exception("Duplicate or invalid command");
            for (int i = index + 1; i < 4; ++i)
                if (w.At(i) != Slot.None) throw new Exception("Unexpected issue order");
            w = w.Put(index, Slot.Queued);
        }
        return w with { Host = actual.State };
    }

    // A disabled action stutters. Every enabled action is offered at each node.
    private static World Next(World w, Move move, Options o)
    {
        switch (move.Op)
        {
            case What.Start1: return Input(w, new StartRequested(1), o);
            case What.Start2: return Input(w, new StartRequested(2), o);
            case What.Restart1: return Input(w, new StartRequested(1, 1), o);
            case What.Restart2: return Input(w, new StartRequested(2, 1), o);
            // At most two emergency incidents; only the first has a reset in this alphabet.
            case What.Emergency: return w.Host.Trip == 2 ? w : Input(w, new Emergency(), o);
            case What.Reset1: return Input(w, new Reset(1), o);
            case What.Take:
                int busy = 0, first = -1;
                for (int k = 0; k < 4; k++)
                {
                    if (w.At(k) == Slot.Executing) ++busy;
                    if (first == -1 && w.At(k) == Slot.Queued) first = k;
                }
                return busy < o.Workers && first >= 0 ? w.Put(first, Slot.Executing) : w;
        }

        int i = move.Index;
        var command = Command(i);
        bool start = command.Motion == Motion.Start;
        int ticket = command.Ticket;
        switch (move.Op, w.At(i))
        {
            case (What.Apply, Slot.Executing):
                if (i == 0 && o.FreezeStart1) return w;
                // Stop records a monotone cutoff at the receiver. Re-check immediately
                // at application, not just when taking a command off the channel.
                if (start && o.Fence && ticket <= w.StoppedThrough) return w.Put(i, Slot.Suppressed);
                return w.Put(i, Slot.Reply) with
                {
                    Active = start ? ticket : 0,
                    StoppedThrough = start ? w.StoppedThrough : Math.Max(ticket, w.StoppedThrough)
                };
            case (What.Deliver, Slot.Reply or Slot.Answered):
                // An already delivered receipt can be duplicated at any later point.
                return Input(w.Put(i, Slot.Answered), start ? new Started(ticket) : new Stopped(ticket), o);
            case (What.Lose, Slot.Reply): return w.Put(i, Slot.Lost);
            default: return w;
        }
    }

    private static bool HostSafe(World w) => !w.WrongAck &&
        !(w.Tripped && w.Host.Mode is Mode.Starting or Mode.Running);
    private static bool PlantSafe(World w) =>
        (w.Active == 0 || w.Active > w.StoppedThrough) &&
        (w.Host.Mode is not (Mode.Latched or Mode.Idle) || w.Active == 0) &&
        (w.Host.Mode != Mode.Running || w.Active == w.Host.Ticket);

    private static void Check(string name, Options options, Verdict host, Verdict actuator,
        Verdict stopPath, int budget = 100_000)
    {
        World initial = default; // Drive(Idle,0), no queued work and motor off
        if (initial.Host != DriveControl.Machine.Initial) throw new Exception("Wrong initial state");
        var system = new StateMachine<World,Move>(initial,
            (w, a) => Decision<World>.Accept(Next(w, a, options)));
        var graph = system.Explore(Alphabet(options), budget, maxTransitions: 2_000_000);
        var software = graph.Always(HostSafe);
        var physical = graph.Always(PlantSafe);
        var progress = graph.CanReachFromEveryState(w => w.Host.Mode == Mode.Latched);
        Console.WriteLine($"{name}: {graph.StateCount} states, {graph.TransitionCount} steps, closed={graph.IsComplete}, host={software.Verdict}, actuator={physical.Verdict}, stop path={progress.Verdict}");
        foreach (var (label, result) in new[] { ("host", software), ("actuator", physical), ("path", progress) })
        {
            if (result.Verdict != Violated) continue;
            var replay = initial;
            foreach (var a in result.Trace) replay = Next(replay, a, options);
            if (label == "host" && HostSafe(replay) || label == "actuator" && PlantSafe(replay))
                throw new Exception("Counterexample did not replay");
            Console.WriteLine($"  {label}: {string.Join(" -> ", result.Trace)} [{replay.Host}, active={replay.Active}]");
            if (label != "path")
            {
                var repaired = initial;
                foreach (var a in result.Trace) repaired = Next(repaired, a, new Options());
                if (!HostSafe(repaired) || !PlantSafe(repaired)) throw new Exception("Repair failed on witness");
            }
        }
        if (software.Verdict != host || physical.Verdict != actuator || progress.Verdict != stopPath ||
            graph.IsComplete != (host != Inconclusive)) throw new Exception($"Unexpected verdict: {name}");
        if (name == "reference")
        {
            // This is strictly stronger than PlantSafe and intentionally fails.
            var instant = graph.EveryStep((w, a, result) =>
                !(w.Tripped && w.Active == 0 && result.State.Active != 0));
            if (instant.Verdict != Violated) throw new Exception("Missed post-emergency application");
            Console.WriteLine($"  Immediate inhibition is false: {string.Join(" -> ", instant.Trace)}");
        }
        if (name == "reference" && graph.CanReach(w =>
            w.Host.Mode == Mode.Latched && w.S1 == Slot.Executing).Verdict != Satisfied)
            throw new Exception("Missing overlap");
    }

    public static void Run()
    {
        Check("reference", new(), Satisfied, Satisfied, Satisfied);
        Check("ignore idle emergency", new(Bug: Defect.IgnoreIdleStop), Violated, Satisfied, Violated);
        Check("ignore ticket", new(Bug: Defect.IgnoreTicket), Violated, Violated, Satisfied);
        Check("ignore stop ticket", new(Bug: Defect.IgnoreStopTicket), Violated, Violated, Satisfied);
        Check("ignore trip", new(Bug: Defect.IgnoreTrip), Violated, Satisfied, Violated);
        Check("no receiver cutoff", new(Fence: false), Satisfied, Violated, Satisfied);
        Check("one blocked worker", new(Workers: 1, FreezeStart1: true), Satisfied, Satisfied, Violated);
        Check("two workers, first start blocked", new(FreezeStart1: true), Satisfied, Satisfied, Satisfied);
        Check("lost receipts", new(Loss: true), Satisfied, Satisfied, Violated);
        Check("budget=2", new(), Inconclusive, Inconclusive, Inconclusive, 2);
        Check("inadequate alphabet, no application", new(Fence: false, OmitApply: true), Satisfied, Satisfied, Violated);
    }
}
