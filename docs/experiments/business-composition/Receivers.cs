using System.Diagnostics;
using Immutive.StateMachines;
using Operations;
using static Test;

// Reuse the #439 decisions and timing check. Vary the *actual* receiver independently.
internal static class Receivers
{
    [Flags]
    enum Offers { Logged = 1, Sound = 2, Durable = 4, Scoped = 8, ApplyNew = 16, SkipSeen = 32 }
    const Offers All = Offers.Logged | Offers.Sound | Offers.Durable | Offers.Scoped |
                       Offers.ApplyNew | Offers.SkipSeen;
    enum First { Lost, Committed, EffectOnly, RecordOnly, Foreign }
    readonly record struct Trace(First First, bool Restart, int Elapsed, int Delay);
    readonly record struct Provider(Offers Offers, int Retention, int EarlyStart);

    static IEnumerable<Trace> Traces()
    {
        foreach (var first in Enum.GetValues<First>())
        foreach (bool restart in new[] { false, true })
        for (int elapsed = 0; elapsed <= 2; elapsed++)
        for (int delay = 0; delay <= 1; delay++)
            yield return new(first, restart, elapsed, delay);
    }

    // Same request number in two resources. A Foreign event is a prior effect for B only.
    // First contact may fail. The second contact returns a reply, even for a false match.
    static int? Writes(Provider p, Trace t)
    {
        bool Has(Offers value) => (p.Offers & value) != 0;
        if (t.First == First.EffectOnly && Has(Offers.Logged) ||
            t.First == First.RecordOnly && Has(Offers.Sound)) return null;

        var ours = new RequestKey("A", "job");
        var saved = t.First == First.Foreign ? new RequestKey("B", "job") : ours;
        bool present = t.First is First.Committed or First.RecordOnly or First.Foreign;
        if (t.Restart && !Has(Offers.Durable)) present = false;
        int expiresAt = -p.EarlyStart + p.Retention;
        if (t.Elapsed + t.Delay >= expiresAt) present = false;
        bool match = present && (Has(Offers.Scoped) ? saved == ours : saved.RequestId == ours.RequestId);
        bool apply = match ? !Has(Offers.SkipSeen) : Has(Offers.ApplyNew);
        int prior = t.First is First.Committed or First.EffectOnly ? 1 : 0;
        return prior + (apply ? 1 : 0);
    }

    // Hand assessment and composed assessment both assume one healthy retry by tick 2.
    static bool Manual(Provider p) => p.Offers == All && p.Retention > 2 + 1 + p.EarlyStart;

    static bool Composed(Provider p)
    {
        var bounds = new Assumptions(TimeSpan.FromTicks(2), TimeSpan.FromTicks(1), true);
        var receiver = new ReceiverContract(ReplaySafety.Deduplicated,
            TimeSpan.FromTicks(p.Retention - p.EarlyStart));
        return p.Offers == All && bounds.Analyze(Guarantee.AtMostOnce, receiver).CompletionSupported;
    }

    static void Derive(string name, long effect, long target)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long startTime = Stopwatch.GetTimestamp();
        var traces = Traces().ToArray();
        var generated = Stopwatch.GetElapsedTime(startTime);
        long generatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        startTime = Stopwatch.GetTimestamp();
        before = GC.GetAllocatedBytesForCurrentThread();
        int cases = 0, examined = 0, sufficient = 0, wrongWithoutScope = 0;
        var winners = new HashSet<Offers>();
        for (int mask = 0; mask <= (int)All; mask++)
        for (int start = 0; start <= 1; start++)
        for (int ttl = 2; ttl <= 6; ttl++)
        {
            var p = new Provider((Offers)mask, ttl, start);
            int histories = 0;
            bool good = true;
            foreach (var t in traces)
            {
                if (Writes(p, t) is not { } count) continue;
                histories++;
                good &= count == 1 && count * effect == target;
            }
            Expect(histories > 0, "empty accepted domain");
            examined += histories;
            cases++;
            if (Manual(p) != good || Composed(p) != good) throw new InvalidOperationException($"{name} {p}");
            if (good)
            {
                sufficient++;
                winners.Add(p.Offers);
            }
            else if (Composed(p with { Offers = p.Offers | Offers.Scoped })) wrongWithoutScope++;
        }
        var checkedTime = Stopwatch.GetElapsedTime(startTime);
        var checkedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"{name}: generate {traces.Length} in {generated.TotalMilliseconds:F3} ms/{generatedBytes} B, " +
            $"check {checkedTime.TotalMilliseconds:F3} ms/{checkedBytes} B (single run).");
        Expect(winners.SetEquals([All]) && sufficient == 5 && wrongWithoutScope == 5, "candidate set");
        Console.WriteLine($"{name}: {cases} profiles, {examined} histories, {sufficient} sufficient, " +
            $"false guarantees ignoring scope={wrongWithoutScope}, mismatches=0. Surviving rules: {winners.Single()}.");
    }

    internal static void Check()
    {
        var device = new StateMachine<Device.Station, Device.Release, Device.Dispense>(new(5), Device.Decide,
            s => s.Stock >= 0);
        var import = new StateMachine<Import.Totals, Import.Batch, Import.Append>(new(0, 0), Import.Decide,
            s => s.Count >= 0 && s.Sum >= 0);
        var d = device.Step(device.Initial, new(2, true));
        var i = import.Step(import.Initial, new(0, 1, 2, 4));
        Expect(!device.Step(device.Initial, new(2, false)).Accepted &&
               !import.Step(import.Initial, new(1, 1, 2, 4)).Accepted &&
               d.Accepted && d.State.Stock == 3 && i.Accepted && i.State == new Import.Totals(3, 7),
            "reachable and rejected decisions");
        Derive("Device", d.Effect.Units, 2);
        Derive("Import", i.Effect.Delta, 7);

        var declared = new Provider(All, 4, 0);
        var edge = new Trace(First.Committed, false, 2, 1);
        Expect(Composed(declared) && Writes(declared, edge) == 1 &&
               Writes(declared with { EarlyStart = 1 }, edge) == 2 &&
               Writes(declared with { Offers = All ^ Offers.Durable }, new(First.Committed, true, 0, 0)) == 2 &&
               Writes(declared with { Offers = All ^ Offers.Scoped }, new(First.Foreign, false, 0, 0)) == 0,
            "earlier retention start, volatile record and false match");
        Console.WriteLine("Declared 4 ticks: age at effect 0 -> 1 write, age 1 -> 2 writes; " +
            "restart without record -> 2 writes, unscoped B/job -> 0 writes for A/job.");
        var unknown = new Assumptions(TimeSpan.FromTicks(2), null, true);
        var receiver = new ReceiverContract(ReplaySafety.Deduplicated, TimeSpan.FromTicks(4));
        var late = new Assumptions(TimeSpan.FromTicks(2), TimeSpan.FromTicks(1), false)
            .Analyze(Guarantee.AtMostOnce, receiver);
        Expect(!unknown.Analyze(Guarantee.AtMostOnce, receiver).CanReplay(TimeSpan.Zero) &&
               late.CoversWindow && !late.CompletionSupported, "safe stop vs completion");
        CheckReport();
        var profiles = Enumerable.Range(0, 10).Select(n => new Provider(All, 2 + n % 5, n / 5)).ToArray();
        int a = 0, b = 0;
        Console.WriteLine("operation,round,method,count,ns/op,allocated B/op");
        Test.Compare("receiver-analysis", 100_000, () => Manual(profiles[a++ % 10]),
            () => Composed(profiles[b++ % 10]));
    }

    // Two summaries may only be joined if each population has independent evidence.
    // A reference to the other summary is a claim about provenance, not independent evidence.
    abstract record Source;
    sealed record Known(int[] Keys) : Source;
    sealed record Alias(int Index) : Source;
    enum Basis { Matches, Contradiction, Unknown, Circular, Empty }
    static Basis Join(Source?[] inputs, int population)
    {
        if (population == 0) return Basis.Empty;
        int[]? keys = null;
        for (int i = 0; i < inputs.Length; i++)
        {
            int j = i;
            var seen = new HashSet<int>();
            while (inputs[j] is Alias reference)
            {
                if (!seen.Add(j)) return Basis.Circular;
                j = reference.Index;
                if ((uint)j >= inputs.Length) return Basis.Unknown;
            }
            if (j != i || inputs[j] is not Known rows) return Basis.Unknown;
            var ordered = rows.Keys.Distinct().Order().ToArray();
            if (ordered.Length != population || rows.Keys.Length != population ||
                keys != null && !keys.SequenceEqual(ordered)) return Basis.Contradiction;
            keys = ordered;
        }
        return inputs.Length == 2 ? Basis.Matches : Basis.Unknown;
    }

    static void CheckReport()
    {
        var report = new StateMachine<Report.Catalog, Report.Inputs, Report.Publish>(new(0), Report.Decide);
        var expected = new Known([3, 7]);
        var plan = report.Step(report.Initial, new(new(1, 2, 2), new(1, 2, 1)));
        Expect(plan.Accepted && plan.Effect.PaidAndShipped == 1, "candidate for publication");
        Expect(Join([expected, new Known([7, 3])], 2) == Basis.Matches &&
               Join([expected, new Known([3, 8])], 2) == Basis.Contradiction &&
               Join([expected, new Known([3, 3])], 2) == Basis.Contradiction &&
               Join([expected, null], 2) == Basis.Unknown &&
               Join([expected, new Alias(0)], 2) == Basis.Unknown &&
               Join([new Alias(1), new Alias(0)], 2) == Basis.Circular &&
               Join([new Known([]), new Known([])], 0) == Basis.Empty,
            "population evidence must be independent, complete and non-vacuous");
        Console.WriteLine("Report: same revision and counts; reversed keys match, changed or duplicate keys " +
            "contradict, missing / cycle / empty carry no evidence.");
    }
}
