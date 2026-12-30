using System.Diagnostics;
using System.Globalization;
using MathNet.Numerics.Statistics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
foreach (int width in new[] {16,512})
foreach (int every in new[] {0,64,32,8,1})
{
    int limit = 16384;
    var input = new MovingStatistics(width, Enumerable.Range(0, width).Select(i => (double)i));
    var keep = new WindowSnapshot[every == 0 ? 0 : limit / every];
    double Sample(int n)
    {
        int k = 0;
        double sum = 0;
        for (int i = 1; i <= n; i++)
        {
            input.Push(i*17 % 521);
            sum += input.Mean;
            if (every > 0 && i % every == 0) keep[k++] = input.CaptureWindow();
        }
        return sum;
    }
    Sample(2048);
    Array.Clear(keep);
    GC.Collect();
    long before = GC.GetAllocatedBytesForCurrentThread();
    long t = Stopwatch.GetTimestamp();
    double result = Sample(limit);
    long elapsed = Stopwatch.GetTimestamp() - t;
    long bytes = GC.GetAllocatedBytesForCurrentThread()-before;
    if (every>0 && keep.Any(x => x.Count != width)) throw new Exception();
    GC.KeepAlive(keep);
    Console.WriteLine($"{args[0]},{args[1]},{width},{every},{elapsed*1e9/Stopwatch.Frequency/limit:F2},{(double)bytes/limit:F3},{result:R}");
}
