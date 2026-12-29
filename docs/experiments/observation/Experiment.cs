using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class Experiment
{
    static int sink;
    static void Measure(string name, int n, Func<int, int> run)
    {
        int Batch()
        {
            int total = 0;
            for (int i = 0; i < n; i++) total = unchecked(total + run(i));
            return total;
        }
        int expected = Batch();
        var samples = new (double Ns, double Bytes)[5];
        for (int i = 0; i < samples.Length; i++)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            long timestamp = Stopwatch.GetTimestamp();
            int result = Batch();
            double ns = Stopwatch.GetElapsedTime(timestamp).TotalNanoseconds;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
            Require(result == expected);
            sink ^= result;
            samples[i] = (ns / n, (double)allocated / n);
        }
        var median = samples.OrderBy(x => x.Ns).ElementAt(2);
        Console.WriteLine($"{name,-33} {median.Ns,12:0.0} ns   {median.Bytes,10:0.0} B   n={n}");
    }

    static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Different observable.");
    }

    public static void Run()
    {
        Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSArchitecture}. " +
            "Median of 5 batches after warmup. Per invocation, thread allocations.");
        Measure("compile dial axis", 1000, _ => Examples.Dial(false).Table.Count);
        Measure("compile stock with sell", 1000, _ => Examples.Inventory(true, false).Table.Count);
        var dial = Examples.Dial(false);
        int[] actions = new int[4096];
        var rng = new Random(334);
        for (int i = 0; i < actions.Length; i++) actions[i] = rng.Next(3);
        int Direct(int start)
        {
            int id = start % 4, views = 0;
            foreach (int action in actions)
            {
                id = (id + action + 1) & 3;
                views += (id % 2 == 0 ? 1 : 0);
            }
            return views;
        }
        int Table(int start)
        {
            int id = dial.Map[start % 4], views = 0;
            foreach (int action in actions)
            {
                id = dial.Table.Move(id, action).Next;
                views += dial.Table.View(id) ? 1 : 0;
            }
            return views;
        }
        for (int i = 0; i < 4; i++) Require(Direct(i) == Table(i));
        Measure("dial 4096 turns direct", 500, Direct);
        Measure("dial 4096 turns derived", 500, Table);

        var seats = Examples.Seats();
        var table = seats.Compile();
        var four = new Window(4, w => !w.Contains(false));
        var next = four.Compile();
        var two = new Window(2, w => w[0] && w[1]);
        var shorter = two.Compile();
        Measure("compile 3", 500, _ => seats.Compile().Count);
        Measure("compile 4", 500, _ => four.Compile().Count);
        Measure("derive 3 -> 4", 500, _ => new Reuse(table, next).Pairs);
        Measure("derive 3 -> 4 + length", 500, _ => new Reuse(table, next, 4).Pairs);
        foreach (int width in new[] { 3, 5, 6, 12 })
        foreach (bool all in new[] { true, false })
        {
            try
            {
                var segments = new Window(width, w => w.Count(true) >= (all ? w.Length : w.Length / 2 + 1)).Compile();
                Console.WriteLine($"width={width} {(all ? "all" : "majority")}: scan={segments.ScannerStates}, " +
                    $"segments={segments.Count}, payload={segments.Count * (segments.Count + 3)} B");
            }
            catch (NotSupportedException e) { Console.WriteLine($"width={width}: {e.Message}"); }
        }
        const int n = 1_000_000, point = n / 2;
        var bits = new bool[n];
        bits[point - 2] = bits[point - 1] = true;
        var row = Row.Build(bits);
        var indexed = Row.Build(bits, table);
        var counted = new Counted(row, seats.Local);
        var open = indexed.Set(point, true);
        Require(!indexed.Found && !counted.Found && open.Found && counted.Set(point, true).Found);
        Require(!indexed[point] && !row[point] && !open.Set(point, false).Found && open.AnyRun(3));
        var changed = row.Set(point, true);
        Require(seats.Local.Scan(changed, out int scan));
        Require(seats.Local.Update(0, row, changed, point, out int local) == 1);
        Console.WriteLine($"1M point edit: scan {scan} predicates, local {local} predicates, " +
            $"index {indexed.Path(point)} (bits, joins), nodes={indexed.Nodes}");
        Console.WriteLine("Build includes the persistent input. Point edits all fork the same original.");
        Measure("build + scan", 3, _ => seats.Local.Scan(Row.Build(bits), out _) ? 1 : 0);
        Measure("build + count", 3, _ => new Counted(Row.Build(bits), seats.Local).Found ? 1 : 0);
        Measure("build + index", 3, _ => Row.Build(bits, table).Found ? 1 : 0);
        Measure("edit + hand-written run", 6, _ => row.Set(point, true).AnyRun(3) ? 1 : 0);
        Measure("edit + scan", 6, _ => seats.Local.Scan(row.Set(point, true), out _) ? 1 : 0);
        Measure("edit + count", 20_000, _ => counted.Set(point, true).Found ? 1 : 0);
        Measure("edit + index", 20_000, _ => indexed.Set(point, true).Found ? 1 : 0);

        // Join two independent rows. An internal match in neither part, a hit across the cut.
        var left = Row.Build(bits.AsSpan(0, point), table);
        var right = Row.Build(bits.AsSpan(point), table).Set(0, true);
        Require(!left.Found && !right.Found && left.Join(right).Found);
        Measure("join + index", 20_000, _ => left.Join(right).Found ? 1 : 0);

        var upgrade = new Reuse(table, next);
        var sized = new Reuse(table, next, 4);
        var downgrade = new Reuse(table, shorter);
        void Query(string name, Row source, Reuse map, Window reference, int width)
        {
            bool expected = reference.Local.Scan(source, out int windows);
            bool actual = source.Ask(map, out int read, out int visits);
            Require(actual == expected && source.AnyRun(width) == expected);
            Console.WriteLine($"{name}: {actual}, old={source.Found}, raw bits={read}, " +
                $"nodes={visits}, scan windows={windows}, pairs={map.Pairs}");
            Measure(name + " reuse", read > 100_000 ? 4 : 10_000,
                _ => source.Ask(map, out _, out _) ? 1 : 0);
            Measure(name + " manual", windows > 100_000 ? 4 : 10_000, _ => source.AnyRun(width) ? 1 : 0);
            Measure(name + " scan", windows > 100_000 ? 4 : 10_000,
                _ => reference.Local.Scan(source, out _) ? 1 : 0);
        }
        Query("no 3 -> 4", indexed, upgrade, four, 4);
        Query("one 3 -> 2", open, downgrade, two, 2);
        Query("one 3 -> 4", open, upgrade, four, 4);
        Query("one 3 -> 4 + length", open, sized, four, 4);
        Query("one 4 -> 4", open.Set(point + 1, true), sized, four, 4);
        // Move the exact same run by one seat. Also make a half that starts and ends with 11.
        var shifted = open.Set(point, false).Set(point - 3, true);
        Query("shifted 3 -> 4", shifted, sized, four, 4);
        var ambiguous = open.Set(0, true).Set(1, true);
        Query("two ends -> 4", ambiguous, upgrade, four, 4);
        Query("two ends -> 4 + length", ambiguous, sized, four, 4);
        for (int i = 0; i < n; i++) bits[i] = i % 4 != 3;
        var dense = Row.Build(bits, table);
        Query("1110 repeated -> 4", dense, sized, four, 4);
        Query("1111 at start -> 4", dense.Set(3, true), sized, four, 4);
        // The writer keeps counts. The reader constructs the question after the data summary.
        var plain = Row.Build(bits);
        var snapshot = Seen4.Read(plain);
        var tracker = new Tracked4(plain);
        var question = Question4.Where(w => !w.Contains(false));
        Require(snapshot == tracker.Seen && !snapshot.Any(question) && tracker.Set(3, true).Seen.Any(question));
        Measure("snapshot 16 bits", 4, _ => Seen4.Read(plain).Bits);
        Measure("snapshot + counts", 4, _ => new Tracked4(plain).Seen.Bits);
        Measure("compile late question", 20_000, _ => Question4.Where(w => !w.Contains(false)).Accepts);
        Measure("all 65536 truth tables", 50, _ =>
        {
            int yes = 0;
            for (int j = 0; j <= ushort.MaxValue; j++) if (snapshot.Any(new((ushort)j))) yes++;
            Require(yes == 61_440); // Exactly 4 distinct patterns, so 2^12 predicates miss all of them.
            return yes;
        });
        Measure("edit + 16 counts", 20_000, _ => tracker.Set(3, true).Seen.Bits);
        Measure("edit + rebuild mask", 4, _ => Seen4.Read(plain.Set(3, true)).Bits);
        Console.WriteLine($"checksum {sink}");
    }
}

// Stronger baseline for this particular predicate, same immutable input and no delegate per window.
internal sealed partial class Row
{
    public bool AnyRun(int width)
    {
        int streak = 0;
        return HasRun(width, ref streak);
    }

    private bool HasRun(int width, ref int streak)
    {
        if (page == null) return left!.HasRun(width, ref streak) || right!.HasRun(width, ref streak);
        foreach (bool bit in page)
        {
            streak = bit ? streak + 1 : 0;
            if (streak >= width) return true;
        }
        return false;
    }
}
