using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Immutive.Interning;

/// <summary>
/// A thread-safe scope for sharing fully constructed, interchangeable values.
/// Only live representatives returned by this context can be compared by identity
/// to determine structural equality. Use a new context to start a new scope.
/// </summary>
public sealed class InterningContext
{
    // A context is one epoch. Keep its pools even after a full sweep.
    // Another thread can already be on its way to this pool.
    private readonly ConcurrentDictionary<Type, Pool>? strong;
    private readonly ConditionalWeakTable<Type, Pool>? weak;

    private InterningContext(bool useWeak)
    {
        if (useWeak) weak = new();
        else strong = new();
    }

    /// <summary>Retain all representatives until this context becomes unreachable.</summary>
    public static InterningContext CreateStrong() => new(false);
    /// <summary>Share representatives while they are live. Dead entries may be recomputed.</summary>
    public static InterningContext CreateWeak() => new(true);

    /// <summary>
    /// Returns this scope's representative of the complete input, normalizing children first.
    /// The result can be the input itself. Keep the return value to use the shared reference.
    /// Discarding it can still populate the pool. No reference identity is promised across scopes.
    /// Use only records for which exchanging equal values preserves all required observations.
    /// </summary>
    /// <exception cref="ArgumentNullException">The input is null.</exception>
    public T Intern<T>(T value) where T : class, IInternable<T>
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!typeof(T).IsSealed)
            throw new NotSupportedException("Expected a sealed record.");

        // Calls to other pools must finish before the parent lock is acquired.
        T normalized = T.NormalizeChildren(this, value);
        var pool = strong is not null
            ? strong.GetOrAdd(typeof(T), static _ => new Pool<T>(false))
            : weak!.GetOrAdd(typeof(T), static _ => new Pool<T>(true));
        return ((Pool<T>)pool).GetOrAdd(normalized);
    }

    /// <summary>
    /// Removes dead weak entries and compacts their tables. Does not collect live values,
    /// force garbage collection or affect strong contexts.
    /// </summary>
    public void Trim()
    {
        if (weak is null) return;
        foreach (var pair in weak) pair.Value.Trim();
    }

    private abstract class Pool
    {
        internal abstract void Trim();
    }

    private sealed class Pool<T>(bool useWeak) : Pool where T : class, IInternable<T>
    {
        private const int FirstSweep = 64;
        private readonly Lock gate = new();
        private readonly Dictionary<int, object> buckets = new();
        private int entries;
        private long nextSweep = FirstSweep;

        // Keep one slot directly in the dictionary. Only genuinely colliding
        // hashes pay for a container. No boxed keys and no links to the sources.
        private sealed class Collisions : List<object>;

        private T? Target(object slot)
        {
            if (!useWeak) return (T)slot;
            return ((WeakReference<T>)slot).TryGetTarget(out var target) ? target : null;
        }

        internal T GetOrAdd(T value)
        {
            int hash = T.StructuralHash(value);
            lock (gate)
            {
                if (Find(hash, value) is { } hit) return hit;
                if (useWeak && entries >= nextSweep) Sweep();
                object slot = useWeak ? new WeakReference<T>(value, trackResurrection: false) : value;
                if (!buckets.TryAdd(hash, slot))
                {
                    var previous = buckets[hash];
                    if (previous is Collisions chain) chain.Add(slot);
                    else buckets[hash] = new Collisions { previous, slot };
                }
                entries++;
                return value;
            }
        }

        private T? Find(int hash, T candidate)
        {
            if (!buckets.TryGetValue(hash, out var bucket)) return null;
            if (bucket is not Collisions chain)
            {
                var value = Target(bucket);
                if (value != null) return T.StructuralEquals(candidate, value) ? value : null;
                buckets.Remove(hash);
                entries--;
                return null;
            }
            for (int i = chain.Count - 1; i >= 0; --i)
            {
                var value = Target(chain[i]);
                if (value == null) RemoveDead(chain, i);
                else if (T.StructuralEquals(candidate, value)) return value;
            }
            Compact(hash, chain);
            return null;
        }

        private void RemoveDead(Collisions chain, int index)
        {
            chain[index] = chain[^1];
            chain.RemoveAt(chain.Count - 1);
            entries--;
        }

        private void Compact(int hash, Collisions chain)
        {
            if (chain.Count == 0) buckets.Remove(hash);
            else if (chain.Count == 1) buckets[hash] = chain[0];
        }

        private void Sweep()
        {
            // Only remove keys or overwrite existing values during iteration (.NET 10).
            foreach (var (hash, bucket) in buckets)
            {
                if (bucket is Collisions chain)
                {
                    for (int i = chain.Count - 1; i >= 0; --i)
                        if (Target(chain[i]) == null) RemoveDead(chain, i);
                    Compact(hash, chain);
                    chain.TrimExcess();
                }
                else if (Target(bucket) == null)
                {
                    buckets.Remove(hash);
                    entries--;
                }
            }
            nextSweep = Math.Max(FirstSweep, 2L * entries);
        }

        internal override void Trim()
        {
            lock (gate)
            {
                Sweep();
                buckets.TrimExcess();
            }
        }
    }
}
