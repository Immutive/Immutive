using System.Diagnostics;
using System.Text.Json;
using static Checks;

Checks.Run();
const int count = 1_000_000;
var rows = Shared<Line>.Create(count, i => new(i switch
{
    count - 1 => 12_000,
    count - 2 => 9_000,
    _ => 100 + i % 8000
}));
var cancel = rows.SetItem(count - 1, new(12000, true));
var minor = rows.SetItem(100, new(-500));
var audit = Sales.CaptureReview(rows, 10_000, 24);
var total = Sales.CaptureTotal(rows, 32);
var sum = total.Update(cancel, out var work);
Require(sum.Value == Sales.Total(cancel));
Console.WriteLine($"Total: {total.Value} -> {sum.Value}, {sum.Bytes} B, {work.Evaluations} projections");
Console.WriteLine($"Review: certified interval [{audit.Min},{audit.Max}] for the initial 10,000");
var report = new List<object>();
foreach (var (edit, data) in new[] { ("unchanged", rows), ("cancel", cancel), ("refund", minor),
    ("tie", rows.SetItem(count - 2, new(12_000))), ("both", cancel.SetItem(1, new(11_000))) })
{
    int expected = Sales.Largest(data);
    var seen = new List<object>();
    foreach (int k in new[] { 8999, 9000, 10000, 11000, 11999, 12000 })
    {
        var result = audit.Update(data, k, out var w);
        Require(result.Value == Sales.Review(data, k));
        seen.Add(new { limit = k, result.Value, result.Min, result.Max, w.Evaluations, w.Rebuilt });
    }
    var outcomes = new List<object>();
    foreach (int cap in new[] {32, 128, 512, 4096, 24576})
    {
        var a = Sales.CaptureLargest(rows, cap);
        var b = a.Update(data, out var w);
        Require(b.Value == expected && a.Value == 12000 && b.Bytes <= cap);
        outcomes.Add(new { cap, b.Bytes, b.Value, b.Plan, w.Evaluations, w.Nodes });
    }
    report.Add(new { edit, seen, outcomes });
}
if (args is ["--write", var path]) File.WriteAllText(path, JsonSerializer.Serialize(report));

Console.WriteLine("budget  held   build-ms  build-B   cancel-eval   nodes   edit-ns  edit-B  refund-eval  refund-ns");
foreach (int cap in new[] {32, 128, 512, 4096, 24576})
{
    var a = Sales.CaptureLargest(rows, cap);
    var build = Measure(() => Sales.CaptureLargest(rows, cap).Value, 12000, 1);
    a.Update(cancel, out var ww);
    a.Update(minor, out var wm);
    var x = Measure(() => a.Update(cancel).Value, 9000, Reps(ww.Evaluations));
    var y = Measure(() => a.Update(minor).Value, 12000, Reps(wm.Evaluations));
    Require(a.Bytes == build.bytes + 32 && x.bytes <= build.bytes && y.bytes <= build.bytes);
    Console.WriteLine($"{cap,6} {a.Bytes,5} {build.ns/1e6,10:F3} {build.bytes,8} {ww.Evaluations,13} {ww.Nodes,7} {x.ns,9} {x.bytes,7} {wm.Evaluations,12} {y.ns,10}");
}
// The flat control and shared index use identical tournament decisions.
foreach (int cap in new[] {4096, 24576})
{
    var flat = Snapshot<Line,int,Sales.LargestPlan>.Flat(rows, cap);
    var shared = Sales.CaptureLargest(rows, cap);
    var copied = Measure(() => flat.CloneAndUpdate(cancel).Value, 9000, 2048);
    var paged = Measure(() => shared.Update(cancel).Value, 9000, 2048);
    var refund = Measure(() => shared.Update(minor).Value, 12000, 2048);
    Console.WriteLine($"Index {cap}: flat {flat.Bytes} B, cancel {copied.ns} ns/{copied.bytes} B; " +
        $"shared {shared.Bytes} B, cancel {paged.ns} ns/{paged.bytes} B, refund {refund.ns} ns/{refund.bytes} B");
}
// Move the runner-up to the other half. The maximum now switches
// subtrees on cancellation. Verify the old snapshot after several branches.
var far = rows.SetItem(count - 2, new(100)).SetItem(0, new(9000));
var farCancel = far.SetItem(count - 1, new(12000, true));
Require(Sales.Largest(farCancel) == 9000);
foreach (int cap in new[] {4096, 24576})
{
    var a = Sales.CaptureLargest(far, cap);
    var cost = Measure(() => a.Update(farCancel).Value, 9000, 2048);
    var b = a.Update(farCancel, out var changed);
    Require(b.Update(far).Value == 12000 && a.Update(minor).Value == 12000);
    Console.WriteLine($"Far runner-up {cap}: {changed.Evaluations} projections, {cost.ns} ns, {cost.bytes} B");
}
var full = Measure(() => Sales.Largest(cancel), 9000, 1);
Console.WriteLine($"Direct LINQ Max: {full.ns} ns / {full.bytes} B");
foreach (var (data, k) in new[] { (rows, 11999), (cancel, 11999), (rows, 12000) })
{
    var r = audit.Update(data, k, out var cost);
    var m = Measure(() => audit.Update(data, k, out _).Value ? 1 : 0, r.Value ? 1 : 0, Reps(cost.Evaluations));
    Console.WriteLine($"Review sameRows={data == rows} limit={k} result={r.Value} eval={cost.Evaluations} retained={Window<Line,Sales.ReviewPlan>.Bytes} B update={m.ns} ns / {m.bytes} B");
}
static int Reps(long n) => n > 500000 ? 1 : n > 1000 ? 128 : 2048;
static (long ns, long bytes) Measure(Func<int> evaluate, int expected, int reps)
{
    var elapsed = new long[7];
    long bytes = 0;
    for (int i = -1; i < elapsed.Length; i++)
    {
        long start = GC.GetAllocatedBytesForCurrentThread();
        long now = Stopwatch.GetTimestamp();
        long sum = 0;
        for (int n = 0; n < reps; n++) sum += evaluate();
        long ns = (long)Stopwatch.GetElapsedTime(now).TotalNanoseconds;
        bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Require(sum == (long)expected * reps);
        if (i >= 0) elapsed[i] = ns / reps;
    }
    Array.Sort(elapsed);
    return (elapsed[3], bytes / reps);
}
