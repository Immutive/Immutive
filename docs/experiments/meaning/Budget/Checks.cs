internal static class Checks
{
    internal static void Require(bool ok)
    {
        if (!ok) throw new Exception("Plan differs from direct evaluation.");
    }

    private static void Reject<E>(Action action) where E : Exception
    {
        try { action(); }
        catch (E) { return; }
        throw new Exception("Missing " + typeof(E).Name);
    }

    public static void Run()
    {
        static Shared<Line> Make(params int[] values) => Shared<Line>.Create(values.Length, i => new(values[i]));
        var empty = Make();
        Reject<InvalidOperationException>(() => Sales.Largest(empty));
        Reject<InvalidOperationException>(() => Sales.Review(empty, 0));
        Reject<InvalidOperationException>(() => Sales.CaptureLargest(empty, 32));
        Reject<InvalidOperationException>(() => Sales.CaptureReview(empty, 0, 32));
        Reject<ArgumentOutOfRangeException>(() => Sales.CaptureTotal(empty, 31));
        Reject<ArgumentOutOfRangeException>(() => Sales.CaptureReview(Make(0), 0, 23));
        Require(Sales.CaptureTotal(empty, 32).Value == 0);

        int checks = 0;
        var rng = new Random(298);
        int Pick() => rng.Next(10) switch { 0 => int.MinValue, 1 => int.MaxValue, _ => rng.Next(-3, 5) };
        foreach (int n in new[] { 1, 2, 31, 32, 33, 63, 64, 65, 97, 129, 173, 225, 239, 257, 961, 2049, 4096, 8193, 11071 })
        foreach (int cap in new[] { 32, 63, 64, 71, 72, 80, 96, 128, 176, 4096 })
        {
            var source = Shared<Line>.Create(n, i => new(Pick()));
            var first = Sales.CaptureLargest(source, cap);
            var max = first;
            var sum = Sales.CaptureTotal(source, cap);
            var review = Sales.CaptureReview(source, 1, cap);
            for (int step = 0; step < 40; step++)
            {
                var old = source;
                int i = rng.Next(n);
                source = (step % 10) switch
                {
                    0 => source,
                    1 => source.SetItem(i, source[i] with { Memo = 42 }),
                    2 => source.SetItem(i, new(Pick())).SetItem(i, new(Pick())),
                    3 => source.SetItem(0, new(int.MinValue)).SetItem(n - 1, new(int.MaxValue, true)),
                    4 => Shared<Line>.Create(n, _ => new(Pick())),
                    5 => source.SetItem(i, new(int.MaxValue)),
                    6 => source.SetItem(i, new(int.MinValue)),
                    7 => source.SetItem(i, new(12345, true)),
                    8 => Shared<Line>.Create(n + 1, _ => new(-17)),
                    _ => Shared<Line>.Create(n, j => old[j])
                };
                int k = (step % 4) switch { 0 => review.Min, 1 => review.Max, _ => Pick() };
                var prev = max;
                max = max.Update(source);
                sum = sum.Update(source);
                review = review.Update(source, k, out _);
                int exact = Sales.Largest(source);
                Require(max.Value == exact && max.Bytes <= cap && sum.Value == Sales.Total(source));
                Require(review.Value == Sales.Review(source, k) && review.Min <= k && k <= review.Max);
                Require(Sales.Review(source, review.Min) == review.Value && Sales.Review(source, review.Max) == review.Value);
                int hits = 0;
                foreach (var line in source)
                {
                    int value = line.Cancelled ? 0 : line.Amount;
                    Require(value <= review.Min || value > review.Max);
                    if (value > k) hits++;
                }
                Require(hits == review.Hits);
                Require(first.Update(source).Value == exact && prev.Update(old).Value == Sales.Largest(old));
                checks++;
            }
        }

        var tied = Make(100, 100, -20);
        var once = tied.SetItem(0, new(-1));
        var twice = once.SetItem(1, new(-9));
        foreach (int cap in new[] {32, 128})
        {
            var a = Sales.CaptureLargest(tied, cap);
            Require(a.Update(once).Value == 100 && a.Update(twice).Value == -1);
            Require(a.Update(once).Update(twice).Value == -1 && a.Update(twice).Update(tied).Value == 100);
        }

        // Removing the closest lower witness leaves a conservative bound.
        var q = Make(10, 20, 50);
        var r = Sales.CaptureReview(q, 22, 24);
        var z = q.SetItem(1, new(13));
        var narrowed = r.Update(z, 23, out var change);
        var again = narrowed.Update(z, 19, out var full);
        Require(change.Evaluations == 2 && narrowed.Min == 20 && full.Rebuilt && again.Min == 13 && again.Value);
        // A second branch must not see bits written by the first. Cross
        // directory, 1 KiB page and partial-leaf boundaries over many edits.
        foreach (int cap in new[] { 4096, 23496, 24576 })
        {
            var start = Shared<Line>.Create(60_001, i => new(i));
            var a = Sales.CaptureLargest(start, cap);
            var b = a;
            var current = start;
            for (int i = 0; i < 64; i++)
            {
                var other = start.SetItem(60_000, new(-1)).SetItem(i * 911, new(65_000 + i));
                current = current.SetItem(60_000 - i, new(-100)).SetItem(i * 811, new(Pick()));
                b = b.Update(current);
                Require(b.Value == Sales.Largest(current) && b.Bytes <= cap);
                Require(a.Update(other).Value == 65_000 + i && a.Update(current).Value == b.Value);
                Require(b.Update(start).Value == 60_000);
                checks++;
            }
        }
        Console.WriteLine($"{checks} transitions + empty, ties, limits, stale-bound fallback and budget checks passed.");
    }
}
