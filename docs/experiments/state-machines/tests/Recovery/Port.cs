using Immutive.StateMachines;
using Entry = Immutive.StateMachines.Checkpoint<int, int, int>;

/// <summary>One request, serialized access. Local and external records survive independently.</summary>
internal sealed class Port(ReplaySafety policy) : ITransitionStore<int, int, int>, IEffectHandler<int>
{
    public const string Key = "job-1";
    public ReplaySafety ReplaySafety { get; set; } = policy;
    public Entry? Saved;
    public Entry? StaleRead;
    public int Writes;
    public int Sends, Decisions, LostReplies;
    public bool DropRequest;
    public EffectOutcome Success = EffectOutcome.Confirmed;
    public CheckpointStage? Deny;
    public Action<string>? OnBoundary;

    public DurableMachine<int, int, int> Start(string definition = "stock/v1")
    {
        Decision<int, int> Decide(int stock, int units)
        {
            Decisions++;
            return units > 0 && units <= stock
                ? Decision<int, int>.Accept(stock - units, units)
                : Decision<int, int>.Reject("invalid quantity");
        }

        var machine = new StateMachine<int, int, int>(8, Decide, stock => stock >= 0);
        return new(machine, definition, this, this);
    }

    public Entry? Load(string requestId) => StaleRead ?? Saved;

    public bool TryCreate(in Entry checkpoint) =>
        Saved == null && checkpoint.Stage == CheckpointStage.Prepared && Persist(checkpoint);

    public bool TryAdvance(string requestId, CheckpointStage expected, CheckpointStage next) =>
        Saved is Entry e && e.RequestId == requestId && e.Stage == expected && Persist(e with { Stage = next });

    private bool Persist(Entry entry)
    {
        if (Deny == entry.Stage) return false;
        OnBoundary?.Invoke("before " + entry.Stage);
        Saved = entry;
        OnBoundary?.Invoke("after " + entry.Stage);
        return true;
    }

    public EffectOutcome Apply(string requestId, int effect)
    {
        if (requestId != Key || effect != 3 || Saved?.Stage != CheckpointStage.Dispatching)
            throw new InvalidOperationException("Wrong key, effect, or send before durable intent");
        OnBoundary?.Invoke("before effect");
        Sends++;
        if (DropRequest) return EffectOutcome.Unknown;
        // Deduplicated counts a repeated key once. Idempotent repeats an identical replacement.
        if (ReplaySafety != ReplaySafety.Deduplicated || Writes == 0) Writes++;
        OnBoundary?.Invoke("after effect");
        if (LostReplies == 0) return Success;
        LostReplies--;
        return EffectOutcome.Unknown;
    }
}
