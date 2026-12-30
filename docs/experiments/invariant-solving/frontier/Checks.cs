using System;
using System.Linq;
using static Generated;

public static class Fixture
{
    static void Require(bool ok, string description)
    {
        if (!ok) throw new Exception(description);
    }

    // Independent dynamic programming over every possible interval cut.
    // A segment works iff a single first decision has a response at every point.
    static int? Cuts(int low, int high, int cap, Func<int, int, int?> response,
                     Func<int, (int, int)?> prefix, Func<int, int, int, int, int?> within)
    {
        const int impossible = 1000;
        var cost = new int[high + 2];
        var cells = new int?[cap + 1, high + 1];
        for (int p = 0; p <= cap; p++)
        for (int u = low; u <= high; u++)
            cells[p, u] = response(p, u);

        for (int a = high; a >= low; a--)
        {
            cost[a] = impossible;
            (int, int)? expected = null;
            for (int b = a; b <= high; b++)
            for (int p = 0; p <= cap; p++)
            {
                bool safe = true;
                for (int u = a; u <= b; u++) safe &= cells[p, u].HasValue;
                if (safe)
                {
                    cost[a] = Math.Min(cost[a], 1 + cost[b + 1]);
                    expected = (b, p);
                }
                for (int u = low; u <= high; u++)
                {
                    int? answer = safe && a <= u && u <= b ? cells[p, u] : null;
                    Require(within(a, b, p, u) == answer, "restricted response");
                }
            }
            Require(prefix(a) == expected, "longest prefix and tie-break");
        }

        int groups = 0;
        for (int a = low; a <= high;)
        {
            if (prefix(a) is not { } pair)
            {
                Require(cost[low] == impossible, "missed partition");
                return null;
            }
            groups++;
            a = pair.Item1 + 1;
        }
        Require(groups == cost[low], "non-minimal interval partition");
        return groups;
    }

    static void Information()
    {
        int count = 0, impossible = 0, most = 0;
        static int? Response(int limit, Func<int, bool> accept)
        {
            for (int i = 0; i <= limit; i++) if (accept(i)) return i;
            return null;
        }
        for (int lo = 0; lo <= 5; lo++)
        for (int hi = lo; hi <= 5; hi++)
        for (int cap = 0; cap <= 5; cap++)
        for (int extra = 0; extra <= 5; extra++)
        for (int waste = 0; waste <= 5; waste++)
        {
            var groups = Cuts(lo, hi, cap,
                (p, n) => Response(extra, t => Supply.TryCreate(lo, hi, cap, extra, waste, p, n, t, out _, out _)),
                a => SupplyPrefix(lo, hi, cap, extra, waste, a),
                (a, b, p, n) => SupplyWithin(lo, hi, cap, extra, waste, a, b, p, n));
            count++;
            if (groups == null) impossible++;
            else most = Math.Max(most, groups.Value);
        }
        Console.WriteLine($"Supply cuts vs all cuts: {count} forecasts, {impossible} impossible, max {most} groups");
        int venueCount = 0;
        for (int room = 0; room <= 9; room++)
        for (int closed = 0; closed <= room; closed++)
        for (int move = 0; move <= 1; move++)
        {
            var groups = Cuts(0, closed, room,
                (p, c) => Response(room, f => Venue.TryCreate(room, closed, move, p, c, f, out _, out _)),
                a => VenuePrefix(room, closed, move, a),
                (a, b, p, c) => VenueWithin(room, closed, move, a, b, p, c));
            int? expected = room == 0 ? null : closed == room && move == 0 ? 2 : 1;
            Require(groups == expected, "venue group count");
            venueCount++;
        }
        Console.WriteLine($"Venue cuts vs all cuts: {venueCount} forecasts");
    }

    static void Examples()
    {
        Require(SupplyBefore(0, 8, 8, 3, 2) == null, "no blind commitment");
        Require(SupplyPrefix(0, 8, 8, 3, 2, 0) == (5, 2) &&
                SupplyPrefix(0, 8, 8, 3, 2, 6) == (8, 8), "one bit of advance information");
        for (int n = 0; n <= 8; n++)
        {
            var (a, b, p) = n <= 5 ? (0, 5, 2) : (6, 8, 8);
            int? t = SupplyWithin(0, 8, 8, 3, 2, a, b, p, n);
            Require(t.HasValue && Supply.TryCreate(0, 8, 8, 3, 2, p, n, t.Value, out _, out _), "response");
        }
        Console.WriteLine("Supply 0..8, capacity 8, extra 3, waste 2: no blind choice. 0..5 -> prepare 2, 6..8 -> prepare 8");
        const int nMax = 1_000_000_000;
        Require(VenueBefore(nMax, nMax, 0) == null &&
                VenuePrefix(nMax, nMax, 0, 0) == (nMax - 1, nMax) &&
                VenuePrefix(nMax, nMax, 0, nMax) == (nMax, nMax - 1), "two groups for many closures");
        // With no recourse or excess, even two adjacent demands require different answers.
        foreach (int n in new[] { 0, 1, 1_234_567, nMax - 1, nMax })
            Require(SupplyPrefix(0, nMax, nMax, 0, 0, n) == (n, n), "no coarsening possible");
        Console.WriteLine("1,000,000,001 scenarios: Venue with fixed room needs 2 signals; exact supply needs 1,000,000,001");
    }

    static void Chains()
    {
        int[] full = Enumerable.Range(0, 61).Where(x => x <= 20 || x >= 35).ToArray();
        Require(Chain47.Schedule(new int[47])!.SequenceEqual(full), "47 ordered slots");
        int[] late = new int[47];
        late[0] = 1;
        Require(Chain47.Schedule(late) == null && Chain48.Schedule(new int[48]) == null, "insufficient slots");
        var starts = Enumerable.Range(0, 64).Select(i => i % 61).ToArray();
        Require(Chain64.Schedule(starts)!.SequenceEqual(starts.Select(t => t is > 20 and < 35 ? 35 : t)),
                "independent windows");
        Console.WriteLine("Compiled: 64 independent windows, 47 ordered windows filled, 48 rejected");
    }

    public static void Run()
    {
        StaticChecks.Run();
        Mutations.Run();
        Console.WriteLine("Replayed 3 Z3 counterexamples against compiled defective methods and real factories");
        OnlineChecks.Run();
        BitChecks.Run();
        LoopChecks.Run();
        Information();
        Examples();
        Chains();
    }
}
