// This runner is not referenced by Select. A disposable copy adds the
// changes from mutations.py. They are enabled one at a time after freezing.
internal enum Bug
{
    None, CompareValue, RefreshByOne, MixedVersions, LastUnit, OldReceipt, ParkedToken,
    IgnoreCancel, IgnoreConflict, ForgetTicket, UseDraft, DoubleRead, RetryWhilePending, ExtraMemory
}

internal static class Fault
{
    public static Bug Active { get; set; }
}

internal static class Evaluation
{
    // Independent expectation from the stock rule 30 == 40 - 10. Kept
    // separate from both selection and the two historical manual scenarios.
    internal static Test Boundary() => new([Input.Save],
        [new(new(30, 2, 30, false), "Saved", 30, 2, 10,
            "RentR Read(1,10,8) ReturnR RentW Write(1,1,30,1) Ack ReturnW")]);

    public static void Check(Dictionary<string, Test[]> plans)
    {
        Console.WriteLine("bug," + string.Join(",", plans.Keys));
        foreach (var bug in Enum.GetValues<Bug>())
        {
            Fault.Active = bug;
            var results = plans.ToDictionary(p => p.Key, p => Result(p.Value));
            Console.WriteLine($"{bug}," + string.Join(",", results.Values));
            if (bug == Bug.None && results.Values.Any(r => r != "-"))
                throw new InvalidOperationException("Correct version rejected");
            if (bug is not (Bug.None or Bug.ParkedToken) && results["all"] is ("-" or "unavailable"))
                throw new InvalidOperationException($"No concrete difference for {bug}. Use verify.py.");
            if (bug is not (Bug.None or Bug.ParkedToken or Bug.ExtraMemory) &&
                results["local"] is ("-" or "unavailable"))
                throw new InvalidOperationException($"Reproduction changed for {bug}");
            if (bug == Bug.ParkedToken && results.Values.Any(r => r != "-"))
                throw new InvalidOperationException("Asynchronous-only intervention in the common suite");
            if (bug == Bug.ExtraMemory && (results["local"] != "-" || results["all"] != "JJJJ"))
                throw new InvalidOperationException("Hidden-state counterexample");
        }

        var classes = new Traces<Input, Observed>(4, () => new Session(Lane.Sync).Execute);
        Console.WriteLine($"extra-memory classes={string.Join(',', classes.Access.Select(a => a.Length))}");
        if (!classes.Access.Where((a, d) => a.Length > new[] { 1, 7, 29, 75, 1 }[d]).Any())
            throw new InvalidOperationException("No excess state");
        Fault.Active = Bug.None;
        var expected = new Session(Lane.Delayed).Execute(Input.CancelParked);
        if (new Session(Lane.Sync).Execute(Input.CancelParked) != null ||
            expected is not { Reply: "Cancelled", Events: "RentR Cancel ReturnR" })
            throw new InvalidOperationException("Intervention contract");
        Fault.Active = Bug.ParkedToken;
        var observed = new Session(Lane.Delayed).Execute(Input.CancelParked);
        if (observed is not { Reply: "Cancelled", Events: "RentR Cancel Read(1,10,8) ReturnR" })
            throw new InvalidOperationException("No difference during parked read");
        Console.WriteLine($"parked read: {expected.Value.Events} vs {observed.Value.Events} (async only)");

        // Both implementations can agree on a defective reference.
        Fault.Active = Bug.LastUnit;
        var x = new Session(Lane.Sync).Execute(Input.Save);
        var y = new Session(Lane.Delayed).Execute(Input.Save);
        if (x != y || x is not { Reply: "InsufficientStock" } || Result([Boundary()]) != "A")
            throw new InvalidOperationException("Shared error check");
        Console.WriteLine("both reject exactly 30 available units, independent boundary check fails");
        Fault.Active = Bug.None;
        Generated.Run(Lane.Delayed);
        Console.WriteLine("repaired PASS");
    }

    // Run every case. A missing intervention is not credited as a detection.
    // Report the shortest actual differing prefix encountered in this suite.
    static string Result(Test[] tests)
    {
        string? witness = null;
        bool missing = false;
        foreach (var test in tests)
        {
            try { test.Run(Lane.Delayed); }
            catch (Failed f)
            {
                if (f.Unavailable) { missing = true; continue; }
                var names = f.Message.Split('\n')[0].Split(' ');
                var path = new string(names.Select(n => (char)('A' + (int)Enum.Parse<Input>(n))).ToArray());
                if (witness == null || path.Length < witness.Length ||
                    path.Length == witness.Length && string.CompareOrdinal(path, witness) < 0) witness = path;
            }
        }
        return witness ?? (missing ? "unavailable" : "-");
    }
}
