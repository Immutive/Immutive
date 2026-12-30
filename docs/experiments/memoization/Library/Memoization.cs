using System.Runtime.CompilerServices;

namespace MemoStudy;

/// <summary>
/// One instance per deterministic synchronous function and immutable configuration.
/// Inputs must be deeply immutable. Results (including null) must be safe to share.
/// Overlapping misses may run the function more than once. Exceptions are not stored.
/// </summary>
public static class Memoization
{
    /// <summary>Reuse by reference while the memo and key are live. No capacity limit.</summary>
    public static IdentityMemo<TKey, TValue> ByIdentity<TKey, TValue>(Func<TKey, TValue> compute)
        where TKey : class => new(compute);

    /// <summary>
    /// Strong FIFO entries. Equal inputs must have interchangeable results, including failures.
    /// The comparer must be stable, total, thread safe, non-blocking and non-reentrant.
    /// </summary>
    public static ValueMemo<TKey, TValue> ByValue<TKey, TValue>(
        Func<TKey, TValue> compute, IEqualityComparer<TKey> comparer, int capacity)
        where TKey : notnull => new(compute, comparer, capacity);
}

public sealed class IdentityMemo<TKey, TValue> where TKey : class
{
    private sealed record Box(TValue Value);
    private readonly ConditionalWeakTable<TKey, Box> entries = new();
    private readonly ConditionalWeakTable<TKey, Box>.CreateValueCallback create;

    internal IdentityMemo(Func<TKey, TValue> compute)
    {
        ArgumentNullException.ThrowIfNull(compute);
        create = key => new Box(Active<TKey>.Evaluate(this, key, compute));
    }

    public TValue Get(TKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Active<TKey>.RejectCycle(this, key);
        return entries.GetValue(key, create).Value;
    }
}

public sealed class ValueMemo<TKey, TValue> where TKey : notnull
{
    private readonly Func<TKey, TValue> compute;
    private readonly IEqualityComparer<TKey> comparer;
    private readonly int capacity;
    private readonly Dictionary<TKey, TValue> entries;
    private readonly Queue<TKey> order = new();

    internal ValueMemo(Func<TKey, TValue> compute, IEqualityComparer<TKey> comparer, int capacity)
    {
        ArgumentNullException.ThrowIfNull(compute);
        ArgumentNullException.ThrowIfNull(comparer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        this.compute = compute;
        this.comparer = comparer;
        this.capacity = capacity;
        entries = new(comparer);
    }

    public TValue Get(TKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Active<TKey>.RejectCycle(this, key, comparer);
        lock (entries)
            if (entries.TryGetValue(key, out var value)) return value;

        // Never wait on another computation while holding this memo's lock.
        var candidate = Active<TKey>.Evaluate(this, key, compute);
        lock (entries)
        {
            if (entries.TryGetValue(key, out var winner)) return winner;
            if (order.Count == capacity)
            {
                entries.Remove(order.Peek());
                order.Dequeue();
            }
            entries.Add(key, candidate);
            order.Enqueue(key);
            return candidate;
        }
    }
}

// Synchronous calls only. A thread never waits for another thread's pending result.
// RemoveAt clears references, although a thread may retain the backing array.
internal static class Active<TKey> where TKey : notnull
{
    [ThreadStatic] private static List<(object Owner, TKey Key)>? stack;

    internal static void RejectCycle(object owner, TKey key, IEqualityComparer<TKey>? comparer = null)
    {
        if (stack is not { Count: > 0 } frames) return;
        foreach (var frame in frames)
            if (ReferenceEquals(frame.Owner, owner) &&
                (comparer?.Equals(frame.Key, key) ?? ReferenceEquals(frame.Key, key)))
                throw new InvalidOperationException("Recursive memoization of an active key.");
    }

    internal static TValue Evaluate<TValue>(object owner, TKey key, Func<TKey, TValue> compute)
    {
        var frames = stack ??= [];
        frames.Add((owner, key));
        try { return compute(key); }
        finally { frames.RemoveAt(frames.Count - 1); }
    }
}
