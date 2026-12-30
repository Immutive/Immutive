using System;
using System.Diagnostics;
using System.Globalization;
#if ORIGINAL
using MathNet.Numerics.Statistics;
#else
using StandaloneProbe;
#endif
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var w = new MovingStatistics(2);
w.PushRange(new double[] { 0.1, 0.2, 0.2 });
Console.Error.WriteLine($"{typeof(MovingStatistics).Assembly.GetName().Name}: Var={w.Variance:R}, SD={w.StandardDeviation:R}");
w = new MovingStatistics(3);
w.PushRange(new double[] { 1, 2, double.NaN, 1, 2, 3 });
Console.Error.WriteLine($"After NaN: Var={w.Variance:R}, Count={w.Count}");
const int n = 65536;
var seq = new double[n];
var rnd = new Random(521);
foreach (var scenario in new[]{"ascending","random","constant","periodic"})
{
    for (int i = 0; i < n; i++) seq[i] = scenario switch {
        "ascending" => i, "random" => rnd.Next(-100000,100000), "constant" => 5, _ => i*17%521 };
    w = new MovingStatistics(512);
    for(int i=0;i<4096;i++) w.Push(seq[i]);
    double sum=0;
    GC.Collect();
    long mem=GC.GetAllocatedBytesForCurrentThread();
    long t = Stopwatch.GetTimestamp();
    for (int i=0;i<n;i++){w.Push(seq[i]);sum+=w.Mean;}
    long diff = Stopwatch.GetTimestamp()-t;
    long bytes = GC.GetAllocatedBytesForCurrentThread()-mem;
    Console.WriteLine($"{args[0]},{args[1]},{scenario},{1e9*diff/n/Stopwatch.Frequency:F2},{bytes/(double)n},{sum:R},{w.Minimum:R},{w.Maximum:R},{w.Variance:R}");
}
