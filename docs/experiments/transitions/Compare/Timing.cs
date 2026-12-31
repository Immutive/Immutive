using System.Diagnostics;
using System.Globalization;
using Immutive.StateMachines.Verification;
using static Domain;

static class Timing
{
    private static readonly int[] Success = [1, 1, -2, 2, -1, -1];
    private static readonly Engine[] All = Enum.GetValues<Engine>();

    public static void Run()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Console.WriteLine("case,engine,trial,order,operations,ns_per_op,bytes_per_op,checksum");
        foreach (var name in new[] { "create_first", "success", "mix", "replay_graph", "native_graph" })
        {
            Engine[] engines = name == "native_graph" ? [Engine.Immutive] : All;
            for (int trial = -2; trial < 12; trial++)
            {
                long? reference = null;
                for (int i = 0; i < engines.Length; i++)
                {
                    int offset = (trial + 2) / 2;
                    int index = (offset + (trial % 2 == 0 ? i : engines.Length - 1 - i)) % engines.Length;
                    var sample = Measure(name, engines[index]);
                    reference ??= sample.Sum;
                    Require(reference == sample.Sum);
                    if (trial >= 0) Console.WriteLine($"{name},{engines[index]},{trial},{i},{sample.Count}," +
                        $"{sample.Nanoseconds / sample.Count:F3},{(double)sample.Bytes / sample.Count:F3},{sample.Sum}");
                }
            }
        }
    }

    static (long Sum, int Count, double Nanoseconds, long Bytes) Measure(string name, Engine engine)
    {
        var session = Start(engine);
        var machine = Existing.Build(false);
        var inputs = name == "success" ? Success : Mix;
        int count = name switch
        {
            "create_first" => 1024,
            "replay_graph" => 64,
            "native_graph" => 1024,
            _ => 8192 * inputs.Length
        };
        long sum = 0;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        switch (name)
        {
            case "create_first":
                for (int i = 0; i < count; i++) sum += Consume(Start(engine).Adjust(1));
                break;
            case "replay_graph":
                for (int i = 0; i < count; i++) sum += Checks.ReplayGraph(engine) ? 1 : 0;
                break;
            case "native_graph":
                for (int i = 0; i < count; i++)
                {
                    var graph = machine.Explore(Inputs, maxStates: 3);
                    var check = graph.EveryStep((s, u, r) => Existing.Read(r) == Expected(s, u));
                    sum += check.Verdict == Verdict.Satisfied ? 1 : 0;
                }
                break;
            default:
                for (int i = 0; i < 8192; i++)
                    foreach (int units in inputs)
                        sum += Consume(session.Adjust(units));
                break;
        }
        long ticks = Stopwatch.GetTimestamp() - start;
        return (sum, count, ticks * 1e9 / Stopwatch.Frequency, GC.GetAllocatedBytesForCurrentThread() - bytes);
    }

    private static int Consume(Result r) => r.State * 10 + (r.Accepted ? 5 : 0) + 2 * r.Calls + r.Payload;
}
