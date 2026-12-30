using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Tasks.Sources;
using Immutive.StateMachines;
using static Immutive.StateMachines.ExecutionStatus;
using Entry = Immutive.StateMachines.JournalEntry<int, int, int>;
using Journal = Immutive.StateMachines.OperationJournal<int, int, int>;
using Operation = Immutive.StateMachines.Operation<int, int, int>;
using Result = (Immutive.StateMachines.ExecutionStatus Status, int State);

internal static class Program
{
    private const string Name = "counter/v1";
    private static readonly Assumptions Bounds = new(TimeSpan.FromHours(1), TimeSpan.FromSeconds(2), true);
    private static readonly ReceiverContract Policy = new(ReplaySafety.Deduplicated, TimeSpan.FromDays(1));
    private static readonly string[] Ids = Enumerable.Range(0, 4096).Select(i => i.ToString()).ToArray();
    private static readonly Operation Shared = Define();

    private static Operation Define() => new(new StateMachine<int, int, int>(0,
        static (state, input) => input == 1 ? Decision<int, int>.Accept(state + 1, input) : Decision<int, int>.Reject("input"),
        Valid), Name, Bounds, Guarantee.AtMostOnce);

    private static bool Valid(int state) => state is >= 0 and <= 1024;
    private static void Require(bool value, [CallerArgumentExpression(nameof(value))] string? expression = null)
    {
        if (!value) throw new InvalidOperationException($"Study contract failed for {expression}");
    }

    // A genuinely incomplete ValueTask. Signal it from the measuring thread after the call
    // has unwound. This excludes scheduler variance and measures allocations on that thread.
    private sealed class Port : IReceiver<int>, IValueTaskSource<EffectOutcome>
    {
        private ManualResetValueTaskSourceCore<EffectOutcome> source;
        internal int Calls;
        internal bool Throw;
        public ReceiverContract Contract => Policy;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Require(effect == 1 && key.RequestId == Ids[Calls++]);
            if (Throw) throw new IOException();
            return EffectOutcome.Confirmed;
        }

        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token)
        {
            Apply(key, effect, token);
            source.Reset();
            return new(this, source.Version);
        }

        internal T Release<T>(ValueTask<T> attempt)
        {
            Require(!attempt.IsCompleted);
            source.SetResult(EffectOutcome.Confirmed);
            Require(attempt.IsCompletedSuccessfully);
            return attempt.Result;
        }

        public EffectOutcome GetResult(short token) => source.GetResult(token);
        public ValueTaskSourceStatus GetStatus(short token) => source.GetStatus(token);
        public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
            source.OnCompleted(continuation, state, token, flags);
    }

    // Specialized hand version for a stream of fresh increments (and completed duplicate IDs).
    // No recovery is timed here. Reopened histories below contain confirmed increments only.
    private sealed class Hand
    {
#if COMPACT_HAND
        // The operation, receiver and policy are fixed for this counter. Completed
        // duplicates need only enough information to compare and return a receipt.
        private readonly Dictionary<string, (long Version, int Input, int After)> index;
        private Entry pending;
#else
        private readonly Dictionary<string, Entry> index = new(StringComparer.Ordinal);
#endif
        private readonly Lock gate = new();
        private readonly string resource;
        private readonly Port port;
        private readonly Action<Entry>? append;
        private ResourceSnapshot<int> current;
        private int busy;

        internal Hand(string resource, Port port, Action<Entry>? append = null, Entry[]? log = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(resource);
            this.resource = resource;
            this.port = port;
            this.append = append;
#if COMPACT_HAND
            index = new((log?.Length ?? 0) / 2, StringComparer.Ordinal);
#endif
            if (log is null) return;

            foreach (var row in log)
            {
                if (row.Key.ResourceId != resource || string.IsNullOrWhiteSpace(row.Key.RequestId) ||
                    row.Definition != Name || row.Receiver != Policy || row.Assumptions != Bounds ||
                    row.Guarantee != Guarantee.AtMostOnce || row.Version != current.Version ||
                    row.Before != current.State) throw new InvalidDataException();
                if (row.Status == Uncertain)
                {
                    if (current.PendingRequestId != null || index.ContainsKey(row.Key.RequestId))
                        throw new InvalidDataException();
                }
                else if (row.Status != Completed || row.Key.RequestId != current.PendingRequestId ||
#if COMPACT_HAND
                         pending with { Status = Completed } != row)
#else
                         !index.TryGetValue(row.Key.RequestId, out var prior) || prior.Status != Uncertain ||
                         prior with { Status = Completed } != row)
#endif
                    throw new InvalidDataException();
                Publish(row);
            }
        }

        internal ResourceSnapshot<int> Current { get { lock (gate) return current; } }

        private void Publish(in Entry row)
        {
#if COMPACT_HAND
            if (row.Status == Completed)
            {
                index.Add(row.Key.RequestId, (row.Version, row.Input, row.After));
                pending = default;
            }
            else pending = row;
#else
            index[row.Key.RequestId] = row;
#endif
            current = row.Status == Completed
                ? new(row.Version + 1, row.After, null)
                : new(row.Version, row.Before, row.Key.RequestId);
        }

        private void Save(in Entry row)
        {
            append?.Invoke(row);
            lock (gate) Publish(row);
        }

        private bool Begin(string id, long version, int input, out Entry entry, out Result result)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            result = (Conflict, 0);
            entry = default;
            if (port.Contract != Policy) return false;
#if COMPACT_HAND
            if (index.TryGetValue(id, out var receipt))
            {
                if (receipt.Version == version && receipt.Input == input)
                    result = (Completed, receipt.After);
                return false;
            }
            if (current.PendingRequestId == id) return false;
#else
            if (index.TryGetValue(id, out entry))
            {
                if (entry.Version == version && entry.Input == input && entry.Status == Completed)
                    result = (Completed, entry.After);
                return false;
            }
#endif
            var snapshot = Current;
            if (snapshot.PendingRequestId != null) { result = (Busy, 0); return false; }
            if (snapshot.Version != version || version == long.MaxValue) return false;
            if (!Valid(snapshot.State) || input != 1 || !Valid(snapshot.State + input))
            {
                result = (Rejected, snapshot.State);
                return false;
            }
            entry = new(new(resource, id), Name, version, snapshot.State, input, snapshot.State + input, input,
                Bounds, Guarantee.AtMostOnce, Policy, TimeProvider.System.GetUtcNow(), Uncertain);
            Save(entry);
            return true;
        }

        private Result Finish(in Entry row, EffectOutcome outcome)
        {
            if (outcome != EffectOutcome.Confirmed) return (Uncertain, row.Before);
            Save(row with { Status = Completed });
            return (Completed, row.After);
        }

        internal Result Execute(string id, long version, int input, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return (Busy, 0);
            try
            {
                if (!Begin(id, version, input, out var entry, out var result)) return result;
                return Finish(entry, port.Apply(entry.Key, entry.Effect, token));
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        internal async ValueTask<Result> ExecuteAsync(string id, long version, int input, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return (Busy, 0);
            try
            {
                if (!Begin(id, version, input, out var entry, out var result)) return result;
                var outcome = await port.ApplyAsync(entry.Key, entry.Effect, token).ConfigureAwait(false);
                return Finish(entry, outcome);
            }
            finally { Volatile.Write(ref busy, 0); }
        }
    }

    private static void Probe(bool library)
    {
        var port = new Port();
        var log = new List<Entry>();
        var lib = library ? Shared.Bind(new Journal("R", 0, log.Add), port) : null;
        var hand = library ? null : new Hand("R", port, log.Add);
        ExecutionStatus Send(int id, int version, int input = 1) => library
            ? lib!.Execute(Ids[id], version, input).Status : hand!.Execute(Ids[id], version, input).Status;
        Require(Send(0, 0, -1) == Rejected && Send(0, 1) == Conflict && log.Count == 0);
        if (library)
        {
            var pending = lib!.ExecuteAsync(Ids[0], 0, 1);
            Require(Send(1, 0) == Busy && lib.Current.PendingRequestId == Ids[0]);
            Require(log.Count == 1 && log[0].Status == Uncertain && port.Calls == 1);
            Require(port.Release(pending).Status == Completed);
        }
        else
        {
            var pending = hand!.ExecuteAsync(Ids[0], 0, 1);
            Require(Send(1, 0) == Busy && hand.Current.PendingRequestId == Ids[0]);
            Require(log.Count == 1 && log[0].Status == Uncertain && port.Calls == 1);
            Require(port.Release(pending).Status == Completed);
        }
        Require(Send(0, 0) == Completed && Send(0, 0, 2) == Conflict && Send(1, 0) == Conflict);
        port.Throw = true;
        try { Send(1, 1); throw new InvalidOperationException(); }
        catch (IOException) { }
        Require(Send(2, 1) == Busy && port.Calls == 2);
        Require(log.Count == 3 && log[0].Status == Uncertain && log[0] with { Status = Completed } == log[1] &&
                log[2].Status == Uncertain && log[2].Key.RequestId == Ids[1] && log[2].Version == 1);
        Require((library ? lib!.Current : hand!.Current) == new ResourceSnapshot<int>(1, 1, Ids[1]));
    }

    private static void Batch(bool library, bool shared, int count, bool suspend)
    {
        for (int target = 0; target < 4096 / count; target++)
        {
            var port = new Port();
            var lib = library ? (shared ? Shared : Define()).Bind(new Journal(Ids[target], 0), port) : null;
            var hand = library ? null : new Hand(Ids[target], port);
            for (int i = 0; i < count; i++)
            {
                if (library)
                {
                    var result = suspend ? port.Release(lib!.ExecuteAsync(Ids[i], i, 1)) : lib!.Execute(Ids[i], i, 1);
                    Require(result.Status == Completed && result.State == i + 1);
                }
                else
                {
                    var result = suspend ? port.Release(hand!.ExecuteAsync(Ids[i], i, 1)) : hand!.Execute(Ids[i], i, 1);
                    Require(result.Status == Completed && result.State == i + 1);
                }
            }
            Require(port.Calls == count);
            Require((library ? lib!.Current : hand!.Current) == new ResourceSnapshot<int>(count, count, null));
        }
    }

    private static void Compare(string scenario, int jobs, int size, Action<bool> execute, Func<bool, long>? retained = null)
    {
        (double Ns, double Bytes) Time(bool library)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            execute(library);
            double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
            return (ns / size, (double)(GC.GetAllocatedBytesForCurrentThread() - allocated) / size);
        }
        for (int i = -3; i < 10; i++)
        {
            var first = Time(i % 2 == 0);
            var second = Time(i % 2 != 0);
            if (i < 0) continue;
            var (api, hand) = i % 2 == 0 ? (first, second) : (second, first);
            Console.WriteLine(FormattableString.Invariant(
                $"{scenario},{jobs},{i},{hand.Ns:F3},{api.Ns:F3},{hand.Bytes:F3},{api.Bytes:F3}"));
        }
        if (retained != null)
            Console.WriteLine($"retained,{jobs},0,0,0,{retained(false)},{retained(true)}");
    }

    private static void Restore(int jobs)
    {
        var log = new List<Entry>();
        var source = Shared.Bind(new Journal("R", 0, log.Add), new Port());
        for (int i = 0; i < jobs; i++) Require(source.Execute(Ids[i], i, 1).Status == Completed);
        Require(log.Count == 2 * jobs);
        var entries = log.ToArray();
        var port = new Port();
        static void Ignore(Entry record) => throw new InvalidOperationException("Unexpected append");
        object Rebuild(bool library)
        {
            object runner;
            ResourceSnapshot<int> current;
            if (library)
            {
                var bound = Shared.Bind(new Journal("R", 0, Ignore, entries), port);
                current = bound.Current;
                runner = bound;
            }
            else
            {
                var hand = new Hand("R", port, Ignore, entries);
                current = hand.Current;
                runner = hand;
            }
            Require(current == new ResourceSnapshot<int>(jobs, jobs, null));
            Require(port.Calls == 0);
            return runner;
        }
        long Retained(bool library)
        {
            object[] held = new object[Math.Max(8, 8192 / (jobs + 1))];
            long before = GC.GetTotalMemory(true);
            for (int i = 0; i < held.Length; i++) held[i] = Rebuild(library);
            long delta = GC.GetTotalMemory(true) - before;
            GC.KeepAlive(held);
            return delta / held.Length;
        }
        int size = Math.Max(4, 4096 / (jobs + 1));
        Compare("rebuild", jobs, size, library =>
        {
            for (int i = 0; i < size; i++) GC.KeepAlive(Rebuild(library));
        }, Retained);
    }

    public static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Probe(false);
        Probe(true);
        foreach (int jobs in new[] { 1, 64 })
        {
            Compare("new", jobs, 4096, flag => Batch(flag, false, jobs, false));
            Compare("shared", jobs, 4096, flag => Batch(flag, true, jobs, false));
            Compare("suspended", jobs, 4096, flag => Batch(flag, true, jobs, true));
        }
        foreach (int jobs in new[] { 0, 1, 64, 1024 }) Restore(jobs);
    }
}
