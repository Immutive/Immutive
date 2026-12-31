using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;
using Entry = Immutive.StateMachines.Recovery.JournalEntry<int, int, int>;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<int, int, int>;

internal static class ReviewFaults
{
    private static readonly RequestKey Key = new("station", "A");
    private static readonly Operation<int, int, int> Release = new(
        new(8, (stock, count) => Decision.Accept(stock - count, count), stock => stock >= 0),
        "release/1", new(TimeSpan.FromMinutes(1), TimeSpan.Zero, true), Guarantee.AtMostOnce);

    public static void Test()
    {
        foreach (var outcome in new[] { Resolution.Applied, Resolution.NotAppliedAndFenced })
        foreach (bool duringReview in new[] { true, false })
        foreach (bool persisted in new[] { false, true })
            FailAppend(outcome, duringReview, persisted);
        ChangedDuringAppend();
        ChangedDuringRetry();
        Console.WriteLine("Eight review write failures recovered. Contract changes blocked both dispatch paths.");
    }

    private static void FailAppend(Resolution outcome, bool duringReview, bool persisted)
    {
        var proof = new ResolutionEvidence(Key, 0, outcome, "station/A/receipt");
        var final = outcome == Resolution.Applied ? Completed : NotApplied;
        var failAt = duringReview ? NeedsReview : final;
        var receiver = new Receiver();
        List<Entry> log = [];
        void Append(Entry entry)
        {
            if (entry.Status != failAt || persisted) log.Add(entry);
            if (entry.Status == failAt) throw new IOException("Ambiguous review write");
        }

        using (var journal = new Journal(Key.ResourceId, 8, Append))
        {
            var app = Release.Bind(journal, receiver);
            Check(app.Execute("A", 0, 3).Status == Uncertain, "Missing intent");
            if (duringReview) Throws<IOException>(() => app.RequestReview(Key, 0));
            else
            {
                Check(app.RequestReview(Key, 0).Status == NeedsReview, "Review not recorded");
                Throws<IOException>(() => app.Resolve(proof));
            }
            Throws<InvalidOperationException>(() => _ = journal.Pending);
            Throws<InvalidOperationException>(() => journal.FindResolution("A"));
            Throws<InvalidOperationException>(() => app.RequestReview(Key, 0));
            Throws<InvalidOperationException>(() => app.Resolve(proof));
        }

        using var reopened = new Journal(Key.ResourceId, 8, log.Add, log);
        var recovered = Release.Bind(reopened, receiver);
        bool closed = !duringReview && persisted;
        Check(reopened.FindResolution("A") == (closed ? proof : null), "Uncommitted evidence published");
        if (!closed)
        {
            var expected = duringReview && !persisted ? Uncertain : NeedsReview;
            Check(reopened.Pending?.Status == expected, "Wrong stage after ambiguous write");
            Check(recovered.RequestReview(Key, 0).Status == NeedsReview, "Could not resume review");
            Check(recovered.Resolve(proof with { Key = new("station", "B") }).Status == Conflict &&
                recovered.Resolve(proof with { Version = 1 }).Status == Conflict, "Wrong evidence accepted");
            receiver.Contract = new(ReplaySafety.None);
            Check(recovered.Resolve(proof).Status == Conflict &&
                Release.Bind(reopened, receiver).Resolve(proof).Status == Conflict, "Stale contract accepted");
            receiver.Contract = Receiver.Promise;
        }
        Check(recovered.Resolve(proof).Status == final && reopened.FindResolution("A") == proof,
            "Resolution missing on retry");
        Check(recovered.Current == new ResourceSnapshot<int>(1, final == Completed ? 5 : 8, null) &&
            log.Count == 3 && receiver.Calls == 1, "Recovery repeated a write or dispatch");
    }

    private static void ChangedDuringAppend()
    {
        var receiver = new Receiver();
        using var journal = new Journal(Key.ResourceId, 8, _ => receiver.Contract = new(ReplaySafety.None));
        var app = Release.Bind(journal, receiver);
        Check(app.Execute("A", 0, 3).Status == Conflict && receiver.Calls == 0 &&
            journal.Pending?.Key == Key, "First dispatch ignored contract change during intent append");
    }

    private static void ChangedDuringRetry()
    {
        var receiver = new Receiver();
        using var journal = new Journal(Key.ResourceId, 8);
        var clock = new Clock();
        var app = Release.Bind(journal, receiver, clock);
        Check(app.Execute("A", 0, 3).Status == Uncertain, "Expected lost reply");
        clock.OnRead = () => receiver.Contract = new(ReplaySafety.None);
        Check(app.Resume("A").Status == Conflict && receiver.Calls == 1 &&
            journal.Pending?.Key == Key, "Retry ignored contract change during clock read");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Throws<T>(Action run) where T : Exception
    {
        try { run(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private sealed class Clock : TimeProvider
    {
        public Action? OnRead;
        public override DateTimeOffset GetUtcNow()
        {
            OnRead?.Invoke();
            return DateTimeOffset.UnixEpoch;
        }
    }

    private sealed class Receiver : IReceiver<int>
    {
        public static ReceiverContract Promise => new(ReplaySafety.Deduplicated, TimeSpan.FromHours(1));
        public ReceiverContract Contract { get; set; } = Promise;
        public int Calls;
        public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
        {
            Calls++;
            return EffectOutcome.Unknown;
        }
        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) =>
            new(Apply(key, effect, token));
    }
}
