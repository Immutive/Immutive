using System;
using System.Diagnostics;
using Delivery;

public static class Program
{
    public static int Main(string[] args)
    {
#if REGRESSION
        try
        {
            InvariantRegression.Run();
            if (args.Length > 0)
            {
                for (int i = 0; i < 1000; ++i)
                    InvariantRegression.Run();
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                const int count = 10000;
                for (int i = 0; i < count; ++i)
                    InvariantRegression.Run();
                long elapsed = Stopwatch.GetTimestamp() - start;
                long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
                Console.WriteLine(FormattableString.Invariant($"{(double)elapsed / Stopwatch.Frequency * 1e9 / count:F2} {(double)allocated / count:F2}"));
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.GetType().FullName);
            return 7;
        }
#else
        return Window.TryCreate(10, 10, out _, out _) ? 0 : 1;
#endif
    }
}
