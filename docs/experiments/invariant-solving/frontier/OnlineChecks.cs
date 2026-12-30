using System;

public static class OnlineChecks
{
    sealed class Sweep(string model, int max)
    {
        int empty, guaranteed, needsInformation, impossible;

        public void Check(string inputs, Func<int, bool> allowed, Func<int, int, int, bool> accepts,
                          int? before, Func<int, int, int?> after, Func<int, int?> spoiling,
                          Func<int, (int, int)?> hindsight)
        {
            // The known limits bound all three remaining axes. The first successful
            // factory call in each cell supplies its minimum response.
            var response = new int?[max + 1, max + 1];
            var informed = new (int, int)?[max + 1];
            for (int first = 0; first <= max; first++)
            for (int future = 0; future <= max; future++)
            for (int last = 0; last <= max; last++)
            {
                if (!accepts(first, future, last)) continue;
                if (!allowed(future)) throw new Exception($"{inputs}: unexpected observation {future}");
                response[first, future] ??= last;
                informed[future] ??= (first, last);
            }

            // An allowed observation with no completion must remain in the game.
            var failure = new int?[max + 1];
            bool any = false, solvableWhenInformed = true;
            for (int future = 0; future <= max; future++)
            {
                if (hindsight(future) != informed[future])
                    throw new Exception($"{inputs}: Hindsight({future}) expected {informed[future]}");
                if (!allowed(future)) continue;
                any = true;
                if (informed[future] is null) solvableWhenInformed = false;
                for (int first = 0; first <= max; first++)
                    if (response[first, future] is null) failure[first] ??= future;
            }

            int? minimum = null;
            for (int first = 0; first <= max; first++)
            {
                if (spoiling(first) != failure[first])
                    throw new Exception($"{inputs}: Spoiling({first}) expected {failure[first]}");
                bool safe = any && failure[first] is null;
                if (safe) minimum ??= first;
                for (int future = 0; future <= max; future++)
                {
                    // Even a locally feasible response is unavailable for an unsafe commitment.
                    int? expected = safe ? response[first, future] : null;
                    if (after(first, future) != expected)
                        throw new Exception($"{inputs}: After({first}, {future}) expected {expected}");
                }
            }
            if (before != minimum) throw new Exception($"{inputs}: Before expected {minimum}, got {before}");
            if (!any) empty++;
            else if (minimum.HasValue) guaranteed++;
            else if (solvableWhenInformed) needsInformation++;
            else impossible++;
        }

        public void Report()
        {
            int n = max + 1, cases = empty + guaranteed + needsInformation + impossible;
            if (empty == 0 || guaranteed == 0 || needsInformation == 0 || impossible == 0)
                throw new Exception($"{model}: missing an information case");
            Console.WriteLine($"{model} 0..{max}: {cases} contexts, {cases * n * n * n} TryCreate calls, " +
                              $"{cases * (n + 1) * (n + 1)} generated calls");
            Console.WriteLine($"  guaranteed {guaranteed}, needs advance information {needsInformation}, " +
                              $"some future impossible even with information {impossible}, no futures {empty}");
        }
    }

    static void CheckSupply()
    {
        const int max = 5;
        var sweep = new Sweep("Supply", max);
        for (int lo = 0; lo <= max; lo++)
        for (int hi = 0; hi <= max; hi++)
        for (int cap = 0; cap <= max; cap++)
        for (int extra = 0; extra <= max; extra++)
        for (int waste = 0; waste <= max; waste++)
            sweep.Check($"Supply {(lo, hi, cap, extra, waste)}",
                n => lo <= n && n <= hi,
                (p, n, t) => Supply.TryCreate(lo, hi, cap, extra, waste, p, n, t, out _, out _),
                Generated.SupplyBefore(lo, hi, cap, extra, waste),
                (p, n) => Generated.SupplyAfter(lo, hi, cap, extra, waste, p, n),
                p => Generated.SupplySpoiling(lo, hi, cap, extra, waste, p),
                n => Generated.SupplyHindsight(lo, hi, cap, extra, waste, n));
        sweep.Report();
    }

    static void CheckVenue()
    {
        const int max = 9;
        var sweep = new Sweep("Venue (CanMove 0..1)", max);
        for (int room = 0; room <= max; room++)
        for (int limit = 0; limit <= max; limit++)
        for (int move = 0; move <= 1; move++)
            sweep.Check($"Venue {(room, limit, move)}",
                c => c <= limit && limit <= room,
                (b, c, f) => Venue.TryCreate(room, limit, move, b, c, f, out _, out _),
                Generated.VenueBefore(room, limit, move),
                (b, c) => Generated.VenueAfter(room, limit, move, b, c),
                b => Generated.VenueSpoiling(room, limit, move, b),
                c => Generated.VenueHindsight(room, limit, move, c));
        sweep.Report();
    }

    static void Examples()
    {
        if (Generated.SupplyBefore(2, 3, 2, 1, 0) != 2 ||
            Generated.SupplyAfter(2, 3, 2, 1, 0, 2, 2) != 0 ||
            Generated.SupplyAfter(2, 3, 2, 1, 0, 2, 3) != 1)
            throw new Exception("Supply with a contingent response");
        Console.WriteLine("Supply demand 2..3: prepare 2 now, then add 0 or 1 after demand is known");

        if (Generated.VenueBefore(1, 1, 1) != 0 || Generated.VenueBefore(1, 1, 0) != null ||
            Generated.VenueHindsight(1, 1, 0, 0) != (1, 1) || Generated.VenueHindsight(1, 1, 0, 1) != (0, 0) ||
            Generated.VenueSpoiling(1, 1, 0, 0) != 0 || Generated.VenueSpoiling(1, 1, 0, 1) != 1 ||
            Generated.VenueHindsight(0, 0, 1, 0) != null)
            throw new Exception("Venue information examples");
        Console.WriteLine("Venue: two rooms allow advance booking with moves. Without moves the closure " +
                          "must be known. Closing the only room defeats even an informed booking.");
    }

    public static void Run()
    {
        CheckSupply();
        CheckVenue();
        Examples();
    }
}
