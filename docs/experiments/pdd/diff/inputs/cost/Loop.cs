using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Delivery;

static class Probe
{
    private const int Width = 60;
    private const int Count = Width * Width;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (double ns, double bytes) Pass(bool warmup)
    {
        int accepted = 0;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 1; i <= Width; ++i)
            for (int j = 1; j <= Width; ++j)
                if (Window.TryCreate(warmup ? 0 : i, warmup ? 1 : j, out _, out _)) ++accepted;
        long elapsed = Stopwatch.GetTimestamp() - start;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (accepted != (warmup ? Count : Width * (Width + 1) / 2))
            throw new Exception("Unexpected number of accepted inputs");
        return (elapsed * 1e9 / Stopwatch.Frequency / Count, (double)bytes / Count);
    }

    static void Main()
    {
        if (Window.TryCreate(1, 0, out _, out _)) throw new Exception("Wrong rejection");
        Pass(true);
        var first = Pass(false);
        var again = Pass(false);
        Console.WriteLine(FormattableString.Invariant($"{first.ns:F2} {first.bytes:F2} {again.ns:F2} {again.bytes:F2}"));
    }
}
