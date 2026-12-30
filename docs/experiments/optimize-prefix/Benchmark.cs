using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using Immutive.ValueCollections;

static class Benchmark
{
    enum Case { Linq, Prefix, Signed, Both, Hand }
    readonly record struct Edit(int Index, long Value, long Expected);
    readonly record struct Sample(double StartNs, long StartBytes, double EditNs, double EditBytes, int Scans);

    public static void Run()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Console.WriteLine("list,workload,n,edits,batch,case,seed_ns,seed_B,edit_ns,edit_B,rescans");
        foreach (var make in new Func<long[], IImmutableList<long>>[]
        {
            a => ImmutableList.CreateRange(a), a => new ValueList<long>(a)
        })
        {
            Trial(make([1, 2, 3, 4]), 512, false, 0); // Warm up each path without printing.
            Trial(make([1]), 8192, false, 7);
            Trial(make(Enumerable.Range(0, 4096).Select(i => (long)(i % 31 - 15)).ToArray()), 128, false, 7);
            Trial(make([long.MaxValue, -8, 0, 2]), 8192, true, 7);
            Trial(make(Enumerable.Range(0, 1_000_000).Select(i => (long)(i % 31 - 15)).ToArray()), 8, false, 7);
        }
    }

    static void Trial(IImmutableList<long> initial, int count, bool nearLimit, int batches)
    {
        var seed = initial.Sum();
        var rows = initial;
        var edits = new Edit[count];
        for (int k = 0; k < count; k++)
        {
            int index = nearLimit ? 2 : k * 65537 % initial.Count;
            long value = nearLimit ? (k + 1) % 2 : k % 97 - 48;
            rows = rows.SetItem(index, value);
            edits[k] = new(index, value, rows.Sum());
        }
        for (int batch = 0; batch < Math.Max(batches, 1); batch++)
        for (int j = 0; j < 5; j++)
        {
            var method = (Case)((batch + ((batch & 1) == 0 ? j : 4 - j)) % 5);
            var s = Measure(initial, seed, edits, method);
            if (batches > 0)
                Console.WriteLine($"{initial.GetType().Name.Split('`')[0]},{(nearLimit ? "limit" : "ordinary")},{initial.Count},{count},{batch},{method},{s.StartNs:F1},{s.StartBytes},{s.EditNs:F1},{s.EditBytes:F1},{s.Scans}");
        }
    }

    static Sample Measure(IImmutableList<long> rows, long seed, Edit[] edits, Case method)
    {
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        var cursor = method is Case.Linq or Case.Hand ? null : new Cursor<long>((Proof)((int)method - 1));
        var hand = method == Case.Hand ? new Hand() : null;
        long result = cursor?.Observe(rows) ?? hand?.Read(rows) ?? rows.Sum();
        long t1 = Stopwatch.GetTimestamp();
        long b1 = GC.GetAllocatedBytesForCurrentThread();
        if (result != seed) throw new Exception("Bad seed");
        int scans = 0;
        long t2 = Stopwatch.GetTimestamp();
        foreach (var edit in edits)
        {
            if (cursor != null)
            {
                rows = cursor.Edit(rows, Kind.Set, edit.Index, edit.Value, out result);
                if (cursor.Route != Route.Delta) scans++;
            }
            else if (hand != null)
            {
                rows = hand.Replace(rows, edit.Index, edit.Value, out result, out var full);
                if (full) scans++;
            }
            else
            {
                rows = rows.SetItem(edit.Index, edit.Value);
                result = rows.Sum();
                scans++;
            }
            if (result != edit.Expected) throw new Exception("Mismatch after replacement");
        }
        long t3 = Stopwatch.GetTimestamp();
        long b2 = GC.GetAllocatedBytesForCurrentThread();
        return new(Stopwatch.GetElapsedTime(t0, t1).TotalNanoseconds, b1 - b0,
            Stopwatch.GetElapsedTime(t2, t3).TotalNanoseconds / edits.Length, (b2 - b1) / (double)edits.Length, scans);
    }

    // Independent handwritten long-specific replacement path with a weak source and checked fallback.
    sealed class Hand
    {
        readonly WeakReference<IImmutableList<long>> source = new(null!);
        Int128 negative, positive;

        public long Read(IImmutableList<long> rows)
        {
            long sum = 0;
            Int128 below = 0;
            foreach (long value in rows)
            {
                sum = checked(sum + value);
                if (value < 0) below += value;
            }
            negative = below;
            positive = sum - below;
            source.SetTarget(rows);
            return sum;
        }

        public IImmutableList<long> Replace(IImmutableList<long> rows, int index, long value,
            out long total, out bool full)
        {
            var next = rows.SetItem(index, value);
            if (source.TryGetTarget(out var prior) && ReferenceEquals(rows, prior))
            {
                long old = rows[index];
                Int128 below = negative - Math.Min(old, 0L) + Math.Min(value, 0L);
                Int128 above = positive - Math.Max(old, 0L) + Math.Max(value, 0L);
                if (below >= long.MinValue && above <= long.MaxValue)
                {
                    negative = below;
                    positive = above;
                    source.SetTarget(next);
                    total = (long)(below + above);
                    full = false;
                    return next;
                }
            }
            total = Read(next);
            full = true;
            return next;
        }
    }
}
