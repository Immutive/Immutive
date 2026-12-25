using System;
using System.Collections.Generic;
using System.Threading;

namespace GenericProbe;

/// <summary>Strong representatives for one explicitly bounded operation.</summary>
/// <remarks>
/// Only pool immutable, interchangeable values. Default equality can lose state.
/// The caller chooses which children to intern first. Comparers must be stable,
/// pure and nonblocking. Do not call back into a context from a comparer.
/// </remarks>
public sealed class InterningContext
{
    private readonly Lock gate = new();
    private readonly Dictionary<Type, object> pools = new();
    private bool comparing;

    public T Intern<T>(T value, IEqualityComparer<T>? comparer = null) where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.GetType() != typeof(T)) throw new ArgumentException("Use the concrete type.", nameof(value));
        comparer ??= EqualityComparer<T>.Default;
        lock (gate)
        {
            if (comparing) throw new InvalidOperationException("Reentrant comparison.");
            if (!pools.TryGetValue(typeof(T), out var pool))
                pools.Add(typeof(T), pool = new HashSet<T>(comparer));
            var set = (HashSet<T>)pool;
            if (!ReferenceEquals(set.Comparer, comparer))
                throw new InvalidOperationException("Use one comparer instance per type and context.");
            comparing = true;
            try
            {
                if (set.TryGetValue(value, out var existing)) return existing;
                set.Add(value);
                return value;
            }
            finally { comparing = false; }
        }
    }
}
