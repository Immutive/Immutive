using System;
using System.Diagnostics;

internal static class Scale
{
    private readonly record struct Edit(int Part, int Delta);

    // Replies promise only OK. Each part lasts at least one minute. No spill.
    // Edits are sorted by part, at most one per part. The open part is absent
    // from the approvals and may be edited at ANY point in their replay.
    public static void Run()
    {
        Step[] show = [new(2, 1, 4), new(3, 4, 7), new(3, 6, 9)];
        Edit[] approved = [new(1, +1), new(2, -1)];
        var timeline = History.Create(0, show);
        var window = Indexed(show, 0, approved, timeline);
        // All three edits together would fit (3+4+2=9), yet 3+4+3 breaks the deadline.
        Require(window == new Interval(1, 2) && timeline.AllowedAt(0) == new Interval(1, 3));
        var adopted = timeline.Change(0, window!.Value.Min, out _)!;
        Require(adopted.Change(1, 4, out _)!.Change(2, 2, out _)!.Final == 7);
        Console.WriteLine($"Intro alone: 1..3, preserving both approvals: {window}");
        Check();
        Measure();
    }

    // Null means the other approvals already conflict. All subsets can be prefixes.
    // At each checkpoint the extreme prefixes are all cuts or all extensions.
    private static Interval? Scan(Step[] parts, int open, Edit[] approvals)
    {
        long earliest = 0, latest = 0, min = 1, max = int.MaxValue;
        int next = 0, original = parts[open].Amount;
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            earliest += part.Amount;
            latest += part.Amount;
            if (next < approvals.Length && approvals[next].Part == i)
            {
                int d = approvals[next++].Delta;
                if ((long)part.Amount + d < 1) return null;
                earliest += Math.Min(0, d);
                latest += Math.Max(0, d);
            }
            if (earliest < part.Min || latest > part.Max) return null;
            if (i < open) continue;
            min = Math.Max(min, original + (part.Min - earliest));
            max = Math.Min(max, original + (part.Max - latest));
        }
        return new((int)min, (int)max);
    }

    // Only inspect edited positions and the open one. The cumulative extension
    // cannot shrink later, nor can the cumulative cut. So the entire suffix must
    // have this much slack. Query an immutable tree or a precomputed flat table.
    private static Interval? Indexed(Step[] parts, int open, Edit[] approvals,
        History? timeline, ReadOnlySpan<Interval> table = default, int prefixShift = 0)
    {
        // A validated change strictly BEFORE all queried positions shifts every
        // relevant elapsed time equally. Its effect is mandatory, not optional.
        Extrema shift = new() { Low = prefixShift, High = prefixShift };
        long min = 1, max = int.MaxValue;
        int original = parts[open].Amount;
        bool inserted = false;
        for (int j = 0; j < approvals.Length || !inserted;)
        {
            int i;
            if (!inserted && (j == approvals.Length || open < approvals[j].Part))
            {
                i = open;
                inserted = true;
            }
            else
            {
                var edit = approvals[j++];
                i = edit.Part;
                if ((long)parts[i].Amount + edit.Delta < 1) return null;
                shift.Add(edit.Delta);
            }
            var bounds = timeline?.AllowedAt(i) ?? table[i];
            long lo = bounds.Min - (long)parts[i].Amount - shift.Low;
            long hi = bounds.Max - (long)parts[i].Amount - shift.High;
            if (lo > 0 || hi < 0) return null;
            if (i < open) continue;
            min = Math.Max(min, original + lo);
            max = Math.Min(max, original + hi);
        }
        return new((int)min, (int)max);
    }

    // On a fixed valid timeline, store the tightest slack at or after each part.
    private static Interval[] Table(Step[] parts)
    {
        var table = new Interval[parts.Length];
        int elapsed = 0;
        foreach (var p in parts) elapsed += p.Amount;
        long lo = long.MinValue, hi = long.MaxValue;
        for (int i = parts.Length - 1; i >= 0; i--)
        {
            var part = parts[i];
            lo = Math.Max(lo, (long)part.Min - elapsed);
            hi = Math.Min(hi, (long)part.Max - elapsed);
            table[i] = new((int)Math.Max(int.MinValue, part.Amount + lo), (int)(part.Amount + hi));
            elapsed -= part.Amount;
        }
        return table;
    }

    private static void Check()
    {
        // Position matters. Shortening the second part cannot move the first deadline.
        Step[] original = [new(2, 1, 2), new(2, 1, 8)];
        Step[] later = [original[0], original[1] with { Amount = 1 }];
        Require(Scan(later, 0, [])?.Max == 2 && Table(original)[0].Max - (-1) == 3);
        var random = new Random(636);
        int answers = 0;
        for (int test = 0; test < 150; test++)
        {
            var parts = new Step[random.Next(2, 7)];
            int elapsed = 0, open = random.Next(parts.Length);
            var edits = new Edit[parts.Length - 1];
            int count = 0, mask = 1 << open;
            for (int i = 0; i < parts.Length; i++)
            {
                int duration = random.Next(1, 5);
                elapsed += duration;
                parts[i] = new Step(duration, elapsed - random.Next(6), elapsed + random.Next(6));
                if (i == open || random.Next(4) == 0) continue;
                edits[count++] = new Edit(i, random.Next(-2, 3));
                mask |= 1 << i;
            }
            Array.Resize(ref edits, count);
            var tree = History.Create(0, parts, blockSize: 1);
            var table = Table(parts);
            var expected = Scan(parts, open, edits);
            Require(expected == Indexed(parts, open, edits, tree));
            Require(expected == Indexed(parts, open, edits, null, table));
            // Try every positive candidate through one past the last deadline.
            for (int minutes = 1; minutes <= parts[^1].Max + 1; minutes++)
            {
                bool ok = Replay(parts, open, edits, minutes, mask, 0);
                Require(ok == (expected is { } range && minutes >= range.Min && minutes <= range.Max));
                answers++;
            }
        }
        Console.WriteLine($"All orders, 150 timelines of 2..6 parts, seed 636: {answers} candidates matched");
    }

    private static bool Replay(Step[] parts, int open, Edit[] approvals, int minutes, int mask, int used)
    {
        int elapsed = 0, j = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            int duration = parts[i].Amount;
            if ((used & (1 << i)) != 0)
                duration = i == open ? minutes : duration + approvals[j].Delta;
            if (i != open && (mask & (1 << i)) != 0) j++;
            elapsed += duration;
            if (duration < 1 || elapsed < parts[i].Min || elapsed > parts[i].Max) return false;
        }
        for (int todo = mask & ~used; todo != 0; todo &= todo - 1)
            if (!Replay(parts, open, approvals, minutes, mask, used | (todo & -todo))) return false;
        return true;
    }

    private static void Measure()
    {
        const int n = 65_536, open = n / 2;
        var parts = new Step[n];
        for (int i = 0; i < n; i++)
            parts[i] = new(3, 2 * (i + 1), 4 * (i + 1));
        var timeline = History.Create(0, parts);
        var table = Table(parts);
        foreach (int k in new[] { 8, n / 4 })
        {
            var edits = new Edit[k];
            for (int j = 0; j < k; j++) edits[j] = new(j * (n / k) + 1, j % 2 == 0 ? 1 : -1);
            var expected = Scan(parts, open, edits);
            Require(expected.HasValue);
            Console.WriteLine($"Window n={n}, k={k}, prepared snapshots, median ns/query and allocated B/query");
            Time("scan", 64, () => Scan(parts, open, edits));
            Time("tree", k == 8 ? 8192 : 4, () => Indexed(parts, open, edits, timeline));
            Time("table", k == 8 ? 131072 : 128, () => Indexed(parts, open, edits, null, table));

            if (k == 8)
            {
                // Durations for the new valid script are given. Include index maintenance.
                var revised = (Step[])parts.Clone();
                revised[0] = revised[0] with { Amount = 4 };
                var previous = expected;
                expected = Scan(revised, open, edits);
                Require(expected.HasValue && expected != previous);
                Time("edit + tree", 4096, () => Indexed(revised, open, edits, timeline.Change(0, 4, out _)!));
                Time("rebuild + table", 32, () => Indexed(revised, open, edits, null, Table(revised)));
                Time("prefix + table", 131072, () => Indexed(revised, open, edits, null, table, prefixShift: 1));
            }

            void Time(string name, int count, Func<Interval?> query)
            {
                var samples = new double[5];
                long bytes = 0;
                for (int trial = -1; trial < samples.Length; trial++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    for (int r = 0; r < count; r++) Require(query() == expected);
                    if (trial < 0) continue;
                    samples[trial] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / count;
                    bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                }
                Array.Sort(samples);
                Console.WriteLine($"  {name,-15} {samples[2],10:F0} ns, {bytes / (count * samples.Length)} B");
            }
        }
    }

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Approval window mismatch");
    }
}
