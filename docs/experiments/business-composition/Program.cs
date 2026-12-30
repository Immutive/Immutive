using System.Diagnostics;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Receivers.Check();
await Orders.Check();

internal static class Test
{
    internal static void Expect(bool success, string reason)
    {
        if (!success) throw new InvalidOperationException(reason);
    }

    // Same inputs per pair. Validate before timing and keep both results observable.
    internal static void Compare<T>(string name, int count, Func<T> manual, Func<T> composed)
    {
        T Measure(string method, Func<T> call, int round)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            T last = default!;
            for (int i = 0; i < count; i++) last = call();
            var ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / count;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (round >= 0)
                Console.WriteLine($"{name},{round},{method},{count},{ns:F1},{(double)bytes / count:F1}");
            return last;
        }
        for (int round = -1; round < 6; round++)
        {
            bool first = (round & 1) == 0;
            var a = Measure(first ? "manual" : "composed", first ? manual : composed, round);
            var b = Measure(first ? "composed" : "manual", first ? composed : manual, round);
            Expect(EqualityComparer<T>.Default.Equals(a, b), name);
        }
    }
}
