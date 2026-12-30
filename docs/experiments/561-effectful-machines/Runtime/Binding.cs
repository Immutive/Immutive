using Immutive.StateMachines;

namespace Trial;

public static class Binding
{
    public static Runner<S,I,E> Bind<S,I,E>(this Definition<S,I,E> spec, string definition,
        OperationJournal<S,I,Intent<E>> journal, IReceiver<E> receiver,
        Assumptions assumptions = default, Guarantee guarantee = Guarantee.AtMostOnce, TimeProvider? clock = null)
        where S:notnull where I:notnull where E:notnull =>
        new(spec, definition, journal, receiver, assumptions, guarantee, clock);
}

// Both policies share ownership, request IDs, versions and outstanding work.
// The key restriction here is one intent kind per input, fixed by the definition.
public sealed class Runner<S,I,E> where S:notnull where I:notnull where E:notnull
{
    private readonly Definition<S,I,E> spec;
    private readonly BoundOperation<S,I,Intent<E>> local, remote;

    internal Runner(Definition<S,I,E> spec, string definition, OperationJournal<S,I,Intent<E>> journal,
        IReceiver<E> receiver, Assumptions assumptions, Guarantee guarantee, TimeProvider? clock)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(receiver);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition);
        ArgumentNullException.ThrowIfNull(journal);
        var start = journal.Current;
        if (start.Version == 0 && !EqualityComparer<S>.Default.Equals(start.State, spec.Initial))
            throw new ArgumentException("Unexpected initial state", nameof(journal));
        this.spec = spec;
        var machine = spec.Compile();
        local = new Operation<S,I,Intent<E>>(machine, definition + "/local",
            new(TimeSpan.MaxValue, TimeSpan.Zero, false), Guarantee.SameOutcome)
            .Bind(journal, new Local(), new LogicalClock());
        remote = new Operation<S,I,Intent<E>>(machine, definition + "/send", assumptions, guarantee)
            .Bind(journal, new External(receiver), clock);
    }

    public ResourceSnapshot<S> Current => remote.Current;
    public ContractAnalysis ExternalContract => remote.Analysis;

    private BoundOperation<S,I,Intent<E>> Route(I input) =>
        spec.KindOf(input) == IntentKind.Send ? remote : local;

    public Execution<S> Execute(string id, long version, I input, CancellationToken token = default) =>
        Route(input).Execute(id, version, input, token);
    public ValueTask<Execution<S>> ExecuteAsync(string id, long version, I input, CancellationToken token = default) =>
        Route(input).ExecuteAsync(id, version, input, token);

    // Resume never creates a plan. A policy mismatch returns Conflict without dispatch.
    // Try local first even for closed IDs (the public receipt does not retain the intent kind).
    public Execution<S> Resume(string id, CancellationToken token = default)
    {
        var result = local.Resume(id, token);
        return result.Status == ExecutionStatus.Conflict ? remote.Resume(id, token) : result;
    }
    public async ValueTask<Execution<S>> ResumeAsync(string id, CancellationToken token = default)
    {
        var result = await local.ResumeAsync(id, token).ConfigureAwait(false);
        return result.Status == ExecutionStatus.Conflict
            ? await remote.ResumeAsync(id, token).ConfigureAwait(false) : result;
    }

    public Execution<S> RequestReview(RequestKey key, long version) => remote.RequestReview(key, version);
    public Execution<S> Resolve(ResolutionEvidence proof) => remote.Resolve(proof);

    // No send, no expiry, no dependence on wall-clock rollback. Never used for external effects.
    private sealed class LogicalClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;
    }
    private sealed class Local : IReceiver<Intent<E>>
    {
        public ReceiverContract Contract => new(ReplaySafety.Idempotent);
        public EffectOutcome Apply(RequestKey key, Intent<E> plan, CancellationToken token) =>
            plan.Kind == IntentKind.Local ? EffectOutcome.Confirmed : throw new InvalidDataException("Not local");
    }

    private sealed class External(IReceiver<E> endpoint) : IReceiver<Intent<E>>
    {
        public ReceiverContract Contract => endpoint.Contract;
        public EffectOutcome Apply(RequestKey key, Intent<E> plan, CancellationToken token) =>
            endpoint.Apply(key, plan.Value, token);
        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, Intent<E> plan, CancellationToken token) =>
            endpoint.ApplyAsync(key, plan.Value, token);
    }
}
