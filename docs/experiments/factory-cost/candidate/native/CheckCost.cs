using FactorySimulator;
using System.Diagnostics;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
foreach (var (m, p, repeat) in new[] { (2, 2, 128), (32, 8, 32), (128, 2, 32), (128, 32, 8), (256, 16, 6), (1024, 4, 3) })
{
    var original = Workload.Create(m, p);
    var next = original with { Shifts = [new(1, 480, 1080)] };
    if (Factory.Calculate(next).Output != m * 50m * 540) throw new InvalidOperationException();
    Measure("validate", d => Factory.Validate(d));
    Measure("calculate", d => Factory.Calculate(d));
    void Measure(string name, Func<Draft, object> f)
    {
        for (int j = -1; j < 5; j++)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < repeat; i++)
                GC.KeepAlive(f(i % 2 == 0 ? original : next));
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds / repeat;
            long perCall = (GC.GetAllocatedBytesForCurrentThread() - bytes) / repeat;
            if (j >= 0) Console.WriteLine($"{m} {p} {name} {elapsed:F5} {perCall}");
        }
    }
}
