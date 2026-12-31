using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;
using Entry = Immutive.StateMachines.Recovery.JournalEntry<int, int, int>;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<int, int, int>;
using Store = Immutive.StateMachines.Recovery.IndexedStore<int, int, int>;

internal enum Case { Confirm, Lost, Review }

// This endpoint survives closing the host. The first application of each key may
// lose its reply. An unprotected endpoint will repeat an effect if called again.
internal sealed class Receiver(Case mode) : IReceiver<int>
{
    private readonly Dictionary<RequestKey, int> applied = [];
    public int Attempts { get; private set; }
    public int Effects { get; private set; }
    public ReceiverContract Contract { get; } = mode == Case.Review
        ? new(ReplaySafety.None) : new(ReplaySafety.Deduplicated, TimeSpan.FromHours(1));

    public EffectOutcome Apply(RequestKey key, int delta, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Attempts++;
        if (applied.TryAdd(key, delta) || mode == Case.Review)
        {
            Effects++;
            if (mode != Case.Confirm) return EffectOutcome.Unknown;
        }
        if (applied[key] != delta) throw new InvalidOperationException("Replayed a different effect");
        return EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int delta, CancellationToken token) =>
        throw new NotSupportedException();
}

internal abstract class Counter : IDisposable
{
    protected const string Resource = "counter";
    protected const string Definition = "counter/1";
    protected static readonly Assumptions Bounds = new(TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(1), true);

    public abstract ResourceSnapshot<int> Current { get; }
    public abstract Entry? Pending { get; }
    public abstract Execution<int> Execute(string id, long version, int input);
    public abstract Execution<int> Resume(string id);
    public abstract void Dispose();

    public static Counter Start(bool hand, string path, string witness, Receiver port, bool create) => hand
        ? new Hand(create ? Store.Create(path, witness, Resource, 0) : Store.Open(path, witness, Resource, 0), port)
        : new Api(create ? Journal.CreateIndexed(path, witness, Resource, 0)
                         : Journal.OpenIndexed(path, witness, Resource, 0), port);

    private sealed class Api(Journal journal, Receiver port) : Counter
    {
        private static readonly Operation<int, int, int> Operation = new(
            new(0, (s, i) => i is 1 or -1 ? Decision.Accept(s + i, i)
                : Decision.Reject("Expected a unit step"), s => s is >= 0 and <= 1000),
            Definition, Bounds, Guarantee.AtMostOnce);
        private readonly BoundOperation<int, int, int> app = Operation.Bind(journal, port);

        public override ResourceSnapshot<int> Current => app.Current;
        public override Entry? Pending => journal.Pending;
        public override Execution<int> Execute(string id, long version, int input) => app.Execute(id, version, input);
        public override Execution<int> Resume(string id) => app.Resume(id);
        public override void Dispose() => journal.Dispose();
    }

    // Same physical storage, two-resource commit, receipt index and external endpoint.
    // Specialized to this counter, fixed policy, single caller and synchronous attempts.
    // Reopen after every persistence error. Manual resolution is outside this control.
    private sealed class Hand(Store store, Receiver port) : Counter
    {
        public override ResourceSnapshot<int> Current => store.Current;
        public override Entry? Pending => store.Pending;
        public override void Dispose() => store.Dispose();
        public override Execution<int> Execute(string id, long version, int input) => Run(id, version, input);
        public override Execution<int> Resume(string id) => Run(id, null, 0);

        private Execution<int> Run(string id, long? version, int input)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            var snapshot = Current;
            Entry row;
            if ((snapshot.PendingRequestId == id ? Pending : store.Find(id)) is { } saved)
            {
                if (saved.Key != new RequestKey(Resource, id) || saved.Definition != Definition ||
                    saved.Assumptions != Bounds || saved.Receiver != port.Contract ||
                    saved.Guarantee != Guarantee.AtMostOnce || saved.Before is < 0 or > 1000 ||
                    saved.After is < 0 or > 1000 || (version.HasValue &&
                    (version != saved.Version || input != saved.Input))) return new(Conflict, 0);
                if (saved.Status == Completed) return new(Completed, saved.After);
                if (saved.Status == NeedsReview) return new(NeedsReview, saved.Before);
                if (saved.Status != Uncertain) throw new InvalidOperationException("Outside counter workload");
                var elapsed = TimeProvider.System.GetUtcNow() - saved.Started;
                if (saved.Receiver.Safety != ReplaySafety.Deduplicated || elapsed < TimeSpan.Zero ||
                    elapsed > Bounds.RetryWindow || saved.Receiver.Retention is not { } retention ||
                    elapsed >= retention - Bounds.MaximumDelay!.Value)
                {
                    store.Save(saved with { Status = NeedsReview });
                    return new(NeedsReview, saved.Before);
                }
                row = saved;
            }
            else
            {
                if (!version.HasValue) return new(NotFound, 0);
                if (snapshot.PendingRequestId != null) return new(Busy, 0);
                if (snapshot.Version != version || version == long.MaxValue) return new(Conflict, 0);
                if (input is not (1 or -1) || snapshot.State is < 0 or > 1000 ||
                    snapshot.State + input is < 0 or > 1000) return new(Rejected, snapshot.State);
                row = new(new(Resource, id), Definition, snapshot.Version, snapshot.State, input,
                    snapshot.State + input, input, Bounds, Guarantee.AtMostOnce, port.Contract,
                    TimeProvider.System.GetUtcNow(), Uncertain);
                store.Save(row);
            }

            if (port.Apply(row.Key, row.Effect, default) != EffectOutcome.Confirmed)
                return new(Uncertain, row.Before);
            store.Save(row with { Status = Completed });
            return new(Completed, row.After);
        }
    }
}
