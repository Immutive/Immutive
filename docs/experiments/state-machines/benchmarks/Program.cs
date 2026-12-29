using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StateMachines;
using Entry = Immutive.StateMachines.Checkpoint<int, Command, Delta>;

Console.WriteLine("case,sample,operations,hand_ns,alpha_ns,hand_bytes,alpha_bytes,checksum");
Local.Run();
Durable.Run();
Integrated.Run();

internal static class Benchmark
{
    public static void Compare(string name, int count, long expected, Func<long> hand, Func<long> alpha)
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
            var first = Time(i % 2 == 0 ? hand : alpha);
            var second = Time(i % 2 == 0 ? alpha : hand);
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
    private static readonly StateMachine<int, Command> Machine = new(1,
        static (state, input) => Counter.Decide(state, input), Rule.Valid);

    public static void Run()
    {
        foreach (int source in new[] { -1, 0, 1, 2, 3 })
        foreach (var input in Enum.GetValues<Command>())
        {
            var hand = Step(source, input);
            var alpha = Machine.Step(source, input);
            var value = Counter.Step(source, input);
            if ((value.State, value.Error) != hand || value.Accepted != (hand.Error == null))
                throw new InvalidOperationException("Value rule mismatch");
            if ((alpha.State, alpha.Error) != hand || alpha.Accepted != (hand.Error == null))
                throw new InvalidOperationException("Local transition mismatch");
        }

        // Each cycle ends at 1. Mixed includes two cancellations and both out-of-range targets.
        Command[] accepted = [Command.Add, Command.Remove, Command.Remove, Command.Add];
        Command[] mixed = [Command.Add, Command.Add, Command.Cancel, Command.Remove,
                           Command.Remove, Command.Remove, Command.Cancel, Command.Add];
        Benchmark.Compare("local-accepted", Count, Count / 4 * 8, () => Hand(accepted), () => Alpha(accepted));
        int cycle = 8 + 4 + 2 * "cancelled".Length + 2 * "Invalid target state.".Length;
        Benchmark.Compare("local-mixed", Count, Count / 8 * cycle, () => Hand(mixed), () => Alpha(mixed));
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

    private static long Alpha(Command[] inputs)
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

internal static class Durable
{
    private const string Definition = "counter-v1";
    private static readonly Port Store = new();
    private static readonly DurableMachine<int, Command, Delta> Machine = new(
        new StateMachine<int, Command, Delta>(1, Decide, Rule.Valid), Definition, Store, Store);

    private static Decision<int, Delta> Decide(int state, Command input)
    {
        if (input == Command.Cancel) return Decision<int, Delta>.Reject("cancelled");
        int next = Rule.Next(state, input);
        return Decision<int, Delta>.Accept(next, new Delta(next - state));
    }

    public static void Run()
    {
        var ids = Enumerable.Range(1, 50_000).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();
        foreach (bool lost in new[] { false, true })
        {
            long Batch(Func<string, int, Command, int> run)
            {
                long sum = 0;
                for (int i = 0; i < ids.Length; i++)
                {
                    Store.Reset(lost);
                    var input = i % 2 == 0 ? Command.Add : Command.Remove;
                    int state = run(ids[i], 1, input);
                    sum += Store.Check(ids[i], input, state);
                }
                return sum;
            }

            // Mean final state 1, mean delta 0, one or two dispatches per request.
            Benchmark.Compare(lost ? "durable-recovery" : "durable-normal", ids.Length,
                ids.Length * (lost ? 3 : 2), () => Batch(Hand), () => Batch(Alpha));
        }
    }

    private static int Alpha(string id, int state, Command input)
    {
        var result = Machine.Submit(id, state, input);
        if (result.Status == ExecutionStatus.Uncertain && result.State == state) result = Machine.Resume(id);
        return result.Status == ExecutionStatus.Completed ? result.State : throw new InvalidOperationException();
    }

    // Specialized for fresh requests to a deduplicating endpoint and at most one lost receipt.
    private static int Hand(string id, int state, Command input)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (Store.Load(id) != null || !Rule.Valid(state) || input == Command.Cancel)
            throw new InvalidOperationException();
        int next = Rule.Next(state, input);
        var entry = new Entry(Definition, id, state, input, next, new Delta(next - state),
            Store.ReplaySafety, CheckpointStage.Prepared);
        if (!Rule.Valid(next) || !Store.TryCreate(entry) ||
            !Store.TryAdvance(id, CheckpointStage.Prepared, CheckpointStage.Dispatching))
            throw new InvalidOperationException();
        if (Store.Apply(id, entry.Effect) == EffectOutcome.Unknown)
        {
            entry = Store.Load(id) ?? throw new InvalidOperationException();
            if (entry.RequestId != id || entry.Definition != Definition || entry.Stage != CheckpointStage.Dispatching ||
                entry.ReplaySafety != ReplaySafety.Deduplicated || Store.ReplaySafety != entry.ReplaySafety ||
                !Rule.Valid(entry.Before) || !Rule.Valid(entry.After) ||
                Store.Apply(id, entry.Effect) != EffectOutcome.Confirmed)
                throw new InvalidOperationException();
        }
        return Store.TryAdvance(id, CheckpointStage.Dispatching, CheckpointStage.Completed)
            ? entry.After : throw new InvalidOperationException();
    }
}

// Reuse a single slot, including the independent receiver receipt, across isolated jobs.
internal sealed class Port : ITransitionStore<int, Command, Delta>, IEffectHandler<Delta>
{
    private Entry? saved;
    private (string Id, Delta Effect)? receipt;
    private bool loseFirst;
    private int calls;
    public ReplaySafety ReplaySafety => ReplaySafety.Deduplicated;

    public void Reset(bool lost) => (saved, receipt, loseFirst, calls) = (null, null, lost, 0);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public Entry? Load(string requestId) => saved?.RequestId == requestId ? saved : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool TryCreate(in Entry checkpoint)
    {
        if (saved != null) return false;
        saved = checkpoint;
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool TryAdvance(string requestId, CheckpointStage expected, CheckpointStage next)
    {
        if (saved is not { } entry || entry.RequestId != requestId || entry.Stage != expected) return false;
        saved = entry with { Stage = next };
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public EffectOutcome Apply(string requestId, Delta effect)
    {
        if (receipt is null) receipt = (requestId, effect);
        else if (receipt.Value != (requestId, effect)) throw new InvalidOperationException();
        return ++calls == 1 && loseFirst ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }

    public int Check(string id, Command input, int state)
    {
        if (saved is not { Stage: CheckpointStage.Completed } entry || entry.RequestId != id ||
            entry.Input != input || entry.Before != 1 || state != (input == Command.Add ? 2 : 0) ||
            entry.After != state || entry.Effect.Amount != state - 1 || receipt is null || receipt.Value != (id, entry.Effect) ||
            calls != (loseFirst ? 2 : 1)) throw new InvalidOperationException();
        return state + entry.Effect.Amount + calls;
    }
}
