using System;

public static class BitChecks
{
    sealed class Sweep(int max)
    {
        int none, one, more, impossible, empty;

        public void Check(string inputs, Func<int, bool> allowed, Func<int, int, int, bool> accepts,
                          int? need, (int, int)? options, Func<int, int?> question, Func<int, int, int?> response)
        {
            // Each bit in a mask denotes one of at most ten possible observations.
            // Keep their domain independent of which observations have a solution.
            int required = 0, reachable = 0;
            var covered = new int[max + 1];
            var minimum = new int?[max + 1, max + 1];
            for (int future = 0; future <= max; future++)
            {
                if (allowed(future)) required |= 1 << future;
                for (int first = 0; first <= max; first++)
                for (int last = 0; last <= max; last++)
                {
                    if (!accepts(first, future, last)) continue;
                    covered[first] |= 1 << future;
                    reachable |= 1 << future;
                    minimum[first, future] ??= last;
                }
            }
            if ((reachable & ~required) != 0) throw new Exception($"{inputs}: unexpected future");

            // The limits bound every successful choice. An unused option can
            // always be replaced by zero, so this also covers the least pair.
            (int A, int B)? pair = null;
            if (required != 0)
                for (int a = 0; a <= max; a++)
                for (int b = 0; b <= max; b++)
                    if ((covered[a] | covered[b]) == required) pair ??= (a, b);
            if (options != pair) throw new Exception($"{inputs}: expected options {pair}, got {options}");

            // A lexicographically minimal pair can be distinct even when a single
            // action covers every observation. Test that property separately.
            int? expected;
            if (required == 0) { expected = null; empty++; }
            else if (reachable != required) { expected = -1; impossible++; }
            else if (Array.IndexOf(covered, required) >= 0) { expected = 0; none++; }
            else if (pair.HasValue) { expected = 1; one++; }
            else { expected = 2; more++; }
            if (need != expected) throw new Exception($"{inputs}: expected Need {expected}, got {need}");

            for (int future = 0; future <= max; future++)
            {
                int? bit = null, result = null;
                if (pair is { } p && allowed(future))
                {
                    bit = minimum[p.A, future].HasValue ? 0 : 1;
                    result = minimum[bit == 0 ? p.A : p.B, future];
                }
                if (question(future) != bit) throw new Exception($"{inputs}: wrong bit for {future}");
                for (int signal = -1; signal <= 2; signal++)
                    if (response(signal, future) != (signal == bit ? result : null))
                        throw new Exception($"{inputs}: wrong response for signal {signal}, future {future}");
            }
        }

        public void Report(string model)
        {
            int contexts = none + one + more + impossible + empty;
            Console.WriteLine($"{model} 0..{max}, {contexts} contexts: no information needed {none}, " +
                              $"exactly one bit {one}, more than one bit {more}, " +
                              $"impossible even with full information {impossible}, empty {empty}");
        }
    }

    static void CheckSupply()
    {
        const int max = 5;
        var sweep = new Sweep(max);
        for (int lo = 0; lo <= max; lo++)
        for (int hi = 0; hi <= max; hi++)
        for (int cap = 0; cap <= max; cap++)
        for (int extra = 0; extra <= max; extra++)
        for (int waste = 0; waste <= max; waste++)
            sweep.Check($"Supply {(lo, hi, cap, extra, waste)}",
                n => lo <= n && n <= hi,
                (p, n, t) => Supply.TryCreate(lo, hi, cap, extra, waste, p, n, t, out _, out _),
                Generated.SupplyNeed(lo, hi, cap, extra, waste),
                Generated.SupplyOptions(lo, hi, cap, extra, waste),
                n => Generated.SupplyQuestion(lo, hi, cap, extra, waste, n),
                (s, n) => Generated.SupplyResponse(lo, hi, cap, extra, waste, s, n));
        sweep.Report("Supply");
    }

    static void CheckVenue()
    {
        const int max = 9;
        var sweep = new Sweep(max);
        for (int room = 0; room <= max; room++)
        for (int limit = 0; limit <= max; limit++)
        for (int move = 0; move <= 1; move++)
            sweep.Check($"Venue {(room, limit, move)}",
                c => c <= limit && limit <= room,
                (b, c, f) => Venue.TryCreate(room, limit, move, b, c, f, out _, out _),
                Generated.VenueNeed(room, limit, move),
                Generated.VenueOptions(room, limit, move),
                c => Generated.VenueQuestion(room, limit, move, c),
                (s, c) => Generated.VenueResponse(room, limit, move, s, c));
        sweep.Report("Venue (CanMove 0..1)");
    }

    static void CheckSorter()
    {
        const int max = 1_000_000_000;
        int checks = 0;
        void Check(int last, int ticket)
        {
            // Tickets 0 and 1 force opposite lanes. Every adjacent pair does too.
            int? blind = last == 0 ? 0 : null;
            int need = last == 0 ? 0 : 1;
            if (Generated.SorterNeed(last) != need || Generated.SorterBefore(last) != blind ||
                Generated.SorterOptions(last) != (0, need))
                throw new Exception($"Sorter {last}: wrong initial actions");
            int? bit = 0 <= ticket && ticket <= last ? ticket % 2 : null;
            (int, int)? prefix = bit is int lane ? (ticket, lane) : null;
            if (Generated.SorterPrefix(last, ticket) != prefix || Generated.SorterQuestion(last, ticket) != bit)
                throw new Exception($"Sorter {(last, ticket)}: wrong interval or bit");
            for (int signal = -1; signal <= 2; signal++)
            {
                int? expected = bit == signal ? ticket / 2 : null;
                int? actual = Generated.SorterResponse(last, signal, ticket);
                if (actual != expected ||
                    actual is int p && !Sorter.TryCreate(last, signal, ticket, p, out _, out _))
                    throw new Exception($"Sorter {(last, ticket)}: wrong position for signal {signal}");
            }
            checks++;
        }

        for (int last = 0; last <= 31; last++)
        for (int ticket = -1; ticket <= last + 1; ticket++)
            Check(last, ticket);
        foreach (int ticket in new[] { -1, 0, 1, 2, 123_456_789, max - 2, max - 1, max, max + 1 })
            Check(max, ticket);
        Console.WriteLine($"Sorter: {checks} checks including boundaries. For tickets 0..{max}, " +
                          "one fixed lane fails, contiguous groups are singletons, one parity bit suffices.");
    }

    public static void Run()
    {
        CheckSupply();
        CheckVenue();
        CheckSorter();
    }
}
