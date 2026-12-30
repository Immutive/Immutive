#if STEP
using Immutive.StateMachines;
#if CHECK
using Immutive.Optimize;
#endif

static partial class Program
{
    abstract record Edit;
    sealed record Price(decimal Value, bool UseMethod) : Edit;
    sealed record Correct(int Row, int Units, int? NextRowUnits = null) : Edit;

    static Decision<Bill> Revise(Bill bill, Edit edit)
    {
        if (edit is Price price)
            return Decision<Bill>.Accept(price.UseMethod
                ? bill.WithPrice(price.Value) : bill with { Price = price.Value });

        var change = (Correct)edit;
        if (change.Row < 0 || change.Row >= bill.Rows.Count)
            return Decision<Bill>.Reject("Unknown row");
        if (!Input.Try(change.Units, out int value)) return Decision<Bill>.Reject("Invalid reading");
        var rows = bill.Rows.SetItem(change.Row, new Reading(value));
        if (change.NextRowUnits is int next)
        {
            if (change.Row + 1 >= rows.Count || !Input.Try(next, out int adjacent))
                return Decision<Bill>.Reject("Invalid adjacent reading");
            rows = rows.SetItem(change.Row + 1, new Reading(adjacent));
        }
        return Decision<Bill>.Accept(bill with { Rows = rows });
    }

    static void CheckSteps(decimal[] expected)
    {
        var machine = new StateMachine<Bill, Edit>(Start(), Revise, bill => bill.Price >= 0 && bill.Rows.Count == Size);
        var current = machine.Initial;
        if (Total(current.Rows) != 40_960) throw new Exception("Unexpected start");
        var history = new List<Bill> { current };
        int rejected = 0;
#if CHECK
        var before = Optimization.Current;
#endif
        for (int i = 0; i < Steps; i++)
        {
            // Reuse the exact #478 trace, including with and WithPrice.
            Edit command = i % 4 == 1
                ? new Price((i + 1) / 100m, i % 8 != 1)
                : new Correct(Index(i), Requested(i), i % 16 == 6 ? 20 : null);
            var result = machine.Step(current, command);
            bool invalid = i % 8 == 0;
            if (result.Accepted == invalid) throw new Exception($"Acceptance at {i}");
            if (invalid)
            {
                if (!ReferenceEquals(result.State, current) || result.Error != "Invalid reading")
                    throw new Exception($"Rejected state changed at {i}");
                rejected++;
            }
            if (command is Price && !ReferenceEquals(current.Rows, result.State.Rows))
                throw new Exception($"Price copied rows at {i}");
            current = result.State;
            history.Add(current);
            decimal amount = Amount(Total(current.Rows), current.Price);
            if (!decimal.GetBits(amount).SequenceEqual(decimal.GetBits(expected[i])))
                throw new Exception($"Decimal mismatch at {i}");
        }
#if CHECK
        var after = Optimization.Current;
        if (after.Hits - before.Hits != 192 || after.Updates - before.Updates != 288 ||
            after.Scans - before.Scans != 32 || after.Bypasses != before.Bypasses)
            throw new Exception("Expected 192 reuses, 288 incremental updates and 32 full scans");
        Console.WriteLine("reuse=192 updates=288 scans=32 bypass=0");
#endif
        // Replay a separate mutable array after the entire sequence. This also
        // checks earlier versions that a later mutation might have invalidated.
        int[] units = Enumerable.Repeat(10, Size).ToArray();
        decimal price = 0.25m;
        for (int version = 0; version < history.Count; version++)
        {
            int i = version - 1;
            if (i >= 0 && i % 4 == 1) price = (i + 1) / 100m;
            else if (i >= 0 && i % 8 != 0)
            {
                int row = i * 1454 % 4096;
                units[row] = i * 53 % 10000;
                if (i % 16 == 6) units[row + 1] = 20;
            }
            var saved = history[version];
            if (saved.Price != price || !saved.Rows.Select(row => row.Units).SequenceEqual(units))
                throw new Exception($"Original snapshot changed at {version}");
        }

        // Try an invalid second row after the first has already been edited, and
        // a valid Price command whose result violates the state invariant.
        foreach (Edit bad in new Edit[] { new Correct(0, 42, -1), new Price(-1m, false) })
        {
            var result = machine.Step(current, bad);
            if (result.Accepted || !ReferenceEquals(current, result.State))
                throw new Exception("Partial update leaked");
        }
        if (rejected != 64 || units.Sum() != 1_516_624 || expected[^1] != 7_734_782.4m)
            throw new Exception("Expected final bill");
        Console.WriteLine($"steps={Steps} rejected={rejected} snapshots={history.Count} units={units.Sum()} amount={expected[^1]}");
    }
}
#endif
