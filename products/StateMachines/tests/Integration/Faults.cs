using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;
using Entry = Immutive.StateMachines.Recovery.JournalEntry<int, int, int>;

internal static class Faults
{
    private static readonly Assumptions Bounds = new(TimeSpan.FromHours(48), TimeSpan.FromSeconds(1), true);
    private static readonly ReceiverContract Promise = new(ReplaySafety.Deduplicated, TimeSpan.FromDays(3));

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Missing " + typeof(T).Name);
    }

    public static async Task Run()
    {
        int decisions = 0;
        var machine = new Transition<int, int, int>(8, (stock, quantity) =>
        {
            decisions++;
            return quantity > 0 ? Decision.Accept(stock - quantity, quantity)
                : Decision.Reject("positive quantity required");
        }, s => s >= 0);
        var op = new Operation<int, int, int>(machine, "test/1", Bounds, Guarantee.AtMostOnce);
        List<Entry> log = [];
        var receiver = new Receiver();
        var journal = new OperationJournal<int, int, int>("R", 8, log.Add);
        var host = op.Bind(journal, receiver);
        _ = op.Bind(journal, receiver, requireAutomaticCompletion: true);
        var limited = new Receiver { Contract = new(ReplaySafety.Idempotent) };
        Throws<InvalidOperationException>(() => op.Bind(journal, limited, requireAutomaticCompletion: true));
        Check(limited.Calls == 0 && log.Count == 0, "incompatible binding dispatched");
        Check(host.Execute("bad", 0, 9).Status == Rejected && host.Execute("bad", 0, 0).Status == Rejected &&
            log.Count == 0 && receiver.Calls == 0, "rejection escaped");
        Throws<ArgumentException>(() => op.Bind(new("R", -1), receiver));
        Throws<ArgumentException>(() => new OperationJournal<int, int, int>("R", 8, history: log));
        Throws<ArgumentException>(() => op.Analyze(new((ReplaySafety)77)));
        Throws<ArgumentException>(() => op.Analyze(new(ReplaySafety.Deduplicated, TimeSpan.Zero)));
        Throws<ArgumentException>(() => new Operation<int, int, int>(machine, "bad", Bounds, (Guarantee)12));
        var token = new CancellationToken(true);
        Throws<OperationCanceledException>(() => host.Execute("pre", 0, 1, token));
        Check(log.Count == 0 && decisions == 2, "pre-cancellation changed work");

        using var cancellation = new CancellationTokenSource();
        var attempt = host.ExecuteAsync("A", 0, 3, cancellation.Token);
        Throws<InvalidOperationException>(() => journal.Dispose());
        Check(host.RequestReview(new("R", "A"), 0).Status == Busy, "operator raced an in-flight call");
        Check(!attempt.IsCompleted && receiver.Leases == 1 && log.Count == 1, "expected real suspension");
        var second = op.Bind(journal, receiver);
        var busy = second.Execute("B", 0, 2);
        Check(busy.Status == Busy && !busy.HasState && (await second.ResumeAsync("A")).Status == Busy,
            "admission not shared");
        Throws<InvalidOperationException>(() => _ = busy.State);
        cancellation.Cancel();
        try { await attempt; throw new Exception("Expected cancellation"); }
        catch (OperationCanceledException) { }
        Check(receiver.Leases == 0 && host.Current.PendingRequestId == "A", "lease or pending lost");
        Check(host.Execute("B", 0, 1).Status == Busy && host.Execute("A", 0, 4).Status == Conflict &&
            host.Execute("A", 2, 3).Status == Conflict && host.Resume("none").Status == NotFound, "ID reuse");
        Check(new Operation<int, int, int>(machine, "test/2", Bounds, Guarantee.AtMostOnce)
            .Bind(journal, receiver).Resume("A").Status == Conflict, "rule changed");
        Check(new Operation<int, int, int>(machine, "test/1", Bounds with { MaximumDelay = null },
            Guarantee.AtMostOnce).Bind(journal, receiver).Resume("A").Status == Conflict, "assumption changed");
        receiver.Contract = new(ReplaySafety.None);
        Check(host.Resume("A").Status == Conflict && op.Bind(journal, receiver).Resume("A").Status == Conflict,
            "receiver promise changed");
        receiver.Contract = Promise;
        receiver.Gate.SetResult();
        var retry = await host.ResumeAsync("A");
        Check(retry.Status == Completed && retry.State == 5 && receiver.Writes == 1 && receiver.Leases == 0
            && receiver.Calls == 2 && decisions == 3, "suspended recovery");
        Check(second.Execute("B", 0, 3).Status == Conflict && second.Execute("B", 1, 3).State == 2 &&
            host.Resume("A").State == 5 && host.Current == new ResourceSnapshot<int>(2, 2, null), "rollback");

        // Invalid append sequences and changed immutable fields must not be accepted on startup.
        void Invalid(params Entry[] records) =>
            Throws<InvalidDataException>(() => new OperationJournal<int, int, int>("R", 8, log.Add, records));
        Invalid(log[1]);
        Invalid(log[0], log[0]);
        Invalid(log[0], log[1] with { Effect = 9 });
        Invalid(log[0], log[1] with { Version = 1 });
        Invalid(log[0], log[1] with { Status = NeedsReview }, log[1]);
        Invalid(log[0], log[1], log[2] with { Before = 8 });

        foreach (var stage in new[] { Uncertain, Completed, NeedsReview })
        {
            foreach (bool persisted in new[] { false, true })
            {
                log.Clear();
                receiver = new Receiver { Unknown = stage == NeedsReview };
                if (stage == NeedsReview) receiver.Contract = new(ReplaySafety.None);
                void Append(Entry entry)
                {
                    if (entry.Status != stage || persisted) log.Add(entry);
                    if (entry.Status == stage) throw new IOException("ambiguous append");
                }
                host = op.Bind(new("R", 8, Append), receiver);
                if (stage == NeedsReview)
                {
                    Check(host.Execute("A", 0, 3).Status == Uncertain, "unknown became success");
                    Throws<IOException>(() => host.Resume("A"));
                }
                else Throws<IOException>(() => host.Execute("A", 0, 3));
                Throws<InvalidOperationException>(() => _ = host.Current);
                Throws<InvalidOperationException>(() => host.Execute("B", 0, 1));
                host = op.Bind(new("R", 8, log.Add, log), receiver);
                var result = host.Resume("A");
                if (result.Status == NotFound) result = host.Execute("A", 0, 3);
                Check(result.Status == (stage == NeedsReview ? NeedsReview : Completed) && receiver.Writes == 1,
                    "ambiguous recovery");
            }
        }
        foreach (bool cancelAfterSuccess in new[] { true, false })
        {
            using var cts = new CancellationTokenSource();
            receiver = new Receiver { After = () => { if (cancelAfterSuccess) cts.Cancel(); else throw new IOException(); } };
            host = op.Bind(new("R", 8), receiver);
            if (cancelAfterSuccess)
                Check(host.Execute("A", 0, 3, cts.Token).Status == Completed && cts.IsCancellationRequested,
                    "late cancellation hid success");
            else
            {
                Throws<IOException>(() => host.Execute("A", 0, 3));
                receiver.After = null;
                Check(host.Resume("A").Status == Completed && receiver.Writes == 1, "exception lost intent");
            }
        }
        Console.WriteLine("Admission, cancellation, lease cleanup, ambiguous writes, version and restart checks passed.");
    }

    private sealed class Receiver : IReceiver<int>
    {
        public ReceiverContract Contract { get; set; } = Promise;
        public readonly TaskCompletionSource Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly HashSet<RequestKey> applied = [];
        public int Calls, Writes, Leases;
        public bool Unknown;
        public Action? After;

        public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
        {
            Calls++;
            if (applied.Add(key)) Writes++;
            After?.Invoke();
            return Unknown ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
        }

        public async ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token)
        {
            Leases++;
            try
            {
                var outcome = Apply(key, effect, token);
                await Gate.Task.WaitAsync(token);
                return outcome;
            }
            finally { Leases--; }
        }
    }
}
