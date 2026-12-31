namespace Immutive.StateMachines.Recovery;

/// <summary>A ready request for a resource at a specific version. Reuse the ID only for this request.</summary>
public readonly record struct Submission<TInput>(
    string ResourceId, string RequestId, long ExpectedVersion, TInput Input) where TInput : notnull;

/// <summary>Share durable writes across independent resources with one operation and receiver.</summary>
/// <remarks>
/// The caller must establish independence including all external effects. Model a shared
/// constraint as one resource. Use one group owner and the same protected paths and complete
/// resource set on every open. Linux and SQLite are required as for CreateIndexed.
/// </remarks>
public sealed class IndependentGroup<S, I, E> : IDisposable
    where S : notnull where I : notnull where E : notnull
{
    private sealed record Member(OperationJournal<S, I, E> Journal, BoundOperation<S, I, E> Runner);

    private readonly Dictionary<string, Member> members = new(StringComparer.Ordinal);
    private readonly IndexedPair owner;
    private readonly IReceiver<E> receiver;

    /// <summary>Create a new file pair for a fixed set of independent resources.</summary>
    public static IndependentGroup<S, I, E> Create(string path, string witnessPath,
        IReadOnlyDictionary<string, S> initial, Operation<S, I, E> operation,
        IReceiver<E> receiver, TimeProvider? clock = null) =>
        new(path, witnessPath, initial, operation, receiver, clock, true);

    /// <summary>Validate every member against the independently protected witness before admitting work.</summary>
    public static IndependentGroup<S, I, E> Open(string path, string witnessPath,
        IReadOnlyDictionary<string, S> initial, Operation<S, I, E> operation,
        IReceiver<E> receiver, TimeProvider? clock = null) =>
        new(path, witnessPath, initial, operation, receiver, clock, false);

    private IndependentGroup(string path, string witnessPath, IReadOnlyDictionary<string, S> initial,
        Operation<S, I, E> operation, IReceiver<E> receiver, TimeProvider? clock, bool create)
    {
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(receiver);
        this.receiver = receiver;
        var contract = receiver.Contract;
        contract.Validate();
        var roster = new SortedDictionary<string, S>(StringComparer.Ordinal);
        foreach (var (id, state) in initial)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentNullException.ThrowIfNull(state);
            if (!operation.Transition.Valid(state))
                throw new ArgumentException("Invalid initial state.", nameof(initial));
            roster.Add(id, state);
        }
        if (roster.Count == 0) throw new ArgumentException("Supply at least one resource.", nameof(initial));
        var starts = roster.Select(x => IndexedStore<S, I, E>.Start(x.Key, x.Value, true)).ToArray();

        owner = new IndexedPair(path, witnessPath, create);
        try
        {
            if (create) owner.BeginCreation();
            else owner.RequireSize(starts.Length);
            for (int i = 0; i < starts.Length; i++)
            {
                var store = new IndexedStore<S, I, E>(owner, i + 1, starts[i], create, true);
                var journal = new OperationJournal<S, I, E>(owner, store);
                var runner = operation.Bind(journal, receiver, clock);
                if (runner.Analysis.Receiver != contract) throw new InvalidOperationException("Receiver changed.");
                members.Add(store.Resource, new(journal, runner));
            }
            if (create) owner.Db.Exec("COMMIT");
        }
        catch
        {
            owner.Dispose();
            throw;
        }
    }

    /// <summary>Use the regular API, including Resume, RequestReview and Resolve, for one member.</summary>
    public BoundOperation<S, I, E> For(string resourceId) => Get(resourceId).Runner;

    /// <summary>Read a saved outstanding plan without dispatching it.</summary>
    public JournalEntry<S, I, E>? Pending(string resourceId) => Get(resourceId).Journal.Pending;

    private Member Get(string resourceId)
    {
        owner.Check();
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);
        return members.TryGetValue(resourceId, out var member) ? member
            : throw new ArgumentException("Unknown group resource.", nameof(resourceId));
    }

    /// <summary>Commit ready plans together, dispatch in input order and commit confirmed results together.
    /// Returns one receipt per submission in the same order. Rejections are per item, not transactional.</summary>
    /// <remarks>
    /// At most one submission per resource. An unresolved duplicate never triggers a retry.
    /// The caller waits for the entire group, including slow receivers. Each receiver call
    /// must respect the declared bounds including delays due to earlier submissions.
    /// If a receiver throws, dispatch stops. Earlier confirmations are saved and the remaining
    /// accepted requests stay unresolved. Reopen the pair after a persistence failure.
    /// </remarks>
    public Execution<S>[] Execute(params Submission<I>[] requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var results = new Execution<S>[requests.Length];
        if (!owner.Enter())
        {
            Array.Fill(results, new Execution<S>(ExecutionStatus.Busy, default!, "Group is busy."));
            return results;
        }
        try
        {
            if (requests.Length == 0) return results;
            if (requests.Length == 1)
            {
                var only = requests[0];
                var member = Validate(only);
                results[0] = member.Runner.SubmitOne(only);
                return results;
            }

            // Snapshot before running any caller code, even a validation delegate.
            var ready = requests.AsSpan().ToArray();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var request in ready)
            {
                Validate(request);
                if (!seen.Add(request.ResourceId))
                    throw new ArgumentException("Only one request per resource is allowed.", nameof(requests));
            }

            var plans = new List<IndexedStore<S, I, E>.Write>(ready.Length);
            var positions = new int[ready.Length];
            for (int i = 0; i < ready.Length; i++)
            {
                var request = ready[i];
                var member = members[request.ResourceId];
                if (!member.Runner.Prepare(request.RequestId, request.ExpectedVersion, request.Input,
                    out var plan, out results[i], batch: true)) continue;
                positions[plans.Count] = i;
                plans.Add(new(member.Journal.Storage, plan));
            }

            var confirmed = new List<IndexedStore<S, I, E>.Write>(plans.Count);
            IndexedStore<S, I, E>.Commit(owner, plans, intent: true);
            try
            {
                for (int j = 0; j < plans.Count; j++)
                {
                    var plan = plans[j];
                    var row = plan.Row;
                    if (receiver.Contract != row.Receiver) continue; // Conflict, intent remains pending.
                    if (receiver.Apply(row.Key, row.Effect, default) == EffectOutcome.Confirmed)
                    {
                        confirmed.Add(new(plan.Store, row with { Status = ExecutionStatus.Completed }));
                        results[positions[j]] = new(ExecutionStatus.Completed, row.After);
                    }
                    else results[positions[j]] = new(ExecutionStatus.Uncertain, row.Before);
                }
            }
            finally
            {
                IndexedStore<S, I, E>.Commit(owner, confirmed, intent: false);
            }
            return results;
        }
        finally { owner.Exit(); }
    }

    private Member Validate(Submission<I> request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RequestId);
        ArgumentNullException.ThrowIfNull(request.Input);
        return Get(request.ResourceId);
    }

    /// <summary>Release both files after any in-flight operation has ended.</summary>
    public void Dispose() => owner.Dispose();
}
