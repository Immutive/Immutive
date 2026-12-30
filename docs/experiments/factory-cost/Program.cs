using FactorySimulator;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.WriteLine($"{Environment.Version} {Plan.Found} {Plan.Diagnostics}");
if (args.Contains("--expect-raw"))
{
    if (Plan.Found != Facts.None) throw new Exception("Unexpected plan");
    Checks.Check(d => new Trial(d, Mode.Auto));
    Console.WriteLine("PASS no reviewed source, original path");
    return;
}
if (Plan.Found != Facts.All) throw new Exception("Missing evidence");
(string Name, Mode Mode, Facts Evidence)[] methods = [
    ("full", Mode.Plain, Facts.All), ("identity", Mode.Identity, Facts.All),
    ("exact", Mode.Exact, Facts.All), ("edit", Mode.Auto, Facts.Edits | Facts.Frozen),
    ("derived", Mode.Auto, Facts.All), ("hand", Mode.Hand, Facts.All)];
foreach (var m in methods)
    Checks.Check(d => new Trial(d, m.Mode, m.Evidence));
Console.WriteLine("PASS 6 modes, branched inputs, selection, diagnosis, recovery, paste, undo/redo, cancel and exception");
if (args.Contains("--check")) return;

Console.WriteLine("machines products task method n init_ms init_B edit_ms validate_ms preview_ms build_ms pending_ms total_ms B/edit hits compared skipped activationChecks graphRates minTotal maxTotal");
foreach (var (machines, products, task, count) in new[] {
    (2, 2, "mixed", 64), (32, 8, "shift", 16), (32, 8, "active", 16),
    (32, 8, "mixed", 16), (32, 8, "paste8", 8),
    (32, 128, "shift", 4), (256, 16, "shift", 4), (256, 16, "active", 4) })
{
    var initial = Workload.Create(machines, products);
    Cell price = new("", 0, "Price"), selected = new("Rates", 1, "Speed"),
        unused = new("Rates", 2, "Speed"), end = new("Shifts", 1, "End");
    int[] rows = [.. Enumerable.Range(0, 8).Select(m => m * products + 1)];
    string[] tsv = [string.Join('\n', Enumerable.Repeat("A\t98", 8)), string.Join('\n', Enumerable.Repeat("A\t99", 8))];
    void Change(Trial t, int i)
    {
        if (task == "paste8")
        {
            t.Other(e =>
            {
                if (!e.Paste(rows, false, tsv[i % 2], e.Revision)) throw new Exception("Rejected TSV");
            });
            return;
        }
        var cell = task switch
        {
            "active" => selected, "shift" => end,
            _ => (i % 4) switch { 0 => selected, 1 => price, 2 => unused, _ => end }
        };
        bool first = (task == "mixed" ? i / 4 : i) % 2 == 0;
        t.Set(cell, cell == price ? first ? "35" : "36" :
            cell == end ? first ? "1080" : "1081" : first ? "98" : "99");
    }

    Trial Create(int k) => new(initial, methods[k].Mode, methods[k].Evidence);
    // Cross-check every distinct transition, including the wrap to the first edit.
    var controls = Enumerable.Range(0, methods.Length).Select(Create).ToArray();
    for (int i = 0; i < (task == "mixed" ? 9 : 3); ++i)
    {
        foreach (var t in controls) Change(t, i);
        foreach (var t in controls.Skip(1)) CheckCases.Equal(controls[0].View, t.View);
    }

    var series = methods.Select(_ => new List<double[]>()).ToArray();
    for (int round = 0; round < methods.Length; ++round)
    for (int j = 0; j < methods.Length; ++j)
    {
        int k = (j + round) % methods.Length;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        var begin = Probe.Start();
        var t = Create(k);
        double init = Probe.Elapsed(begin);
        long initialBytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        double edit = 0, validation = 0, preview = 0, build = 0, pending = 0;
        bytes = GC.GetAllocatedBytesForCurrentThread();
        var all = Probe.Start();
        for (int i = 0; i < count; ++i)
        {
            Probe.Reset();
            begin = Probe.Start();
            Change(t, i);
            edit += Probe.Elapsed(begin);
            validation += Probe.Validation;
            preview += Probe.Calculation;
            build += Probe.Construction;
            begin = Probe.Start();
            int changes = t.View.Pending.Count;
            pending += Probe.Elapsed(begin);
            if (t.View.Held || changes == 0 || t.View.Revision != i + 1)
                throw new Exception("Timing did not exercise a valid edit");
        }
        double total = Probe.Elapsed(all);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        series[k].Add([init, initialBytes, edit/count, validation/count, preview/count, build/count,
            pending/count, total/count, (double)allocated/count, t.Hits, t.Compared, t.SkippedChecks,
            t.Lookups, t.RetainedRates]);
    }
    for (int k = 0; k < methods.Length; ++k)
    {
        var runs = series[k];
        var times = runs.Select(r => r[7]);
        var fields = Enumerable.Range(0, runs[0].Length).Select(i => {
            var values = runs.Select(row => row[i]).Order().ToArray();
            if (i >= 9 && values[0] != values[^1]) throw new Exception("Changing work");
            return (values[2] + values[3]) / 2;
        }).Concat([times.Min(), times.Max()]);
        Console.WriteLine($"{machines} {products} {task} {methods[k].Name} {count} " +
            string.Join(" ", fields.Select(x => x.ToString("0.#####"))));
    }
}

namespace FactorySimulator
{
    internal sealed partial class Trial
    {
        internal int RetainedRates => graph?.Lines.SelectMany(l => l.Steps).SelectMany(s => s.Machines)
            .Sum(m => m.Rates.Count) ?? 0;
    }
}
