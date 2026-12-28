using static Checks;

// A single reader has already paid for the initial snapshot. Keep only the
// last snapshot it read, and the newest order. Intermediate versions are
// not promises to deliver notifications or run validations.
internal sealed class OnDemand(Pricing.Snapshot observed, Work? meter = null)
{
    private Lazy<Pricing.Snapshot>? pending;
    public Pricing.Snapshot Value => pending?.Value ?? observed;

    public void Edit(Order latest)
    {
        pending = new Lazy<Pricing.Snapshot>(() =>
        {
            observed = observed.Update(latest);
            meter?.Record(observed);
            return observed;
        });
    }
}

internal sealed record Trial(string Edits, int Every, int Reads, decimal? Last, Work[] Methods);
internal sealed class Work
{
    public int Calls { get; private set; }
    public long Compared { get; private set; }
    public long Terms { get; private set; }
    public int Combined { get; private set; }

    public Pricing.Snapshot Record(Pricing.Snapshot next)
    {
        Calls++;
        Compared += next.Stats.Compared;
        Terms += next.Stats.Projected;
        Combined += next.Stats.Combined;
        Require(!next.SequentialFallback);
        return next;
    }

    public decimal Full(Order input)
    {
        Calls++;
        // Enumerable.Sum invokes its selector once per row on successful inputs.
        Terms += input.Lines.Count;
        return Pricing.Total(input);
    }
}

internal static class Demand
{
    public static Trial[] Run(Order original, Pricing.Snapshot start)
    {
        List<Trial> trials = [];
        foreach (string edits in new[] { "same", "distinct", "undo" })
        foreach (int every in new[] { 0, 100, 10, 1 })
        {
            var trial = Replay(original, start, edits, every);
            trials.Add(trial);
            Console.WriteLine($"{edits,-8} every={every,3} calls/terms (lazy, eager delta, chain, demand) " +
                string.Join(" | ", trial.Methods.Select(w => $"{w.Calls}/{w.Terms}")));
        }

        // A lazy view of the latest valid state may never see an invalid draft.
        var deferred = new OnDemand(start);
        var broken = original with { Lines = original.Lines.SetItem(0, new(decimal.MaxValue, 2, 0)) };
        deferred.Edit(broken);
        deferred.Edit(original);
        Require(deferred.Value.Total == start.Total);
        int attempts = 0;
        var bad = new Lazy<decimal>(() => { attempts++; return Pricing.Total(broken); });
        for (int i = 0; i < 2; i++)
        {
            try { _ = bad.Value; throw new InvalidOperationException("Expected overflow"); }
            catch (OverflowException) { }
        }
        Require(attempts == 1);
        return trials.ToArray();
    }

    private static Trial Replay(Order original, Pricing.Snapshot start, string edits, int every)
    {
        var order = original;
        var eager = start;
        var chain = new Lazy<Pricing.Snapshot>(() => start);
        Work fullCost = new(), eagerCost = new(), chainCost = new(), demandCost = new();
        var demand = new OnDemand(start, demandCost);
        int reads = 0;
        decimal? last = null;
        for (int step = 1; step <= 100; step++)
        {
            int index = edits == "distinct" ? (step - 1) * 9999 : 123456;
            int delta = edits switch { "distinct" => 1, "same" => step, _ => step % 2 };
            var next = order with { Lines = order.Lines.SetItem(index, new(100m, 2 + delta, 0)) };
            order = next;

            // 1. A new Lazy<decimal> for each immutable input.
            var lazy = new Lazy<decimal>(() => fullCost.Full(next));
            // 2. Always maintain the latest total.
            eager = eagerCost.Record(eager.Update(next));
            // 3. Delayed, but each version forces the previous version.
            var previous = chain;
            chain = new Lazy<Pricing.Snapshot>(() => chainCost.Record(previous.Value.Update(next)));
            // 4. Start at the last version actually observed.
            demand.Edit(next);

            if (every == 0 || step % every != 0) continue;
            reads++;
            last = lazy.Value;
            var seen = demand.Value;
            Require(last == start.Total + (edits == "undo" ? step % 2 : step) * 100m);
            Require(last == eager.Total && last == chain.Value.Total && last == seen.Total);
            // Double-read each observation to test caching within a version.
            Require(last == lazy.Value && last == chain.Value.Total && ReferenceEquals(seen, demand.Value));
        }
        Require(fullCost.Calls == reads && eagerCost.Calls == 100 && chainCost.Calls == (reads == 0 ? 0 : 100));
        Require(demandCost.Calls == reads && demandCost.Terms == (reads == 0 ? 0 : edits switch
            { "distinct" => 100, "undo" when every % 2 == 0 => 0, _ => reads }));
        return new(edits, every, reads, last, [fullCost, eagerCost, chainCost, demandCost]);
    }
}
