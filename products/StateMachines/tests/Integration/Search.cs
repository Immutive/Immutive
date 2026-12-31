using System.Diagnostics;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Immutive.StateMachines.Testing;
using Operations;

internal static class Search
{
    public static void Run(string? destination)
    {
        var day = TimeSpan.FromDays(1);
        var actual = new ReceiverContract(ReplaySafety.Deduplicated, day);
        var declared = new ReceiverContract(ReplaySafety.Deduplicated, day * 3);
        var bounds = new Assumptions(day * 2, TimeSpan.Zero, true);
        var machine = new Transition<Device.Station, Device.Release, Device.Dispense>(
            new(8), Device.Decide, state => state.Stock >= 0);
        var op = new Operation<Device.Station, Device.Release, Device.Dispense>(
            machine, "device/v1", bounds, Guarantee.AtMostOnce);
        var input = new Device.Release(3, true);
        TimeSpan[] times = [TimeSpan.Zero, TimeSpan.FromHours(23), day, day * 2];
        SearchResult Inspect(ReceiverContract claim, ReceiverContract truth, int budget = 1000) =>
            ReplayExplorer.Explore(op, input, claim, truth, times, maxAttempts: 3, budget: budget);

        var honest = Inspect(actual, actual);
        var falsePromise = Inspect(declared, actual);
        var enough = Inspect(declared, declared);
        var expired = Inspect(actual, actual, 1);
        var rejected = ReplayExplorer.Explore(op, new Device.Release(3, false), declared, actual, times);
        if (honest.Status != SearchStatus.WithinBounds || honest.Reviews == 0 || enough.Reviews != 0 ||
            enough.Status != SearchStatus.WithinBounds || enough.Completed <= honest.Completed ||
            expired.Status != SearchStatus.BudgetExceeded || expired.Traces != 1 ||
            rejected.Status != SearchStatus.RejectedInput || rejected.Traces != 0 ||
            falsePromise.Status != SearchStatus.Counterexample || falsePromise.Violation != "duplicate application" ||
            falsePromise.Witness.Count != 2 || falsePromise.Witness[1].Elapsed != day)
            throw new InvalidOperationException("Incorrect search evidence");

        var import = new Operation<Import.Totals, Import.Batch, Import.Append>(
            new(new(3, 10), Import.Decide), "import/v1", bounds, Guarantee.AtMostOnce);
        var batch = new Import.Batch(3, 4, 5, 6);
        var fail = ReplayExplorer.Explore(import, batch, declared, actual, times);
        if (!fail.Witness.SequenceEqual(falsePromise.Witness) ||
            ReplayExplorer.Replay(import, batch, actual, actual, fail.Witness) != null)
            throw new InvalidOperationException("Lost import witness");

        Console.WriteLine($"24h truthful: {honest.Traces} traces, {honest.Completed} complete, {honest.Reviews} review.");
        Console.WriteLine($"72h truthful: {enough.Traces} traces, {enough.Completed} complete, {enough.Reviews} review.");
        Console.WriteLine($"72h claimed, 24h actual: {falsePromise.Violation} in {falsePromise.Witness.Count} calls.");
        Console.WriteLine($"One trace budget: {expired.Status}. Invalid decision: {rejected.Status}.");
        if (destination != null)
        {
            var generation = Stopwatch.StartNew();
            var source = ReplayExplorer.GenerateRegression(falsePromise);
            generation.Stop();
            File.WriteAllText(destination, source);
            Console.WriteLine($"Generate regression: {generation.Elapsed.TotalMicroseconds:F2} us, {new FileInfo(destination).Length} B");
        }

        // Analysis cost is kept separate from the execution benchmark.
        long before = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (int i = 0; i < 100; i++)
            if (Inspect(actual, actual).Traces != honest.Traces) throw new InvalidOperationException();
        var elapsed = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine(FormattableString.Invariant($"Search: {elapsed/100:F2} us, {bytes/100} B per {honest.Traces} traces."));
    }
}
