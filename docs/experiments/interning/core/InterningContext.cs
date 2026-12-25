using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Interning;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class InternableAttribute : Attribute;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class InternedAttribute : Attribute;

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class InterningFactoryAttribute : Attribute;

// Generator dispatch. Implementing this interface by hand is a trust boundary.
public interface IInternable<T> where T : class, IInternable<T>
{
    static abstract T Normalize(InterningContext context, T value);
}

// One trusted schema per sealed type. The key lives only for the call.
// Hash and Matches must be stable, pure, non-blocking and non-reentrant.
internal interface IKey<T> where T : class
{
    int Hash { get; }
    bool Matches(T value);
    T Build();
}

public sealed class InterningContext
{
    // A context is a single epoch. Never detach a pool, even when it looks
    // empty: another thread may be building a candidate outside its lock.
    private readonly ConcurrentDictionary<Type, Pool>? strong;
    private readonly ConditionalWeakTable<Type, Pool>? weak;

    private InterningContext(bool useWeak)
    {
        if (useWeak) weak = new();
        else strong = new();
    }

    public static InterningContext CreateStrong() => new(false);
    public static InterningContext CreateWeak() => new(true);

    private static class Shared
    {
        internal static readonly InterningContext Instance = CreateWeak();
    }

    public static InterningContext DefaultWeak => Shared.Instance;

    public T Intern<T>(T value) where T : class, IInternable<T>
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!typeof(T).IsSealed)
            throw new NotSupportedException("Expected a sealed model.");
        return T.Normalize(this, value)
            ?? throw new InvalidOperationException("Normalizer returned null.");
    }

    internal T GetOrAdd<T, TKey>(TKey key)
        where T : class
        where TKey : struct, IKey<T>, allows ref struct
    {
        // Weak keys keep a shared weak context from rooting collectible model
        // types through Pool<T>. Strong contexts own their types and values.
        var pool = strong is not null
            ? strong.GetOrAdd(typeof(T), static _ => new Pool<T>(typeof(TKey), false))
            : weak!.GetOrAdd(typeof(T), static _ => new Pool<T>(typeof(TKey), true));
        if (pool.KeyType != typeof(TKey))
            throw new InvalidOperationException("Mixed structural schemas.");
        return ((Pool<T>)pool).GetOrAdd(key);
    }

    public void Trim()
    {
        if (weak is null) return;
        foreach (var pair in weak) pair.Value.Trim();
    }

    // Physical slots for the experiment, including dead entries pending cleanup.
    internal (int Entries, int Buckets, int Capacity) Inspect<T>() where T : class
    {
        Pool? pool;
        if (strong is not null) strong.TryGetValue(typeof(T), out pool);
        else weak!.TryGetValue(typeof(T), out pool);
        return pool?.Inspect() ?? default;
    }

    private abstract class Pool(Type keyType)
    {
        internal Type KeyType { get; } = keyType;
        internal abstract void Trim();
        internal abstract (int, int, int) Inspect();
    }

    private sealed class Pool<T> : Pool where T : class
    {
        private const int FirstSweep = 64;
        private readonly Lock gate = new();
        private readonly Dictionary<int, object> buckets = new();
        private readonly bool useWeak;
        private int entries;
        private long nextSweep = FirstSweep;

        internal Pool(Type keyType, bool useWeak) : base(keyType)
        {
            if (!typeof(T).IsSealed)
                throw new NotSupportedException("Expected a sealed model.");
            this.useWeak = useWeak;
        }

        // Keep one slot directly in the dictionary. Only genuinely colliding
        // hashes pay for a container. No boxed keys and no links to the sources.
        private sealed class Collisions : List<object>;

        private T? Target(object slot)
        {
            if (!useWeak) return (T)slot;
            return ((WeakReference<T>)slot).TryGetTarget(out var target) ? target : null;
        }

        internal T GetOrAdd<TKey>(TKey key) where TKey : struct, IKey<T>, allows ref struct
        {
            int hash = key.Hash;
            lock (gate)
            {
                if (Find(hash, key) is { } hit) return hit;
            }

            // Multiple builders can race. Validate every result, including a
            // losing one, without holding a lock or retaining the key.
            T built = key.Build();
            if (built is null || !key.Matches(built))
                throw new InvalidOperationException("Builder result does not match its key.");

            lock (gate)
            {
                if (Find(hash, key) is { } winner) return winner;
                if (useWeak && entries >= nextSweep) Sweep();
                object slot = useWeak ? new WeakReference<T>(built, trackResurrection: false) : built;
                if (!buckets.TryAdd(hash, slot))
                {
                    var previous = buckets[hash];
                    if (previous is Collisions chain) chain.Add(slot);
                    else buckets[hash] = new Collisions { previous, slot };
                }
                entries++;
                return built;
            }
        }

        private T? Find<TKey>(int hash, TKey key) where TKey : struct, IKey<T>, allows ref struct
        {
            if (!buckets.TryGetValue(hash, out var bucket)) return null;
            if (bucket is not Collisions chain)
            {
                var value = Target(bucket);
                if (value != null) return key.Matches(value) ? value : null;
                buckets.Remove(hash);
                entries--;
                return null;
            }
            for (int i = chain.Count - 1; i >= 0; --i)
            {
                var value = Target(chain[i]);
                if (value == null) RemoveDead(chain, i);
                else if (key.Matches(value)) return value;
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

        internal override (int, int, int) Inspect()
        {
            lock (gate) return (entries, buckets.Count, buckets.Capacity);
        }
    }
}
