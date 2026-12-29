using System.Collections.Immutable;
using static OrdersDerived;

internal static class Checks
{
    public static void Require(bool ok, string reason = "Observation mismatch")
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    public static Bill Invoice(int bits) => new((bits & 1) != 0 ? 12_000 : 8_000, (bits & 2) != 0 ? 3 : 0,
        (bits & 4) != 0, 1);

    public static void Run()
    {
        int edits = 0, transfers = 0, proofs = 0, scans = 0, keeps = 0;
        Bill[] domain = Enumerable.Range(0, 8).Select(Invoice).ToArray();
        Require(Hold.Fields.SequenceEqual(["Yen", "Days", "Flag"]));
        Require(!Hold.Capture(default(ImmutableArray<Bill>)).Answer && !Orders.Hold(default));
        Require(Cases.Capture(default(ImmutableArray<Bill>)).Count == Orders.Cases(default));
        foreach (int n in new[] { 0, 1, 2, 3 })
        for (int i = 0; i < (1 << (3*n)); i++)
        {
            var input = Enumerable.Range(0, n).Select(j => domain[(i >> (3*j)) & 7]).ToImmutableArray();
            foreach (var memory in Enum.GetValues<Memory>())
            {
                var state = Hold.Capture(input, memory);
                var exact = Cases.Capture(state.Rows);
                var two = Escalate.Capture(state.Rows, memory);
                int original = Orders.Cases(input);
                Check(input, state, two, exact);
                foreach (var ask in new[] { Hold, Unpaid, Escalate, Expensive, Cases })
                foreach (var source in new[] { state, two, exact, Unpaid.Capture(state.Rows, memory) })
                {
                    var derived = source.Ask(ask);
                    bool correct = ask == Cases ? derived.Count == original :
                        derived.Answer == (ask == Hold ? Orders.Hold(input) :
                            ask == Escalate ? Orders.Escalate(input) :
                            ask == Unpaid ? Orders.Unpaid(input) : Orders.Expensive(input));
                    Require(correct, $"Transfer {ask.Name} on {i}");
                    transfers++;
                    if (derived.Reads == 0) proofs++;
                }
                for (int row = 0; row < n; row++)
                foreach (var item in domain)
                {
                    var next = input.SetItem(row, item);
                    var answer = state.Set(row, item);
                    Check(next, answer, two.Set(row, item), exact.Set(row, item));
                    edits++;
                    if (answer.Reads != 0) scans++;
                    if (answer.Answer == state.Answer) keeps++;
                }
                Require(state.Answer == Orders.Hold(input) && exact.Count == original);
            }
        }
        static void Check(ImmutableArray<Bill> rows, View<Bill> first, View<Bill> second, View<Bill> exact)
        {
            int expected = Orders.Cases(rows);
            Require(first.Answer == Orders.Hold(rows) && second.Answer == Orders.Escalate(rows) &&
                expected == exact.Count && first.Possible.Min <= expected && expected <= first.Possible.Max &&
                second.Possible.Min <= expected && expected <= second.Possible.Max);
        }
        // Same truth-table code on both sides of a numeric cut, actual endpoint changes,
        // repeated edits, non-atomic history, branches, and crossings between pages.
        var random = new Random(380);
        int[] amounts = [int.MinValue, -1, 0, 9_999, 10_000, 10_001, 50_000, int.MaxValue];
        foreach (int length in new[] { 1, 4, 257, 513 })
        foreach (var mode in Enum.GetValues<Memory>())
        {
            var data = ImmutableArray.CreateRange(Enumerable.Repeat(Invoice(0), length));
            var any = Hold.Capture(data, mode);
            var two = Escalate.Capture(any.Rows, mode);
            var exact = Cases.Capture(any.Rows);
            for (int step = 0; step < 300; step++)
            {
                int index = random.Next(length);
                Bill x = new(amounts[random.Next(amounts.Length)], random.Next(-1, 2), random.Next(2) != 0, step);
                data = data.SetItem(index, x);
                any = any.Set(index, x);
                two = two.Set(index, x);
                exact = exact.Set(index, x);
                Check(data, any, two, exact);
                Require(any.Ask(Unpaid).Answer == Orders.Unpaid(data));
                Require(any.Ask(Expensive).Answer == Orders.Expensive(data));
                Require(any.Ask(Cases).Set(index, default).Count == Orders.Cases(data.SetItem(index, default)));
            }
        }

        int plantEdits = 0;
        var machines = (from heat in new[] { 59, 60, 79, 80 }
                        from pressure in new[] { 11, 12 } from online in new[] { false, true }
                        select new Machine(heat, pressure, online, 9)).ToArray();
        foreach (var first in machines)
        foreach (var last in machines)
        foreach (var mode in Enum.GetValues<Memory>())
        {
            ImmutableArray<Machine> data = [first,last];
            var stop = PlantDerived.Stop.Capture(data, mode);
            var inspect = PlantDerived.Inspect.Capture(stop.Rows, mode);
            Require(stop.Answer == Plant.Stop(data) && inspect.Answer == Plant.Inspect(data));
            Require(stop.Ask(PlantDerived.Inspect).Answer == Plant.Inspect(data));
            foreach (var m in machines)
            {
                var next = data.SetItem(0, m);
                Require(stop.Set(0, m).Answer == Plant.Stop(next) && inspect.Set(0, m).Answer == Plant.Inspect(next));
                plantEdits++;
            }
        }
        var large = ImmutableArray.CreateRange(Enumerable.Repeat(new Machine(80, 12, true, 1), 65));
        var outside = PlantDerived.Stop.Capture(large, Memory.Facts);
        Require(outside.Mode == Memory.Exact && outside.Answer == Plant.Stop(large), "Budget fallback");
        Console.WriteLine($"Bills: {edits} edits, {keeps} same existence, {scans} with extra reads; " +
            $"{transfers} query transfers, {proofs} without reads. Histories: {4*Enum.GetValues<Memory>().Length*300} steps. Plant: {plantEdits} edits.");
        TestTransfers();
        ReceiptChecks.Run();
        Airtime.Run();
        Composition.Run();
#if PURITY8
        Edits.Compare();
#endif
    }

    private static void TestTransfers()
    {
        int baseline = 0, withCuts = 0, total = 0;
        // All pairs of the old/new numeric cells on three independent rows.
        int[] yen = [int.MinValue, 9999, 10000, 49999, 50000, int.MaxValue];
        foreach (var a in yen)
        foreach (var b in yen)
        foreach (var c in yen)
        {
            ImmutableArray<Bill> data = [new(a,1,true,0),new(b,1,true,0),new(c,1,true,0)];
            void Compare(Query<Bill> old, Query<Bill> fresh, bool expected)
            {
                var view = old.Capture(data);
                var simple = view.Ask(fresh, useIntervals: false);
                var strong = view.Ask(fresh);
                Require(simple.Answer == expected && strong.Answer == expected && strong.Reads <= simple.Reads);
                total++;
                if (simple.Reads == 0) baseline++;
                if (strong.Reads == 0) withCuts++;
            }
            Compare(Large, Expensive, Orders.Expensive(data));
            Compare(Expensive, Large, Orders.Large(data));
        }
        Require(withCuts > baseline);
        Console.WriteLine($"Threshold changes: {total}, no reads with identical tests only={baseline}, intersecting intervals={withCuts}.");
    }
}
