using System.Collections.Immutable;
using System.Diagnostics;
using static OrdersDerived;

internal static class Measure
{
    static object? keep;
    // Runs outside the measurement loops also verify the answer against the
    // untouched C# query. Time and allocation of a single operation, not p99.
    static void MeasureOne<T>(string label, int repetitions, Func<T> evaluate)
    {
        T value = evaluate();
        double[] samples = new double[7];
        long bytes = 0;
        for (int run = 0; run < samples.Length; run++)
        {
            long initial = GC.GetAllocatedBytesForCurrentThread();
            long t = Stopwatch.GetTimestamp();
            for (int i = 0; i < repetitions; i++) value = evaluate();
            long elapsed = Stopwatch.GetTimestamp() - t;
            bytes = (GC.GetAllocatedBytesForCurrentThread() - initial) / repetitions;
            samples[run] = elapsed * 1e6 / Stopwatch.Frequency / repetitions;
            keep = value;
        }
        Array.Sort(samples);
        Console.WriteLine($"{label,-28} {samples[3],11:N3} us {bytes,10} B/op");
    }

    public static void Run()
    {
        const int n = 1_000_000;
        Bill yes = Checks.Invoice(7), no = Checks.Invoice(0);
        ImmutableArray<Bill> input = ImmutableArray.CreateRange(Enumerable.Repeat(yes, n));
        var data = Rows<Bill>.From(input);
        var changed = input.SetItem(n-1, no);
        Console.WriteLine($"N={n}. Median of 7 batches, per operation. Allocations on calling thread.");
        MeasureOne("Prepare shared pages", 20, () => Rows<Bill>.From(input));
        MeasureOne("ImmutableArray.SetItem", 1, () => input.SetItem(n-1, no));
        MeasureOne("Paged Set", 500, () => data.Set(n-1, no));
        MeasureOne("Count on edited array", 2, () => Orders.Cases(changed));
        MeasureOne("Any on edited array", 10000, () => Orders.Hold(changed));
        var counted = Cases.Capture(data);
        MeasureOne("Paged Set + Count", 500, () => counted.Set(n-1, no));
        Checks.Require(counted.Set(n-1, no).Count == Orders.Cases(changed));
        foreach (var mode in Enum.GetValues<Memory>())
        {
            var state = Hold.Capture(data, mode);
            var next = state.Set(n-1, no);
            Checks.Require(next.Answer == Orders.Hold(changed));
            Console.WriteLine($"{mode} dense: capture {state.Reads}, edit {next.Classified} classified + {next.Reads} reread, {next.Possible}");
            MeasureOne("Capture " + mode, mode is Memory.Answer or Memory.First ? 2000 : 1, () => Hold.Capture(data, mode));
            MeasureOne("Paged Set + " + mode, 500, () => state.Set(n-1, no));
        }

        input = ImmutableArray.CreateRange(Enumerable.Repeat(no, n)).SetItem(0, yes);
        changed = input.SetItem(0, no);
        data = Rows<Bill>.From(input);
        MeasureOne("Any after last hit lost", 2, () => Orders.Hold(changed));
        foreach (var mode in Enum.GetValues<Memory>())
        {
            var state = Hold.Capture(data, mode);
            var next = state.Set(0, no);
            Checks.Require(next.Answer == Orders.Hold(changed));
            Console.WriteLine($"{mode} sparse: capture {state.Reads}, edit {next.Classified} classified + {next.Reads} reread, {next.Possible}");
            MeasureOne("Lose only hit " + mode, next.Reads == 0 ? 500 : 1, () => state.Set(0, no));
        }

        // At the last row the prefix already determines the exact count.
        // One position earlier, only First can locate the unexamined suffix.
        foreach (int position in new[]{n-1,n-2})
        foreach (var mode in new[] { Memory.Answer, Memory.First })
        {
            var state = Hold.Capture(changed.SetItem(position, yes), mode);
            var next = state.Set(position, no);
            int expected = position == n-1 ? 0 : mode == Memory.First ? 1 : n-1;
            Checks.Require(!next.Answer && next.Reads == expected, $"Expected {expected}, got {next.Reads}");
            Console.WriteLine($"{mode} lost row {position+1}: capture {state.Reads}, edit {next.Classified} classified + {next.Reads} reread.");
        }
        var stateWithBudget = Escalate.Capture(Rows<Bill>.From(ImmutableArray.CreateRange(Enumerable.Repeat(yes, 512))), Memory.Margin);
        int skipped = 0;
        for (int i = 0; i < 511; i++)
        {
            stateWithBudget = stateWithBudget.Set(i, no);
            if (stateWithBudget.Classified == 0) skipped++;
            Checks.Require(stateWithBudget.Answer == (i < 510));
        }
        Checks.Require(skipped == 510);
        Console.WriteLine($"Slack: {skipped} edits with zero classifications, next edit needs {stateWithBudget.Reads} additional rows.");
        GC.KeepAlive(keep);
    }
}
