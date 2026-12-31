using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Entry = Immutive.StateMachines.Recovery.JournalEntry<int, Command, Delta>;
using Result = (Immutive.StateMachines.Recovery.ExecutionStatus Status, int State);

/// <summary>Fresh in-memory journals. Both paths keep every receipt until the stream ends.</summary>
internal static class Integrated
{
    private const int Streams = 32;
    private const int Length = 192;
    private const int Count = Streams * Length;
    private const string Resource = "counter";
    private const string Definition = "counter/v1";
    private const Guarantee Goal = Guarantee.AtMostOnce;
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private static readonly Assumptions Bounds = new(Window, TimeSpan.FromSeconds(10), true);
    private static readonly ReceiverContract Endpoint = new(ReplaySafety.Deduplicated, TimeSpan.FromHours(24));
    private static readonly string[] Ids = Enumerable.Range(1, Length)
        .Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();

    private enum Scenario { Sync, Recovery, Async }

    private static Decision<int, Delta> Decide(int state, Command input)
    {
        if (input == Command.Cancel) return Decision.Reject("cancelled");
        int next = Rule.Next(state, input);
        return Decision.Accept(next, new Delta(next - state));
    }

    private static Operation<int, Command, Delta> Define() =>
        new(new Transition<int, Command, Delta>(1, Decide, Rule.Valid), Definition, Bounds, Goal);

    public static void Run()
    {
        // Pay the cost of building the operation and binding an empty journal, without I/O.
        var receiver = new Receiver(false);
        _ = Ids.Length;
        long Initialize(bool api)
        {
            for (int i = 0; i < Count; i++)
                GC.KeepAlive(api
                    ? Define().Bind(new OperationJournal<int, Command, Delta>(Resource, 1), receiver, TimeProvider.System)
                    : new Hand(receiver));
            return Count;
        }
        Benchmark.Compare("integrated-init", Count, Count, () => Initialize(false), () => Initialize(true));

        foreach (var mode in Enum.GetValues<Scenario>())
        {
            // Average committed state is 1.5. Also count dispatch attempts and distinct receipts.
            long expected = Count * (mode == Scenario.Recovery ? 9 : 7) / 2;
            Benchmark.Compare("integrated-" + mode.ToString().ToLowerInvariant(), Count, expected,
                () => Batch(false, mode), () => Batch(true, mode));
        }
    }

    // The async case measures the completed ValueTask path. Only recovery loses the first receipt.
    private static long Batch(bool api, Scenario mode)
    {
        long score = 0;
        for (int stream = 0; stream < Streams; stream++)
        {
            var receiver = new Receiver(mode == Scenario.Recovery);
            var runner = api ? Define().Bind(new OperationJournal<int, Command, Delta>(Resource, 1),
                receiver, TimeProvider.System) : null;
            var hand = api ? null : new Hand(receiver);
            int state = 1;
            for (int i = 0; i < Length; i++)
            {
                string id = Ids[i];
                Command input = i % 2 == 0 ? Command.Add : Command.Remove;
                Result result;
                if (api)
                {
                    var first = mode == Scenario.Async
                        ? runner!.ExecuteAsync(id, i, input).GetAwaiter().GetResult()
                        : runner!.Execute(id, i, input);
                    result = (first.Status, first.State);
                }
                else
                {
                    result = mode == Scenario.Async
                        ? hand!.ExecuteAsync(id, i, input).GetAwaiter().GetResult()
                        : hand!.Execute(id, i, input);
                }
                if (mode == Scenario.Recovery)
                {
                    if (result != (ExecutionStatus.Uncertain, state)) throw new InvalidOperationException();
                    if (api)
                    {
                        var resumed = runner!.Resume(id);
                        result = (resumed.Status, resumed.State);
                    }
                    else result = hand!.Resume(id);
                }
                int expected = i % 2 == 0 ? 2 : 1;
                if (result != (ExecutionStatus.Completed, expected)) throw new InvalidOperationException();
                state = result.State;
                score += state;
            }
            var snapshot = api ? runner!.Current : hand!.Current;
            if (snapshot != new ResourceSnapshot<int>(Length, 1, null)) throw new InvalidOperationException();
            score += receiver.Check();
        }
        return score;
    }

    private sealed class Receiver(bool loseFirst) : IReceiver<Delta>
    {
        private readonly Dictionary<RequestKey, Delta> receipts = new(Length);
        private int calls;
        public ReceiverContract Contract => Endpoint;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public EffectOutcome Apply(RequestKey key, Delta effect, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            calls++;
            if (receipts.TryAdd(key, effect))
                return loseFirst ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
            if (receipts[key] != effect) throw new InvalidOperationException();
            return EffectOutcome.Confirmed;
        }

        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, Delta effect, CancellationToken cancellationToken)
            => new(Apply(key, effect, cancellationToken));

        public int Check()
        {
            if (receipts.Count != Length || calls != (loseFirst ? 2 : 1) * Length)
                throw new InvalidOperationException();
            for (int i = 0; i < Length; i++)
                if (receipts[new(Resource, Ids[i])].Amount != (i % 2 == 0 ? 1 : -1))
                    throw new InvalidOperationException();
            return calls + receipts.Count;
        }
    }

    // Specialized for new requests, one serialized resource and at most one immediately retried
    // lost reply. Invalid calls throw. This comparison does not measure arbitrary-history recovery.
    private sealed class Hand(Receiver receiver)
    {
        private readonly Dictionary<string, Entry> history = new(StringComparer.Ordinal);
        private readonly Lock gate = new();
        private ResourceSnapshot<int> current = new(0, 1, null);
        private int busy;

        public ResourceSnapshot<int> Current
        {
            get { lock (gate) return current; }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) throw new InvalidOperationException();
        }

        private Entry Begin(string id, long expectedVersion, Command input, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            var (version, state, pending) = Current;
            if (history.ContainsKey(id) || version != expectedVersion || version == long.MaxValue ||
                pending != null || !Rule.Valid(state) || input == Command.Cancel || receiver.Contract != Endpoint)
                throw new InvalidOperationException();
            int next = Rule.Next(state, input);
            if (!Rule.Valid(next)) throw new InvalidOperationException();
            var entry = new Entry(new(Resource, id), Definition, version, state, input, next,
                new Delta(next - state), Bounds, Goal, Endpoint, TimeProvider.System.GetUtcNow(),
                ExecutionStatus.Uncertain);
            lock (gate)
            {
                history.Add(id, entry);
                current = new(version, state, id);
            }
            return entry;
        }

        private Result Finish(in Entry entry, EffectOutcome result)
        {
            if (result != EffectOutcome.Confirmed) return (ExecutionStatus.Uncertain, entry.Before);
            lock (gate)
            {
                history[entry.Key.RequestId] = entry with { Status = ExecutionStatus.Completed };
                current = new(entry.Version + 1, entry.After, null);
            }
            return (ExecutionStatus.Completed, entry.After);
        }

        public Result Execute(string id, long expectedVersion, Command input, CancellationToken token = default)
        {
            Enter();
            try
            {
                var entry = Begin(id, expectedVersion, input, token);
                return Finish(entry, receiver.Apply(entry.Key, entry.Effect, token));
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public async ValueTask<Result> ExecuteAsync(string id, long expectedVersion, Command input,
            CancellationToken token = default)
        {
            Enter();
            try
            {
                var entry = Begin(id, expectedVersion, input, token);
                var result = await receiver.ApplyAsync(entry.Key, entry.Effect, token).ConfigureAwait(false);
                return Finish(entry, result);
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public Result Resume(string id, CancellationToken token = default)
        {
            Enter();
            try
            {
                token.ThrowIfCancellationRequested();
                ArgumentException.ThrowIfNullOrWhiteSpace(id);
                var entry = history[id];
                if (entry.Status != ExecutionStatus.Uncertain ||
                    entry.Definition != Definition || entry.Assumptions != Bounds || entry.Guarantee != Goal ||
                    entry.Receiver != receiver.Contract ||
                    !Rule.Valid(entry.Before) || !Rule.Valid(entry.After))
                    throw new InvalidOperationException();
                // A one-hour retry window plus ten seconds of delay fit strictly inside 24-hour retention.
                var elapsed = TimeProvider.System.GetUtcNow() - entry.Started;
                if (elapsed < TimeSpan.Zero || elapsed > Window) throw new InvalidOperationException();
                return Finish(entry, receiver.Apply(entry.Key, entry.Effect, token));
            }
            finally { Volatile.Write(ref busy, 0); }
        }
    }
}
