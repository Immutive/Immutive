using System.Diagnostics;
using System.Globalization;
using MathNet.Numerics.Statistics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
foreach (int width in new[] { 16, 512 })
{
    double[] input = Enumerable.Range(0, width).Select(i => (double)(i * 31 % 509)).ToArray();
    MovingStatistics window = new(width, input);
    void Time(string op, int count, Func<int, double> act)
    {
        double consume = 0;
        for (int i=0; i<Math.Min(count,4096); ++i) consume += act(i);
        GC.Collect();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long begin = Stopwatch.GetTimestamp();
        for (int i=0; i<count; ++i) consume += act(i);
        long end = Stopwatch.GetTimestamp();
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        GC.KeepAlive(consume);
        Console.WriteLine($"{args[0]},{args[1]},{width},{op},{count},{(end-begin)*1e9/Stopwatch.Frequency/count:F2},{(double)bytes/count:F2},");
    }
    Time("create", 10000, i => { var x = new MovingStatistics(width); GC.KeepAlive(x); return x.WindowSize; });
    Time("push", 131072, i => { window.Push(i * 17 % 521); return window.Mean; });
#if S3
    double[] good = [1,2,3,4,5,6,7,8], bad = [1,2,3,4,5,6,7,double.NaN];
    Time("accept8", 8192, i => window.TryPushFiniteRange(good) ? window.Mean : throw new Exception());
    Time("reject8", 8192, i => !window.TryPushFiniteRange(bad) ? window.Mean : throw new Exception());
    Time("fork", 8192, i => { var x = window.Fork(); GC.KeepAlive(x); return x.Mean; });
    Time("capture", 8192, i => { var x = window.CaptureWindow(); GC.KeepAlive(x); return x.Count; });
    WindowSnapshot key = new MovingStatistics(width, input).CaptureWindow();
    WindowSnapshot probe = new MovingStatistics(width, input).CaptureWindow();
    var map = new Dictionary<WindowSnapshot,int>{{key,1}};
    Time("lookup", 32768, i => map[probe]);
    foreach (string op in new[] {"forkSaved", "captureSaved"})
    {
        object[] roots = new object[4096];
        long before = GC.GetTotalMemory(true);
        for (int i=0; i<roots.Length; ++i)
        {
            window.Push(i);
            roots[i] = op == "forkSaved" ? window.Fork() : window.CaptureWindow();
        }
        long retained = GC.GetTotalMemory(true)-before;
        GC.KeepAlive(roots);
        GC.KeepAlive(window);
        Console.WriteLine($"{args[0]},{args[1]},{width},{op},{roots.Length},,,{retained}");
    }
    // Supplement only. Retrying rejection can otherwise keep hitting a reversal.
    var phases = new MovingStatistics[Math.Max(32, width)];
    var wave = new MovingStatistics(width, input);
    for (int i=0; i<phases.Length; i++)
    {
        phases[i] = wave.Fork();
        wave.Push(i);
    }
    Time("rejectVaried", 8192, i => {
        var candidate = phases[i % phases.Length];
        return candidate.TryPushFiniteRange(bad) ? throw new Exception() : candidate.Mean;
    });
#endif
}
