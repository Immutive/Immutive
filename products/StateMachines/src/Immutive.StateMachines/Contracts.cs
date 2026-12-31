namespace Immutive.StateMachines.Recovery;

/// <summary>Observable effect required by the caller. Both modes require confirmation before commit.</summary>
public enum Guarantee
{
    /// <summary>Even two identical physical writes are a violation.</summary>
    AtMostOnce,
    /// <summary>Repeats are acceptable only when all their observable consequences are equivalent.</summary>
    SameOutcome
}

/// <summary>The receiver's declaration, including how long it atomically remembers an applied key.
/// A null retention for Deduplicated means the duration is unknown. Retention starts at first application.</summary>
public readonly record struct ReceiverContract(ReplaySafety Safety, TimeSpan? Retention = null)
{
    internal void Validate()
    {
        if (Safety is not (ReplaySafety.None or ReplaySafety.Deduplicated or ReplaySafety.Idempotent) ||
            (Retention.HasValue && (Safety != ReplaySafety.Deduplicated || Retention.Value <= TimeSpan.Zero)))
            throw new ArgumentException("Invalid receiver policy or retention.");
    }
}

/// <summary>RetryWindow limits the time from intent to a retry decision, inclusive.
/// MaximumDelay bounds the time from each decision to application, including local stalls and transport.
/// RecoveryWithinWindow assumes the host is scheduled and has a fault-free attempt with a responsive
/// receiver and writable journal within the window. The library cannot establish these facts.</summary>
public readonly record struct Assumptions(TimeSpan RetryWindow, TimeSpan? MaximumDelay, bool RecoveryWithinWindow)
{
    internal void Validate(Guarantee guarantee)
    {
        if (RetryWindow < TimeSpan.Zero || MaximumDelay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(Assumptions));
        if (guarantee is not (Guarantee.AtMostOnce or Guarantee.SameOutcome))
            throw new ArgumentOutOfRangeException(nameof(guarantee));
    }

    /// <summary>Check the declared contract without performing any I/O. The receiver is a trust boundary.</summary>
    public ContractAnalysis Analyze(Guarantee guarantee, ReceiverContract receiver)
    {
        Validate(guarantee);
        receiver.Validate();
        return new(this, guarantee, receiver);
    }
}

/// <summary>Conditional replay guarantees in the single-resource, one-effect model.</summary>
public readonly struct ContractAnalysis
{
    internal ContractAnalysis(Assumptions assumptions, Guarantee guarantee, ReceiverContract receiver) =>
        (Assumptions, Guarantee, Receiver) = (assumptions, guarantee, receiver);

    /// <summary>The host's time and recovery assumptions.</summary>
    public Assumptions Assumptions { get; }
    /// <summary>What counts as a safe effect.</summary>
    public Guarantee Guarantee { get; }
    /// <summary>Receiver declaration, not evidence of actual behavior.</summary>
    public ReceiverContract Receiver { get; }

    /// <summary>Smallest retention in ticks covering all possible arrivals for a keyed receiver.
    /// Null means unknown delay or no representable finite sufficient value.</summary>
    public TimeSpan? RequiredRetention =>
        Assumptions.MaximumDelay is { } delay && Assumptions.RetryWindow.Ticks < long.MaxValue - delay.Ticks
            ? TimeSpan.FromTicks(Assumptions.RetryWindow.Ticks + delay.Ticks + 1) : null;

    /// <summary>Whether every permitted retry time is safe under these assumptions.</summary>
    public bool CoversWindow => CanReplay(Assumptions.RetryWindow);

    /// <summary>Whether automatic completion is supported under the declared recovery assumptions.</summary>
    public bool CompletionSupported => CoversWindow && Assumptions.RecoveryWithinWindow;

    /// <summary>Why automatic completion cannot be promised across the full retry window.</summary>
    public string? Limitation => Receiver.Safety switch
    {
        ReplaySafety.None => "The receiver gives no replay guarantee.",
        ReplaySafety.Idempotent when Guarantee == Guarantee.AtMostOnce =>
            "Same outcome does not imply one physical write.",
        ReplaySafety.Deduplicated when Receiver.Retention == null => "Unknown retention period.",
        ReplaySafety.Deduplicated when Assumptions.MaximumDelay == null => "Unknown delivery delay bound.",
        ReplaySafety.Deduplicated when !CoversWindow => "Retention must exceed retry window plus delay.",
        _ when !Assumptions.RecoveryWithinWindow => "Timely recovery is not assumed.",
        _ => null
    };

    /// <summary>Latest permitted elapsed time since the original intent, inclusive.
    /// Null means no automatic retry is justified. All receiver and clock assumptions must still hold.</summary>
    public TimeSpan? LastSafeRetry
    {
        get
        {
            var window = Assumptions.RetryWindow;
            if (Receiver.Safety == ReplaySafety.Idempotent && Guarantee == Guarantee.SameOutcome)
                return window;
            if (Receiver.Safety != ReplaySafety.Deduplicated || Receiver.Retention is not { } retention ||
                Assumptions.MaximumDelay is not { } delay || retention <= delay)
                return null;
            // Expiry is exclusive. Subtract before taking the minimum to avoid overflowing W + D.
            return TimeSpan.FromTicks(Math.Min(window.Ticks, retention.Ticks - delay.Ticks - 1));
        }
    }

    /// <summary>Check each actual retry, rejecting negative elapsed time as well as expiry.</summary>
    public bool CanReplay(TimeSpan elapsed) =>
        elapsed >= TimeSpan.Zero && LastSafeRetry is { } limit && elapsed <= limit;
}

/// <summary>The stable logical identity sent to a receiver on every attempt.</summary>
public readonly record struct RequestKey(string ResourceId, string RequestId);

/// <summary>Attempt one effect. Each invocation must account for at most one application.
/// Hidden retries or network duplication must be covered by the receiver's own guarantees.
/// The endpoint identity and contract must stay stable for the lifetime of each request.</summary>
public interface IReceiver<in TEffect> where TEffect : notnull
{
    /// <summary>What this endpoint guarantees across process restarts.</summary>
    ReceiverContract Contract { get; }
    /// <summary>Try once synchronously. Confirm only a durably established effect.</summary>
    EffectOutcome Apply(RequestKey key, TEffect effect, CancellationToken cancellationToken);
    /// <summary>Try once under the same contract. The default calls Apply inline and can block.
    /// Override for asynchronous I/O. Confirmation wins over cancellation after application.</summary>
    ValueTask<EffectOutcome> ApplyAsync(RequestKey key, TEffect effect, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Apply(key, effect, cancellationToken));
}
