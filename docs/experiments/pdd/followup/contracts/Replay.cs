using System;
public static class Replay
{
    public static void Run()
    {
        if (!(V0.Slots.TryCreate(63, 1, true, out _, out _))) throw new Exception("Witness 1");
        if (!(!V0.Slots.TryCreate(-2147483648, 0, true, out _, out _))) throw new Exception("Witness 2");
        if (!(V0.Slots.TryCreate(2, 2, false, out _, out _) == true && V1.Slots.TryCreate(2, 2, false, out _, out _) == false)) throw new Exception("Witness 3");
        if (!(V0.Slots.TryCreate(63, 1, true, out _, out _) == true && V2.Slots.TryCreate(63, 1, true, out _, out _) == false)) throw new Exception("Witness 4");
        if (!(V0.Slots.TryCreate(1, 2, false, out _, out _) == false && V3.Slots.TryCreate(1, 2, false, out _, out _) == true)) throw new Exception("Witness 5");
        if (!(V0.Slots.TryCreate(32, 1, true, out _, out _) && !V0.Slots.TryCreate(32, V0.Slots.Increment(1), true, out _, out _))) throw new Exception("Witness 6");
        if (!(V0.Shipment.TryCreate(3, 1, out _, out _))) throw new Exception("Witness 7");
        if (!(!V0.Shipment.TryCreate(-2, 0, out _, out _))) throw new Exception("Witness 8");
        if (!(V0.Shipment.TryCreate(8, 8, out _, out _) == true && V1.Shipment.TryCreate(8, 8, out _, out _) == false)) throw new Exception("Witness 9");
        if (!(V0.Counter.TryCreate(0, out _, out _))) throw new Exception("Witness 10");
        if (!(!V0.Counter.TryCreate(-1, out _, out _))) throw new Exception("Witness 11");
        if (!(V0.Counter.TryCreate(2147483647, out _, out _) && !V0.Counter.TryCreate(V0.Counter.Increment(2147483647), out _, out _))) throw new Exception("Witness 12");
        if (!(!V0.Slots.TryCreate(1048576, 4, false, out _, out _))) throw new Exception("Witness 13");
        if (!(!V0.Slots.TryCreate(-2, -2147483520, false, out _, out _))) throw new Exception("Witness 14");
        if (!(!V0.Slots.TryCreate(-2147450882, 32768, false, out _, out _))) throw new Exception("Witness 15");
        if (!(!V0.Slots.TryCreate(46, 5, true, out _, out _))) throw new Exception("Witness 16");
        if (!(V0.Slots.TryCreate(1, 1, false, out _, out _) && !V1.Slots.TryCreate(1, 1, false, out _, out _))) throw new Exception("Witness 17");

        int pairs = 0, loss = 0;
        for (int c = 0; c <= 65; c++)
        for (int u = 0; u <= 65; u++)
        foreach(bool stop in new[]{false,true})
        {
            bool intended = c is >= 1 and <= 64 && u >= 1 && u <= (stop ? 1 : c);
            bool live = V0.Slots.TryCreate(c, u, stop, out _, out var old);
            bool changed = V6.Slots.TryCreate(c, u, stop, out _, out var next);
            if (intended != live || live != changed || Reduced(c, u, stop) != intended ||
                V0.Slots.Reset(u) != 1 || (live && !V0.Slots.TryCreate(c, V0.Slots.Reset(u), stop, out _, out _)))
                throw new Exception("Boundary or update disagrees");
            if (next.Count != old.Count) loss++;
            pairs++;
        }
        if (loss != 132) throw new Exception("Missing diagnostic difference");
        Console.WriteLine($"replayed {pairs} inputs, acceptance mismatches 0, diagnostic differences {loss}");
    }

    static bool Reduced(int Capacity, int Used, bool Paused) => (Capacity <= 64) && (Used >= 1) && (Used <= Capacity) && ((!Paused) || (Used == 1));
}
