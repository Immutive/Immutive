using System.Collections.Immutable;
using System.Diagnostics;
using static Guard;

internal static class Bench
{
    private static int sink;

    private static void Measure(string task, int iterations, Func<int,int> run)
    {
        int value = 0;
        for (int i = 0; i < Math.Min(100,iterations); i++) value ^= run(i);
        var time = new double[7];
        var allocated = new double[7];
        for (int batch = 0; batch < time.Length; batch++)
        {
            long start = Stopwatch.GetTimestamp();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < iterations; i++) value ^= run(i);
            allocated[batch] = (GC.GetAllocatedBytesForCurrentThread() - bytes) / (double)iterations;
            time[batch] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / iterations;
        }
        Volatile.Write(ref sink,value);
        Array.Sort(time);
        Array.Sort(allocated);
        Console.WriteLine($"{task,-27} {time[3],14:N1} ns {allocated[3],9:F1} B/op");
    }

    public static void Run()
    {
        const int edits = 2048;
        foreach (int n in new[]{16,1_000_000})
        {
            // Only the first line is eligible. The last becomes a second match.
            // Casting to an immutable list is setup common to both approaches.
            var input = Enumerable.Repeat(new Line(20_000,2,false,0),n).ToImmutableList()
                .SetItem(0,new(20_000,2,true,0));
            int replace = n-1;
            var changed = input[replace] with { Flag = true };
            int full = n > 1000 ? 1 : edits;
            var count = Derived.CountDirect(input);
            var sum = Derived.SumDirect(input);
            var any = Derived.AnyDirect(input);
            var first = Derived.FirstAnyDirect(input);
            var removed = changed with { Flag = false };
            Require(!first.SetItem(0,removed).Value && first.SetItem(replace,changed).SetItem(0,removed).Value);
            Require(count.SetItem(replace,changed).Value == 2);
            Require(sum.SetItem(replace,changed).Value == 40_000);
            Require(any.SetItem(replace,changed).Value);

            Console.WriteLine($"ImmutableList {n} lines, one edit, first hit at 0");
            Measure("SetItem only",edits,_ => input.SetItem(replace,changed).Count);
            Measure("Count baseline",full,_ => Rules.CountDirect(input));
            Measure("Count capture",full,_ => Derived.CountDirect(input).Value);
            Measure("Count read",edits,_ => count.Value);
            Measure("Count edit + LINQ",full,_ => Rules.CountDirect(input.SetItem(replace,changed)));
            Measure("Count edit + foreach",full,_ => Rules.CountLoop(input.SetItem(replace,changed)));
            Measure("Count edit + delta",edits,_ => count.SetItem(replace,changed).Value);
            Measure("Sum edit + LINQ",full,_ => Rules.SumDirect(input.SetItem(replace,changed)));
            Measure("Sum edit + delta",edits,_ => sum.SetItem(replace,changed).Value);
            Measure("Any baseline",edits,_ => Rules.AnyDirect(input) ? 1 : 0);
            Measure("Any capture",full,_ => Derived.AnyDirect(input).Value ? 1 : 0);
            Measure("Any edit + LINQ",edits,_ => Rules.AnyDirect(input.SetItem(replace,changed)) ? 1 : 0);
            Measure("Any edit + delta",edits,_ => any.SetItem(replace,changed).Value ? 1 : 0);
            Measure("Any capture witness",edits,_ => Derived.FirstAnyDirect(input).Value ? 1 : 0);
            Measure("Any edit + witness",edits,_ => first.SetItem(replace,changed).Value ? 1 : 0);
            Measure("Any erase + LINQ",full,_ => Rules.AnyDirect(input.SetItem(0,removed)) ? 1 : 0);
            Measure("Any erase + delta",edits,_ => any.SetItem(0,removed).Value ? 1 : 0);
            Measure("Any erase + witness",full,_ => first.SetItem(0,removed).Value ? 1 : 0);

            // Run the same alternating replacements on the previous result in both cases.
            var baseline = input;
            bool enabled = false;
            Measure("Chain edit + LINQ",full,_ =>
            {
                enabled = !enabled;
                baseline = baseline.SetItem(replace,enabled ? changed : removed);
                return Rules.CountDirect(baseline);
            });
            var alternate = input.SetItem(replace,changed);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            using var session = new Session();
            long sessionBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Console.WriteLine($"Cart session object {sessionBytes} B, incl. 3 slots and edit pair, excluding roots.");

            Measure("Cart Count cold miss",Math.Max(2,full),i => Cart.Count(i % 2 == 0 ? input : alternate));
            var current = input;
            Cart.Count(current);
            Measure("Cart Count repeat",edits,_ => Cart.Count(current));
            int before = session.Deltas;
            enabled = false;
            Measure("Cart edit + Count",edits,_ =>
            {
                enabled = !enabled;
                current = Cart.Edit(current,replace,enabled ? changed : removed);
                return Cart.Count(current);
            });
            Require(session.Deltas - before == edits * 7 + 100);
        }
    }
}
