using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Competitors;

internal static class Bench
{
    private static readonly List<Action> Jobs = [];
    private static bool checking;

    public static void Main(string[] args)
    {
        if (args is not ["--check" or "--forward" or "--reverse"])
            throw new ArgumentException("--check, --forward or --reverse");
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        checking = args[0] == "--check";
        Console.WriteLine($"runtime\t{Environment.Version}\t{RuntimeInformation.ProcessArchitecture}\t{Environment.ProcessorCount}");

        // 両方の検査を済ませてから、実装を呼ぶ順序を切り替える。比較の左右は常に同じ。
        Diff.DiffCases.Run();
        Views.ViewCases.Run();
        if (args[0] == "--reverse") Jobs.Reverse();
        foreach (var job in Jobs) job();
    }

    internal static void Feature(string test, string method, string observation) =>
        Console.WriteLine($"feature\t{test}\t{method}\t{observation}");

    internal static void Skip(string operation, int size, string scenario, string method, string reason) =>
        Console.WriteLine($"case\t{operation}\t{size}\t{scenario}\t{method}\t{reason}");

    internal static void Measure<T>(string operation, int size, string scenario, string method, Func<T> action)
    {
        var key = $"case\t{operation}\t{size}\t{scenario}\t{method}";
        Jobs.Add(() =>
        {
            GC.KeepAlive(action());
            if (checking)
            {
                Console.WriteLine($"{key}\tchecked");
                return;
            }

            // 速い計算では反復してタイマーの誤差を抑え、重い比較では一度に一つだけ測る。
            int repeats = 1;
            while (repeats < 524288 && Batch(action, repeats).Microseconds < 2000)
                repeats *= 2;
            const int samples = 7;
            var times = new double[samples];
            var bytes = new double[samples];
            for (int i = -2; i < samples; i++)
            {
                var batch = Batch(action, repeats);
                if (i < 0) continue;
                times[i] = batch.Microseconds / repeats;
                bytes[i] = (double)batch.Bytes / repeats;
            }
            Array.Sort(times);
            Array.Sort(bytes);
            Console.WriteLine($"{key}\tok\t{repeats}\t{times[samples / 2]:F6}\t{bytes[samples / 2]:F3}");
        });
    }

    private static (double Microseconds, long Bytes) Batch<T>(Func<T> action, int repeats)
    {
        T last = default!;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < repeats; i++) last = action();
        long ticks = Stopwatch.GetTimestamp() - start;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(last);
        return (ticks * 1_000_000.0 / Stopwatch.Frequency, allocated);
    }
}
