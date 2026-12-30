using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Immutive.Invariants;

// Experimental bridge. Only the synchronous enumeration of ValidateWith is covered.
// A slot is a hint, never proof that the row or any of its inputs stayed the same.
#pragma warning disable CS1591
public sealed class Window
{
    private readonly object?[] last = new object?[4];
    private int busy;
    private int index;
    [ThreadStatic] private static Window? active;
    [ThreadStatic] private static bool blocked;

    public readonly struct Scope : IDisposable
    {
        private readonly Window? previous;
        private readonly bool wasBlocked;
        private readonly Window? lease;
        internal Scope(Window window, bool uncertain)
        {
            previous = active;
            wasBlocked = blocked;
            lease = previous == null && !wasBlocked && Interlocked.CompareExchange(ref window.busy, 1, 0) == 0
                ? window : null;
            blocked = lease == null || uncertain;
            if (lease != null)
            {
                if (uncertain) Array.Clear(window.last);
                window.index = 0;
            }
            active = window;
        }
        public void Dispose()
        {
            active = previous;
            blocked = wasBlocked;
            if (lease != null) Volatile.Write(ref lease.busy, 0);
        }
    }

    public Scope Enter(bool uncertain) => new(this, uncertain);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T Fetch<T>(ref T outside, bool allowOutside, out bool enabled) where T : struct
    {
        var w = active;
        if (w == null)
        {
            enabled = allowOutside && !blocked;
            return ref outside;
        }
        if (!blocked && w.index < w.last.Length)
        {
            enabled = true;
            // T is private to the generated factory. Callers cannot supply its failure bits.
            int position = w.index++;
            if (w.last[position] is not StrongBox<T> box)
                w.last[position] = box = new StrongBox<T>();
            return ref box.Value;
        }
        enabled = false;
        return ref outside;
    }

    // Referenced only by instrumented copies of consumer code.
    public static class Audit
    {
        private static readonly ConcurrentDictionary<string, Counter> rules = new();
        private sealed class Counter { public long Calls, Skips, Failures, Scoped, Blocked; }
        public static readonly string Mode = Environment.GetEnvironmentVariable("RECHECK") ?? "full";

        static Audit() => AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush("suite");

        public static void Visit(string name, bool skip, bool failed)
        {
            var c = rules.GetOrAdd(name, static _ => new());
            Interlocked.Increment(ref c.Calls);
            if (skip) Interlocked.Increment(ref c.Skips);
            if (failed) Interlocked.Increment(ref c.Failures);
            if (active != null) Interlocked.Increment(ref c.Scoped);
            if (blocked) Interlocked.Increment(ref c.Blocked);
        }

        public static void Flush(string label)
        {
            foreach (var pair in rules.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var c = pair.Value;
                Console.WriteLine($"audit {label} {pair.Key} {c.Calls} {c.Skips} {c.Failures} {c.Scoped} {c.Blocked}");
            }
            rules.Clear();
        }
    }
}
