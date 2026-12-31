using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Replay;

internal static class Program
{
    private static readonly Arm[] Arms = Enum.GetValues<Arm>();

    private static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args is ["process", string name, string mode, string trialId])
        {
            ProcessCosts.Measure(Case.All.Single(t => t.Name == name), Enum.Parse<Arm>(mode), int.Parse(trialId));
            return;
        }
        if (args is not (["time"] or ["heap"] or ["check"]))
            throw new ArgumentException("Expected time, heap, check or process NAME ARM TRIAL");
        bool time = args[0] == "time";
        if (time) Console.WriteLine("runtime,test,arm,trial,order,n,nsOp,bytesOp,g0,g1,g2,pauseUs");
        else Console.WriteLine("runtime,test,arm,trial,order,parentsIn,childrenIn,charsCopied,parentsLive,childrenLive,bothB,outputB,releasedB");
        foreach (var test in Case.All)
        {
            foreach (Arm arm in Arms)
            {
                Work.Run(test, arm, verify: true);
                if (time) Time(test, arm, -1, -1);
                else Heap(test, arm, -1, -1);
            }
            for (int trial = 0; trial < (time ? 20 : args[0] == "heap" ? 4 : 1); trial++)
                for (int order = 0; order < Arms.Length; order++)
                {
                    int step = trial % 2 == 0 ? order : Arms.Length - 1 - order;
                    var arm = Arms[(trial / 2 + step) % Arms.Length];
                    if (time) Time(test, arm, trial, order);
                    else Heap(test, arm, trial, order);
                }
        }
    }

    private static void Time(Case test, Arm arm, int trial, int order)
    {
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        var pause = GC.GetTotalPauseDuration();
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        var result = Work.Run(test, arm);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalNanoseconds / Case.Count;
        double allocation = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)Case.Count;
        double paused = (GC.GetTotalPauseDuration() - pause).TotalMicroseconds;
        g0 = GC.CollectionCount(0) - g0;
        g1 = GC.CollectionCount(1) - g1;
        g2 = GC.CollectionCount(2) - g2;
        GC.KeepAlive(result);
        if (trial >= 0)
            Console.WriteLine($"{Environment.Version},{test.Name},{arm},{trial},{order},{Case.Count},{elapsed:F3},{allocation:F3},{g0},{g1},{g2},{paused:F1}");
    }

    internal static long Live()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(false);
    }

    // Ephemeron tables and their weak entries may need more than one
    // finalization/collection cycle after dropping the scope.
    private static long Settled()
    {
        Live();
        Live();
        return Live();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (long Both, long Output, int Parents, int Children) Sample(Case test, Arm arm)
    {
        var result = Work.Run(test, arm);
        long both = Settled();
        GC.KeepAlive(result.Scope);
        result.Scope = null;
        long output = Settled();
        var (parents, children) = result.Distinct();
        GC.KeepAlive(result);
        return (both, output, parents, children);
    }

    private static void Heap(Case test, Arm arm, int trial, int order)
    {
        long start = Settled();
        var (both, output, parents, children) = Sample(test, arm);
        long released = Settled();
        if (trial >= 0)
            Console.WriteLine($"{Environment.Version},{test.Name},{arm},{trial},{order},{test.Parents},{test.Children},{test.CopiedChars},{parents},{children},{both-start},{output-start},{released-start}");
    }
}
