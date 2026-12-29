using System.Runtime.CompilerServices;
using RetryMemory;
using Goals = Retry.Goals;

string folder = args.Single();
Directory.CreateDirectory(folder);
using var csv = File.CreateText(Path.Combine(folder, "verdicts.csv"));
using var summary = File.CreateText(Path.Combine(folder, "summary.txt"));
using var paths = File.CreateText(Path.Combine(folder, "witnesses.txt"));
using var costs = File.CreateText(Path.Combine(folder, "costs.csv"));
csv.WriteLine("job,boundary,states,code,valid");
summary.WriteLine("Job Boundary | valid/6 valid/576 | first result | graphs excluded | full graphs excluded");
costs.WriteLine("measurement,job,boundary,graphs,excluded,iterations,median_us,median_allocated_bytes,checksum");

var print = new Goal<Retry.Print>(new(0), Goals.Send, Goals.Safe, Goals.Complete);
var import = new Goal<Retry.Batch>(new(0), Goals.Import, Goals.Safe, Goals.Complete);
var replace = new Goal<Retry.Snapshot>(new(0), Goals.Replace, Goals.Safe, Goals.Complete);
var machine = Audit("Print", print);
Audit("Import", import);
var overwrite = Audit("Replace", replace);
Audit("ReplaceOnce", replace with { CountExecutions = true });
Check(overwrite.StateCount == 1 && overwrite.Decide(0, Input.Delivery) == new Transition(Decision.Apply, 0)
    && overwrite.Decide(0, Input.Query) == new Transition(Decision.Retry, 0), "Idempotent overwrite");
Check(Unsafe.SizeOf<Transition>() == 2, "Unexpected transition layout");
Check(Synthesis.Find(print, Boundary.Atomic, 1).Status == Status.NoSolutionWithinBound, "One state");
foreach (var limit in new[] { Synthesis.Find(print, Boundary.Atomic, candidateLimit: 1),
                               Synthesis.Find(print, Boundary.Atomic, worldLimit: 1) })
    Check(limit is { Status: Status.Inconclusive, Machine: null, Reason: not null }, "Exhausted budget");
Reject(() => Synthesis.Find(print, Boundary.Atomic, 4));
Reject(() => Synthesis.Find(print, (Boundary)255));
Reject(() => machine.Decide(2, Input.Query));
Reject(() => machine.Decide(0, (Input)255));
Histories();
Measure.Decisions(costs, machine);
Console.WriteLine("Passed exhaustive checks, histories, transition layout, input and budget checks.");

Receiver<T> Audit<T>(string job, Goal<T> goal) where T : struct
{
    Receiver<T>? atomic = null;
    foreach (var boundary in Enum.GetValues<Boundary>())
    {
        var valid = new int[3];
        var tables = new[] { Array.Empty<Transition>(), new Transition[2], new Transition[4] };
        var all = Synthesis.Run(goal, boundary, 2, 582, 4096, (k, code, failure) =>
        {
            var table = tables[k];
            Synthesis.Decode(code, table);
            // Also test each excluded machine without pruning.
            var direct = Proof.Check(goal, boundary, table, 4096);
            Check((failure == null) == (direct == null), "Invalid exclusion");
            if (failure == null) valid[k]++;
            csv.WriteLine($"{job},{boundary},{k},{code},{(failure == null ? 1 : 0)}");
            if (job == "Print" && (boundary == Boundary.Atomic && k == 1 || k == 2 && code == 177))
            {
                paths.Write($"Print {boundary} k={k} code={code} ");
                if (direct == null) paths.WriteLine("valid");
                else
                {
                    var trace = direct.Path.Select((e, i) => (i == direct.Cycle ? "loop: " : "") + e.Name);
                    paths.WriteLine($"{direct.Reason} | {string.Join(" -> ", trace)}");
                }
            }
        });
        var found = Synthesis.Find(goal, boundary, maxStates: 2);
        Check(all.Checked + all.Excluded == 582 && all.Status == found.Status, "Coverage");
        int min = valid[1] > 0 ? 1 : valid[2] > 0 ? 2 : 0;
        int expected = job == "Replace" ? 1 : boundary is Boundary.NoRestart or Boundary.Atomic ? 2 : 0;
        Check(min == expected && (found.Machine?.StateCount ?? 0) == min, "Minimum");
        Check(found.Status == (min == 0 ? Status.NoSolutionWithinBound : Status.Found), "Bounded status");
        int firstCode = found.Checked + found.Excluded - 1 - (min == 2 ? 6 : 0);
        string outcome = min == 0 ? found.Status.ToString() : $"k={min},code={firstCode}";
        summary.WriteLine($"{job} {boundary} | {valid[1]} {valid[2]} | {outcome} | {found.Checked} {found.Excluded} | {all.Checked} {all.Excluded}");
        if (boundary != Boundary.Atomic) continue;
        atomic = found.Machine ?? throw new InvalidOperationException("Atomic");
        for (byte m = 0; m < atomic.StateCount; m++)
        foreach (Input input in Enum.GetValues<Input>())
        {
            var rule = atomic.Decide(m, input);
            summary.WriteLine($"  {m} {input} -> {rule.Decision} {rule.Next}");
        }
        Measure.Search(costs, job, goal, found);
    }
    return atomic!;
}

void Histories()
{
    var empty = machine.Initial;
    var retry = machine.Handle(empty, Input.Query);
    var sent = machine.Handle(retry.Next, Input.Delivery);
    var late = machine.Handle(sent.Next, Input.Delivery);
    Check(retry.Decision == Decision.Retry && retry.Next == empty, "Request loss");
    Check(sent.Decision == Decision.Apply && sent.Next == new Snapshot<Retry.Print>(new(1), 1), "Commit");
    Check(machine.Handle(sent.Next, Input.Query) == new Step<Retry.Print>(Decision.Confirm, sent.Next), "Reply loss");
    Check(late.Decision == Decision.Skip && late.Next == sent.Next, "Delayed delivery");

    // Same visible input and memory, opposite requirements on the suffix.
    void Pair(string label, Snapshot<Retry.Print> zero, Snapshot<Retry.Print> one)
    {
        Check(zero.Memory == one.Memory && zero.Value.Labels == 0 && one.Value.Labels == 1, "Pair");
        var left = machine.Handle(zero, Input.Query);
        var right = machine.Handle(one, Input.Query);
        Check(left.Decision == right.Decision && left.Next.Memory == right.Next.Memory, "Observation");
        paths.WriteLine($"{label} | labels=0 vs 1, memory={zero.Memory}, Query -> {left.Decision} in both");
    }
    Pair("Volatile: lost vs commit + lost reply, restart both", empty, sent.Next with { Memory = 0 });
    Pair("Split: lost vs effect only", empty, sent.Next with { Memory = empty.Memory });
    Pair("Split: memory only vs commit + lost reply", empty with { Memory = sent.Next.Memory }, sent.Next);

    // A two-job illustration, outside the single-job exhaustive search.
    var fresh = machine.Handle(machine.Initial, Input.Delivery);
    Check(fresh.Decision != late.Decision, "Different job needs a distinct key");
    paths.WriteLine($"Identical key, payload and attempt: Query -> Delivery -> Delivery | delayed old needs {late.Decision}, new job needs {fresh.Decision}");
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Reject(Action action)
{
    try { action(); }
    catch (ArgumentOutOfRangeException) { return; }
    throw new InvalidOperationException("Invalid input accepted");
}
