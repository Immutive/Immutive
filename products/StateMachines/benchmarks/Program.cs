using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StateMachines;

Console.WriteLine("case,sample,operations,hand_ns,api_ns,hand_bytes,api_bytes,checksum");
Local.Run();
Handling.Run();

Integrated.Run();

internal static class Benchmark
{
    public static void Compare(string name, int count, long expected, Func<long> hand, Func<long> api)
    {
        (double Ns, long Bytes) Time(Func<long> run)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            long score = run();
            double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (score != expected) throw new InvalidOperationException($"{name}: {score} != {expected}");
            return (ns / count, bytes);
        }

        for (int i = -4; i < 16; i++)
        {
            var first = Time(i % 2 == 0 ? hand : api);
            var second = Time(i % 2 == 0 ? api : hand);
            if (i < 0) continue;
            var (h, a) = i % 2 == 0 ? (first, second) : (second, first);
            Console.WriteLine(FormattableString.Invariant(
                $"{name},{i},{count},{h.Ns:F3},{a.Ns:F3},{h.Bytes},{a.Bytes},{expected}"));
        }
    }
}

internal enum Command { Add, Remove, Cancel }
internal readonly record struct Delta(int Amount);

internal static class Rule
{
    public static bool Valid(int value) => value is >= 0 and <= 2;
    public static int Next(int state, Command input) => input == Command.Add ? state + 1 : state - 1;
}

internal static class Local
{
    private const int Count = 1_000_000;
    private readonly struct CounterRule : ITransitionRule<int, Command>
    {
        public bool IsValid(int state) => Rule.Valid(state);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Decision<int> Decide(int state, Command input) => input == Command.Cancel
            ? Decision<int>.Reject("cancelled") : Decision<int>.Accept(Rule.Next(state, input));
    }

    private static readonly CounterRule Counter = new();
    private static readonly Transition<int, Command> Machine = new(1,
        static (state, input) => Counter.Decide(state, input), Rule.Valid);

    public static void Run()
    {
        foreach (int source in new[] { -1, 0, 1, 2, 3 })
        foreach (var input in Enum.GetValues<Command>())
        {
            var hand = Step(source, input);
            var api = Machine.Step(source, input);
            var value = Counter.Step(source, input);
            if ((value.State, value.Error) != hand || value.Accepted != (hand.Error == null))
                throw new InvalidOperationException("Value rule mismatch");
            if ((api.State, api.Error) != hand || api.Accepted != (hand.Error == null))
                throw new InvalidOperationException("Local transition mismatch");
        }

        // Each cycle ends at 1. Mixed includes two cancellations and both out-of-range targets.
        Command[] accepted = [Command.Add, Command.Remove, Command.Remove, Command.Add];
        Command[] mixed = [Command.Add, Command.Add, Command.Cancel, Command.Remove,
                           Command.Remove, Command.Remove, Command.Cancel, Command.Add];
        Benchmark.Compare("local-accepted", Count, Count / 4 * 8, () => Hand(accepted), () => Api(accepted));
        int cycle = 8 + 4 + 2 * "cancelled".Length + 2 * "Invalid target state.".Length;
        Benchmark.Compare("local-mixed", Count, Count / 8 * cycle, () => Hand(mixed), () => Api(mixed));
        Benchmark.Compare("rule-accepted", Count, Count / 4 * 8, () => Hand(accepted), () => Value(accepted));
        Benchmark.Compare("rule-mixed", Count, Count / 8 * cycle, () => Hand(mixed), () => Value(mixed));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (int State, string? Error) Step(int state, Command input)
    {
        if (!Rule.Valid(state)) return (state, "Invalid source state.");
        if (input == Command.Cancel) return (state, "cancelled");
        int next = Rule.Next(state, input);
        return Rule.Valid(next) ? (next, null) : (state, "Invalid target state.");
    }

    private static long Hand(Command[] inputs)
    {
        int state = 1;
        long sum = 0;
        for (int i = 0; i < Count; i++)
        {
            var result = Step(state, inputs[i & (inputs.Length - 1)]);
            state = result.State;
            sum += state + (result.Error?.Length ?? 1);
        }
        return sum;
    }

    private static long Api(Command[] inputs)
    {
        int state = Machine.Initial;
        long sum = 0;
        for (int i = 0; i < Count; i++)
        {
            var result = Machine.Step(state, inputs[i & (inputs.Length - 1)]);
            state = result.State;
            sum += state + (result.Error?.Length ?? 1);
        }
        return sum;
    }

    private static long Value(Command[] inputs)
    {
        int state = Machine.Initial;
        long sum = 0;
        for (int i = 0; i < Count; i++)
        {
            var result = Counter.Step(state, inputs[i & (inputs.Length - 1)]);
            state = result.State;
            sum += state + (result.Error?.Length ?? 1);
        }
        return sum;
    }
}
