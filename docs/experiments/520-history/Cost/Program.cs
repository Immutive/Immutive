using System.Diagnostics;
using Immutive.StateMachines;

const int cycles = 50_000, samples = 12;
var values = Enumerable.Range(0, 3 * cycles + 1).Select(i => new Snapshot(i)).ToArray();
(string Name, Func<Snapshot[], int, long> Run)[] cases =
    [("history", Api), ("array-copy", Copy), ("single-owner-list", Mutable)];
int[][] orders = [[0, 1, 2], [2, 1, 0], [1, 2, 0], [0, 2, 1], [2, 0, 1], [1, 0, 2]];

Console.WriteLine("depth,case,attempts,median_ns,min_ns,max_ns,median_bytes,paired_ns_vs_copy,checksum");
foreach (var depth in new[] { 20, 80 })
{
    // Each cycle publishes five changes, ending at the third input. Undo visits prior third inputs.
    int attempts = 6 * cycles + depth;
    long expected = 3 * (cycles - depth);
    for (int n = 1; n <= cycles; n++)
        expected += Score(3 * n - 3, 3 * n - 1, 3 * n - 2, 3 * n, 5L * n);

    var times = cases.Select(_ => new double[samples]).ToArray();
    var bytes = cases.Select(_ => new double[samples]).ToArray();
    for (int pass = 0; pass < orders.Length + samples; pass++)
    foreach (int k in orders[pass % orders.Length])
    {
        var (name, run) = cases[k];
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        long result = run(values, depth);
        double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (result != expected) throw new Exception($"{name} depth {depth} returned {result}, expected {expected}");
        int sample = pass - orders.Length;
        if (sample < 0) continue;
        times[k][sample] = ns / attempts;
        bytes[k][sample] = (double)allocated / attempts;
    }

    for (int k = 0; k < cases.Length; k++)
    {
        var ns = times[k];
        string ratio = k == 0 ? FormattableString.Invariant($"{Median(ns.Zip(times[1], (a, b) => a / b)):F3}") : "";
        Console.WriteLine(FormattableString.Invariant(
            $"{depth},{cases[k].Name},{attempts},{Median(ns):F2},{ns.Min():F2},{ns.Max():F2},{Median(bytes[k]):F4},{ratio},{expected}"));
    }
}

static double Median(IEnumerable<double> values)
{
    var sorted = values.Order().ToArray();
    return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
}

static long Score(int back, int discarded, int restored, int branch, long revision) =>
    back + 3 * discarded + 5 * restored + 7 * branch + 11 * revision;

static long Api(Snapshot[] values, int depth)
{
    var h = new History<Snapshot>(values[0], depth);
    long sum = 0;
    for (int i = 1; i < values.Length; i += 3)
    {
        var back = h.Record(values[i]).Move(-1)!;
        var discarded = back.Record(values[i + 1]);
        var restored = back.Move(1)!;
        h = restored.Move(-1)!.Record(values[i + 2]);
        sum += Score(back.Current.Id, discarded.Current.Id, restored.Current.Id, h.Current.Id, h.Revision);
    }
    if (h.CanRedo) throw new Exception("Redo survived a branch");
    for (int i = 0; i < depth; i++) h = h.Move(-1)!;
    if (h.CanUndo) throw new Exception("Undo exceeded the limit");
    return sum + h.Current.Id;
}

static long Copy(Snapshot[] values, int depth)
{
    var h = new ArrayHistory(values[0], depth);
    long sum = 0;
    for (int i = 1; i < values.Length; i += 3)
    {
        var back = h.Record(values[i]).Move(-1)!;
        var discarded = back.Record(values[i + 1]);
        var restored = back.Move(1)!;
        h = restored.Move(-1)!.Record(values[i + 2]);
        sum += Score(back.Current.Id, discarded.Current.Id, restored.Current.Id, h.Current.Id, h.Revision);
    }
    if (h.CanRedo) throw new Exception("Redo survived a branch");
    for (int i = 0; i < depth; i++) h = h.Move(-1)!;
    if (h.CanUndo) throw new Exception("Undo exceeded the limit");
    return sum + h.Current.Id;
}

static long Mutable(Snapshot[] values, int depth)
{
    var entries = new List<Snapshot>(depth + 1) { values[0] };
    int index = 0;
    long sum = 0, revision = 0;
    for (int i = 1; i < values.Length; i += 3)
    {
        Record(values[i]);
        var back = Move(-1);
        var discarded = values[i + 1]; // Failed before publication. No candidate history exists.
        var restored = Move(1);
        Move(-1);
        Record(values[i + 2]);
        sum += Score(back.Id, discarded.Id, restored.Id, entries[index].Id, revision);
    }
    if (index + 1 < entries.Count) throw new Exception("Redo survived a branch");
    for (int i = 0; i < depth; i++) Move(-1);
    if (index != 0) throw new Exception("Undo exceeded the limit");
    return sum + entries[index].Id;

    void Record(Snapshot next)
    {
        if (index + 1 < entries.Count) entries.RemoveRange(index + 1, entries.Count - index - 1);
        if (index == depth) entries.RemoveAt(0);
        entries.Add(next);
        index = entries.Count - 1;
        revision++;
    }

    Snapshot Move(int delta)
    {
        if ((delta != -1 || index == 0) && (delta != 1 || index + 1 == entries.Count))
            throw new Exception("Unavailable move");
        revision++;
        return entries[index += delta];
    }
}

sealed record Snapshot(int Id);

sealed class ArrayHistory
{
    private readonly Snapshot[] entries;
    private readonly int index, depth;
    public long Revision { get; }
    public Snapshot Current => entries[index];
    public bool CanUndo => index > 0;
    public bool CanRedo => index + 1 < entries.Length;

    public ArrayHistory(Snapshot initial, int depth) : this([initial], 0, depth, 0)
    {
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentOutOfRangeException.ThrowIfNegative(depth);
    }

    private ArrayHistory(Snapshot[] entries, int index, int depth, long revision) =>
        (this.entries, this.index, this.depth, Revision) = (entries, index, depth, revision);

    public ArrayHistory Record(Snapshot next)
    {
        ArgumentNullException.ThrowIfNull(next);
        int count = Math.Min(depth, index + 1);
        var copy = new Snapshot[count + 1];
        Array.Copy(entries, index + 1 - count, copy, 0, count);
        copy[count] = next;
        return new(copy, count, depth, Revision + 1);
    }

    public ArrayHistory? Move(int delta) => delta == -1 && CanUndo || delta == 1 && CanRedo
        ? new(entries, index + delta, depth, Revision + 1) : null;
}
