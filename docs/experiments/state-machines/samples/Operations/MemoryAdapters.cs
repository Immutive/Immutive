using Immutive.StateMachines;

namespace Operations;

// These adapters live across reconstruction of the host in this single-threaded demo.
// A real host needs durable storage and atomic conditional updates.
internal sealed class MemoryStore<S, I, E> : ITransitionStore<S, I, E>
    where S : notnull where I : notnull where E : notnull
{
    private readonly Dictionary<string, Checkpoint<S, I, E>> entries = new(StringComparer.Ordinal);

    public Checkpoint<S, I, E>? Load(string requestId) =>
        entries.TryGetValue(requestId, out var saved) ? saved : null;

    public bool TryCreate(in Checkpoint<S, I, E> checkpoint) =>
        entries.TryAdd(checkpoint.RequestId, checkpoint);

    public bool TryAdvance(string requestId, CheckpointStage expected, CheckpointStage next)
    {
        if (!entries.TryGetValue(requestId, out var saved) || saved.Stage != expected)
            return false;

        entries[requestId] = saved with { Stage = next };
        return true;
    }
}

// Each example targets one independent resource. Replacing an order/report with
// the same value is safe here only because this host is its exclusive writer.
internal sealed class SimulatedEndpoint<E>(ReplaySafety safety, bool loseFirstReply) : IEffectHandler<E>
    where E : notnull
{
    private readonly Dictionary<string, E> applied = new(StringComparer.Ordinal);
    public ReplaySafety ReplaySafety => safety;
    public int Calls { get; private set; }
    public int Writes { get; private set; }
    public E Read(string requestId) => applied[requestId];

    public EffectOutcome Apply(string requestId, E effect)
    {
        Calls++;
        bool duplicate = applied.TryGetValue(requestId, out var previous);
        if (duplicate && !EqualityComparer<E>.Default.Equals(previous, effect))
            throw new InvalidOperationException("The request payload changed.");

        if (!duplicate || safety != ReplaySafety.Deduplicated)
        {
            applied[requestId] = effect;
            Writes++;
        }

        return loseFirstReply && Calls == 1 ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }
}
