using System.Collections.Immutable;
using System.Diagnostics;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Operations.Device;
using Machine = Immutive.StateMachines.StateMachine<Operations.Device.Station, Operations.Device.Release, Operations.Device.Dispense>;

Blind.Run();
MissingInput.Run();
DomainChecks.Run();
if (!args.Contains("--measure")) return;

Release[] inputs = [new(1, false), new(0, true), new(1, true), new(2, true), new(3, true)];
Console.WriteLine("states,method,p50_us,p95_us,bytes");
foreach (int size in new[] { 10, 1000, 10000 })
{
    var good = new Machine(new(size - 1), Decide);
    var broken = new Machine(new(size - 1), (s, i) =>
        s.Stock == 1 && i == new Release(1, true)
            ? Decision<Station, Dispense>.Accept(new(0), new(2))
            : Decide(s, i));
    foreach (var machine in new[] { good, broken })
    {
        var expected = machine == good ? Verdict.Satisfied : Verdict.Violated;
        var fast = Dense(machine);
        var graph = General(machine);
        if (graph.Verdict != expected || fast.Verdict != expected || !fast.Trace.SequenceEqual(graph.Trace))
            throw new InvalidOperationException("Answers differ");
    }

    foreach (var method in new Func<Machine, CheckResult<Release>>[] { Dense, General })
    {
        for (int i = 0; i < 5; i++) method(good);
        var times = new double[101];
        var allocated = new long[times.Length];
        for (int i = 0; i < times.Length; i++)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            var answer = method(good);
            times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            allocated[i] = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (answer.Verdict != Verdict.Satisfied) throw new InvalidOperationException();
        }
        Array.Sort(times);
        Array.Sort(allocated);
        string label = method == Dense ? "dense" : "general";
        Console.WriteLine(FormattableString.Invariant($"{size},{label},{times[50]:F2},{times[95]:F2},{allocated[50]}"));
    }
}

static bool Safe(Station from, Release command, StepResult<Station, Dispense> plan)
{
    bool enabled = command.GuardClosed && command.Units > 0 && command.Units <= from.Stock;
    return plan.Accepted == enabled && (!enabled ? plan.State == from :
        plan.Effect.Units == command.Units && from.Stock - plan.State.Stock == plan.Effect.Units);
}

CheckResult<Release> General(Machine machine) =>
    machine.Explore(inputs, machine.Initial.Stock + 1).EveryStep(Safe);

// Specialized for nonincreasing stock with known dense integer indices.
// Check in BFS order, retaining only a spanning tree since the question is fixed.
CheckResult<Release> Dense(Machine machine)
{
    int start = machine.Initial.Stock;
    var parent = new (int From, Release Via, bool Seen)[start + 1];
    var queue = new Queue<int>(start + 1);
    parent[start].Seen = true;
    queue.Enqueue(start);
    while (queue.TryDequeue(out int stock))
    {
        var before = new Station(stock);
        foreach (var command in inputs)
        {
            var plan = machine.Step(before, command);
            if (!Safe(before, command, plan))
            {
                var trace = ImmutableArray.CreateBuilder<Release>();
                trace.Add(command);
                for (int i = stock; i != start; i = parent[i].From) trace.Add(parent[i].Via);
                trace.Reverse();
                return new(Verdict.Violated, trace.ToImmutable());
            }
            int next = plan.State.Stock;
            if (parent[next].Seen) continue;
            parent[next] = (stock, command, true);
            queue.Enqueue(next);
        }
    }
    return new(Verdict.Satisfied, []);
}
