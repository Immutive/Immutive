// Synchronous call to the public parser. No image I/O, logging, or UI operations.
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using ImageResizer.Models;

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
string[][] samples =
[
    ["-w", "120", "-h", "0", "sample.png"],
    ["--width", "2147483648", "sample.png"],
    ["-w", "0.125", "--height", "1", "sample.png"],
    ["--height", "0", "sample.png"],
    ["-h", "78", "sample.png"],
    ["--width", "-0.25", "sample.png"],
];
int Run(int count)
{
    var failures = 0;
    for (int i = 0; i < count; ++i)
    {
        var result = CliOptions.Parse(samples[i % samples.Length]);
        failures += result.ParseErrors.Count;
    }
    return failures;
}
long Live()
{
    GC.Collect();
    GC.WaitForPendingFinalizers();
    return GC.GetTotalMemory(true);
}
object Measure(int n)
{
    var live = Live();
    var bytes = GC.GetAllocatedBytesForCurrentThread();
    var start = Stopwatch.GetTimestamp();
    int errors = Run(n);
    var duration = Stopwatch.GetElapsedTime(start);
    var allocation = GC.GetAllocatedBytesForCurrentThread() - bytes;
    var delta = Live() - live;
    return new { n, errors, ns = duration.TotalNanoseconds / n, bytes = allocation / (double)n, live_delta = delta };
}
var first = Measure(1);
if (Run(1200) != 600) throw new InvalidOperationException("unexpected diagnostics");
var repeat = Measure(12000);
Console.WriteLine(JsonSerializer.Serialize(new { variant = args[0], first, repeat }));
