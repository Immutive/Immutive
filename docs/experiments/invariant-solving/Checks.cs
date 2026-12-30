using System;
using System.Diagnostics;
using static Generated;

public static class Fixture
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Run()
    {
        Witnesses.Check();
        Stock();
        Grants();
        Windows();
        Slots();
        Check(MaxQuantity(-1, 0) == null && MinStock(0, 0) == null && MaxReserved(101, 1) == null &&
              Ship(int.MaxValue, 0) == null && LearnedGrant(0, -1) == null &&
              LearnedOpaque(61, 1) == null && LatestStart(0, 0) == null &&
              FirstSlot(-1, 60, 5) == null && LastSlot(0, 61, 1) == null, "out-of-domain guards");
        Console.WriteLine("out-of-domain guards: 9 passed");
        Bench("handwritten", Handwritten);
        Bench("projected", MaxGrant);
        Bench("learned", LearnedGrant);
    }

    static void Stock()
    {
        int comparisons = 0;
        for (int onHand = 0; onHand <= 100; onHand++)
        for (int reserved = 0; reserved <= 100; reserved++)
        {
            int? max = MaxQuantity(onHand, reserved);
            Check(max == (onHand > reserved ? onHand - reserved : null), "quantity");
            if (max is int n) Check(Allocation.TryCreate(onHand, reserved, n, out _, out _), "quantity factory");
            comparisons++;
        }
        for (int x = 0; x <= 100; x++)
        for (int quantity = 1; quantity <= 100; quantity++)
        {
            int? stock = MinStock(x, quantity);
            int? reserved = MaxReserved(x, quantity);
            Check(stock == (x + quantity <= 100 ? x + quantity : null), "stock");
            Check(reserved == (x >= quantity ? x - quantity : null), "reserved");
            if (stock is int s) Check(Allocation.TryCreate(s, x, quantity, out _, out _), "stock factory");
            if (reserved is int r) Check(Allocation.TryCreate(x, r, quantity, out _, out _), "reserved factory");
            comparisons += 2;
        }
        Console.WriteLine($"Allocation: {comparisons} input/direction checks, max(40,10)={MaxQuantity(40,10)}, min stock(10,25)={MinStock(10,25)}, max reserved(40,25)={MaxReserved(40,25)}");
    }

    static void Grants()
    {
        int ambiguous = 0, checks = 0;
        for (int s = 0; s <= 100; s++)
        for (int r = 0; r <= 100; r++)
        {
            int expected = s < r ? s : r;
            int? low = MinGrant(s, r), high = MaxGrant(s, r), learned = LearnedGrant(s, r);
            Check(low == 0 && high == expected && learned == expected, "grant");
            Check(Grant.TryCreate(s, r, low.Value, out _, out _) &&
                  Grant.TryCreate(s, r, high.Value, out _, out _), "grant factory");
            if (low != high) ambiguous++;

            var actual = Ship(s, r);
            Check(actual == (expected, s - expected), "dispatch");
            Check(Dispatch.TryCreate(s, r, actual.Value.Granted, actual.Value.Remaining, out _, out _),
                  "dispatch factory");
            checks++;
        }
        Console.WriteLine($"Grant/Dispatch: {checks} input pairs, {ambiguous} with multiple valid grants, Ship(8,5)={Ship(8,5)}");
    }

    static void Windows()
    {
        int checks = 0, missing = 0;
        for (int end = 0; end <= 60; end++)
        for (int length = 1; length <= 60; length++)
        {
            int? expected = end < length ? null : end - length;
            int? a = LatestStart(end, length), b = LearnedOpaque(end, length);
            Check(a == expected && b == expected, "window");
            if (a is int start)
                Check(Window.TryCreate(end, length, start, out _, out _) &&
                      Opaque.TryCreate(end, length, b.Value, out _, out _), "window factory");
            else missing++;
            checks++;
        }
        Console.WriteLine($"Window/Opaque: {checks} input pairs, {missing} with no start");
    }

    static void Slots()
    {
        int checks = 0, missing = 0, split = 0, examined = 0;
        var timer = Stopwatch.StartNew();
        for (int first = 0; first <= 60; first++)
        for (int end = 0; end <= 60; end++)
        for (int length = 1; length <= 60; length++)
        {
            int? low = null, high = null;
            bool gap = false;
            for (int start = 0; start <= 60; start++)
            {
                bool valid = Slot.TryCreate(first, end, length, start, out _, out _);
                // Independent reference: overlap iff the intersection has positive length.
                bool overlaps = Math.Max(start, 25) < Math.Min(start + length, 35);
                Check(valid == (start >= first && end - start >= length && !overlaps), "slot oracle");
                examined++;
                if (!valid) continue;
                if (high.HasValue && high.Value + 1 != start) gap = true;
                low ??= start;
                high = start;
            }
            Check(FirstSlot(first, end, length) == low && LastSlot(first, end, length) == high, "slot");
            int? any = AnySlot(first, end, length);
            Check(any.HasValue == low.HasValue, "any slot exists");
            if (any is int pick)
                Check(Slot.TryCreate(first, end, length, pick, out _, out _), "any slot valid");
            if (!low.HasValue) missing++;
            if (gap) split++;
            checks++;
        }
        Check(AnySlot(20, 46, 5) == 35 && FirstSlot(20, 46, 5) == 20 &&
              LastSlot(20, 46, 5) == 41, "non-optimal example");
        Console.WriteLine("Slot(20,46,5): any=35, earliest=20, latest=41");
        Console.WriteLine($"Slot: {checks} inputs, {examined} factory calls during enumeration, {missing} empty, {split} disconnected, {timer.Elapsed.TotalMilliseconds:F1} ms incl. references");
    }

    static int? Handwritten(int stock, int requested)
    {
        if (stock < 0 || stock > 100 || requested < 0 || requested > 100) return null;
        return stock < requested ? stock : requested;
    }

    static void Bench(string label, Func<int, int, int?> pick)
    {
        // Same delegate call, inputs and checksum. Discard two warmup rounds.
        double[] samples = new double[7];
        long sum = 0;
        const int passes = 50;
        for (int round = -2; round < samples.Length; round++)
        {
            sum = 0;
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < passes; i++)
            for (int s = 0; s <= 100; s++)
            for (int r = 0; r <= 100; r++)
                sum += pick(s, r) ?? -1;
            double time = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (round >= 0) samples[round] = time;
        }
        Check(sum == passes * 338350L, "benchmark result");
        Array.Sort(samples);
        Console.WriteLine($"Grant max {label}: median {samples[3]:F3} ms / {passes * 10201} calls, checksum {sum}");
    }
}
