using FactorySimulator;
using System.Diagnostics;
using System.Globalization;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var equipment = new Cell("Machines", 1, "");
var speed = new Cell("Rates", 1, "Speed");
var other = new Cell("Rates", 3, "Speed");
void Require(bool ok, string what)
{
    if (!ok) throw new InvalidOperationException(what);
}

foreach (bool fast in new[] { false, true })
{
    Editor.Fast = fast;
    var editor = new Editor(Workload.Create(4, 2));
    editor.Set(speed, "98.00");
    editor.Set(other, "bad");
    Require(editor.Apply(equipment) && editor.Held && editor.Pending.Count == 1 &&
            editor.Read(other) == "bad" && editor.Pending[other].Kind == "Input" &&
            editor.Committed.Rates.Single(r => r.Id == 1).Speed == 98m &&
            editor.Committed.Rates.Single(r => r.Id == 3).Speed == 110m, "preserve outside input");
    Require(editor.Undo() && editor.Pending.Count == 2 && editor.Redo() && editor.Pending.Count == 1,
            "partial history");
    editor.Cancel();
    editor.MoveStep(2, -1);
    Require(editor.Apply(new("Lines", 1, "")) && !editor.Dirty &&
            editor.Committed.Steps.Select(s => s.Id).SequenceEqual([2,1]), "child order");
    editor.Set(new("Shifts", 1, "End"), "1111");
    editor.Set(new("Rates", 1, "Speed"), "95");
    Require(editor.Apply(new("Shifts", 1, "")) && editor.Committed.Shifts.Single().End == 1111 &&
            editor.Committed.Rates.Single(r => r.Id == 1).Speed == 98 && editor.Pending.Count == 1 &&
            editor.Pending.ContainsKey(speed), "same key, other table");
    editor.Remove("Rates", 1);
    Require(!editor.Apply(equipment) && editor.Conflicts.Count != 0 &&
            editor.Committed.Rates.Single(r => r.Id == 1).Speed == 98, "required speed");
    Require(editor.Undo(), "undo");
    editor.Remove("Rates", 2);
    Require(!editor.CanRedo && editor.Apply(equipment) && editor.Committed.Rates.Length == 7 &&
            editor.Committed.Rates.All(r => r.Id != 2), "pending deletion");
    int key = editor.Add("Rates", 1);
    Require(editor.Apply(equipment) && editor.Committed.Rates.Length == 8 &&
            editor.Committed.Rates.Single(r => r.Id == key).Product == "P2", "pending addition");
    Console.WriteLine($"PASS fast={fast} spelling, held, order, same-key, conflict, undo, redo, branch, delete, add");
}

foreach (int mutant in new[] { 1, 2 })
{
    var e = new Editor(Workload.Create(4, 2));
    e.Remove("Rates", 2);
    if (mutant == 2)
    {
        Require(e.Apply(equipment), "remove before adding");
        e.Add("Rates", 1);
    }
    Editor.Wrong = mutant;
    bool accepted = e.Apply(equipment);
    Editor.Wrong = 0;
    Require(accepted && e.Dirty && e.Working.Rates.Length != e.Committed.Rates.Length, "false success");
    Console.WriteLine($"MUTANT map={(mutant == 1 ? "working" : "committed")} for both sides: accepted={accepted} expected={e.Working.Rates.Length} actual={e.Committed.Rates.Length}");
}

Console.WriteLine("machines products changes method round paste_ms pending1_ms apply_ms pending2_ms total_ms allocated_B");
foreach (var (m, p) in new[] { (2,2), (8,2), (16,4), (32,8), (128,2), (256,16), (1024,4) })
{
    int k = Math.Min(m,8);
    int[] rows = [.. Enumerable.Range(0, k).Select(i => p*i + 1).Reverse()];
    string paste = string.Join('\n', Enumerable.Repeat("A\t98", k));
    var original = Workload.Create(m, p);
    for (int round = -1; round < 6; round++)
    {
        Editor? baseline = null;
        for (int run = 0; run < 2; run++)
        {
            Editor.Fast = (round + run) % 2 != 0;
            var e = new Editor(original);
            long startBytes = GC.GetAllocatedBytesForCurrentThread();
            long a = Stopwatch.GetTimestamp();
            bool staged = e.Paste(rows, false, paste, e.Revision);
            long b = Stopwatch.GetTimestamp();
            var pending = e.Pending;
            long c = Stopwatch.GetTimestamp();
            bool applied = e.Apply(equipment);
            long d = Stopwatch.GetTimestamp();
            var remaining = e.Pending;
            long f = Stopwatch.GetTimestamp();
            long delta = GC.GetAllocatedBytesForCurrentThread() - startBytes;
            Require(staged && applied && !e.Held && pending.Count == k && remaining.Count == k-1 &&
                    pending.ContainsKey(speed) && !remaining.ContainsKey(speed) &&
                    e.Committed.Rates.Single(r => r.Id == 1).Speed == 98 &&
                    e.Committed.Rates.Single(r => r.Id == p+1).Speed == 110 &&
                    e.Preview.Output == (m*50-k)*480m &&
                    Factory.Calculate(e.Committed).Output == (m*50-2)*480m, "independent multi-row");
            if (baseline is not null)
                Require(Documents.Export(e.Committed) == Documents.Export(baseline.Committed) &&
                        Documents.Export(e.Working) == Documents.Export(baseline.Working) &&
                        e.Pending.SequenceEqual(baseline.Pending) && e.Problems.SequenceEqual(baseline.Problems) &&
                        e.Conflicts.SequenceEqual(baseline.Conflicts), "pair");
            baseline = e;
            double Ms(long lo, long hi) => Stopwatch.GetElapsedTime(lo,hi).TotalMilliseconds;
            if (round >= 0)
                Console.WriteLine($"{m} {p} {k} {(Editor.Fast ? "set" : "scan")} {round} {Ms(a,b):F5} {Ms(b,c):F5} {Ms(c,d):F5} {Ms(d,f):F5} {Ms(a,f):F5} {delta}");
        }
    }
}
