using Immutive.ValueCollections;

internal static class DomainCases
{
    // Keep every matching entry, including its original representation and position in a tie.
    private static ValueSortedSequence<T> Matches<T>(ValueSortedSequence<T> entries, T key) where T : notnull
    {
        int first = entries.LowerBound(key);
        return entries.Slice(first, entries.UpperBound(key) - first);
    }

    private static void Check(bool ok, string result)
    {
        if (!ok) throw new InvalidOperationException(result);
        Console.WriteLine(result);
    }

    private static bool Rejected(Action invalid)
    {
        try { invalid(); }
        catch (ArgumentException) { return true; }
        return false;
    }

    public static void Run()
    {
        // Order totals. Repeated amounts belong to distinct orders.
        decimal[] totals = [9.99m, 10m, 10.00m, 12.50m];
        var orders = ValueSortedSequence<decimal>.FromSorted(totals);
        totals[1] = 0;
        var atTen = Matches(orders, 10m);
        bool invalid = Rejected(() => orders.SetItem(1, 11m));
        Check(atTen.Count == 2 && atTen.Sum() == 20m && invalid && orders[1] == 10m,
            $"Orders: amount 10 matched {atTen.Count}, sum {atTen.Sum()}, out-of-order edit rejected={invalid}");

        // Distributed logs. Two offsets describe the same instant but carry different local times.
        var utc = new DateTimeOffset(2025, 1, 1, 23, 0, 0, TimeSpan.Zero);
        var nextDay = utc.ToOffset(TimeSpan.FromHours(2));
        var events = ValueSortedSequence<DateTimeOffset>.FromSorted([utc, nextDay, utc.AddSeconds(1)]);
        var simultaneous = Matches(events, utc);
        Check(simultaneous.Count == 2 && simultaneous[0].EqualsExact(utc) &&
              simultaneous[1].EqualsExact(nextDay) && Matches(events, utc.AddTicks(1)).Count == 0,
            $"Logs: {simultaneous.Count} events at one instant, original offsets preserved");

        // Catalog. Use the same comparison policy for ordering, equality and membership.
        var ignoreCase = StringComparer.OrdinalIgnoreCase;
        var catalog = ValueSortedSequence<string>.FromSorted(["A1", "a1", "B2"], ignoreCase, ignoreCase);
        var matches = Matches(catalog, "a1");
        IValueSequence<string> values = catalog;
        IEnumerable<string> items = catalog;
        Check(matches.Count == 2 && matches[0] == "A1" && matches[1] == "a1" &&
              values.Contains("b2") && !items.Contains("b2") && items.Contains("b2", ignoreCase) &&
              ReferenceEquals(matches.ToValueArray().ElementComparer, ignoreCase),
            $"Catalog: {matches.Count} equivalent SKUs, LINQ needs the explicit case policy");

        // Media. Keyframes occur every 24 frames, until one is moved.
        var frames = ValueSortedSequence.Progression(0, 24, 5);
        var shifted = frames.SetItem(2, 50);
        Check(frames[2] == 48 && shifted[2] == 50 && Matches(shifted, 48).Count == 0 &&
              shifted.LowerBound(49) == 2 && shifted[3] == 72,
            $"Media: keyframe {frames[2]} moved to {shifted[2]}, old position no longer matches");

        // Leaderboard. Ranking follows the supplied ordering, including ties.
        var descending = Comparer<int>.Create((x, y) => y.CompareTo(x));
        var scores = ValueSortedSequence<int>.FromSorted([98, 91, 91, 75], descending);
        int rank = scores.LowerBound(91) + 1;
        int tied = Matches(scores, 91).Count;
        Check(rank == 2 && tied == 2 && scores.LowerBound(75) + 1 == 4,
            $"Leaderboard: {tied} players share rank {rank}, next rank 4");
    }
}
