using System.Diagnostics;
using System.Runtime.CompilerServices;
using Interning;
using static Probe;

static partial class Program
{
    private static void Main()
    {
        Run(DefaultInitialization);
        Run(SchemaAndFaults);
        Run(DeadCollisions);
        Run(DeadBuckets);
        Run(ContextLifetime);
        Run(ParentLifetime);
        Run(ConcurrentMiss);
        Run(ConcurrentHistory);
        Run(CollectibleType);
    }

    private static void Run(Action test)
    {
        test();
        Console.WriteLine($"PASS {test.Method.Name}");
    }

    private static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T)}.");
    }

    private static InterningContext[] Contexts() =>
        [InterningContext.CreateStrong(), InterningContext.CreateWeak(), InterningContext.DefaultWeak];

    private static void SchemaAndFaults()
    {
        foreach (var context in new[] { InterningContext.CreateStrong(), InterningContext.CreateWeak() })
        {
            Throws<ArgumentNullException>(() => context.Intern<Probe>(null!));
            Throws<NotSupportedException>(() => context.Intern(new Open()));
            Probe[] inputs = [new(0), new(1), new(-1), new(int.MinValue), new(int.MaxValue)];
            foreach (var first in inputs)
            {
                Check(ReferenceEquals(first, context.Intern(first)));
                Check(ReferenceEquals(first, context.Intern(new Probe(first.Number))));
                Check(ReferenceEquals(first, context.GetOrAdd<Probe, Key>(new(first.Number, fault: Fault.Build))));
            }
            Throws<InvalidOperationException>(() => context.GetOrAdd<Probe, OtherKey>(default));
            foreach (var fault in new[] { Fault.Hash, Fault.Match, Fault.Build })
                Throws<Failure>(() => context.GetOrAdd<Probe, Key>(new(2, fault: fault)));
            foreach (var fault in new[] { Fault.Null, Fault.Wrong })
                Throws<InvalidOperationException>(() => context.GetOrAdd<Probe, Key>(new(2, fault: fault)));
            Check(context.Inspect<Probe>().Entries == inputs.Length);
            var retry = new Probe(2);
            Check(ReferenceEquals(retry, context.Intern(retry)));
            foreach (var first in inputs) Check(ReferenceEquals(first, context.Intern(new Probe(first.Number))));
            GC.KeepAlive(inputs);
        }
    }

    private static void Collect()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static void AwaitRelease(params WeakReference[] targets)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            Collect();
            if (targets.All(w => !w.IsAlive)) return;
            Thread.Sleep(10);
        } while (timer.Elapsed < TimeSpan.FromSeconds(5));
        throw new TimeoutException("GC release unconfirmed.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Temporary(InterningContext context, int number)
        => new(context.Intern(new Probe(number)));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Probe, WeakReference, Probe, WeakReference) SeedCollisions(InterningContext context)
    {
        // Do not let a GC during insertion remove the middle slot before we start the test.
        var values = Enumerable.Range(1, 4).Select(i => context.Intern(new Probe(i))).ToArray();
        var result = (values[0], new WeakReference(values[1]), values[2], new WeakReference(values[3]));
        GC.KeepAlive(values);
        return result;
    }

    private static void DeadCollisions()
    {
        var context = InterningContext.CreateWeak();
        var (tail, middle, kept, head) = SeedCollisions(context);
        AwaitRelease(head, middle);
        Check(context.Inspect<Probe>().Entries == 4);
        Throws<Failure>(() => context.GetOrAdd<Probe, Key>(new(1, fault: Fault.Match)));
        Check(context.Inspect<Probe>().Entries == 3);
        Check(ReferenceEquals(tail, context.Intern(new Probe(1))));
        Check(context.Inspect<Probe>().Entries == 2);
        Check(ReferenceEquals(kept, context.Intern(new Probe(3))));
        AwaitRelease(Temporary(context, -10));
        var fresh = new Probe(-10);
        Check(ReferenceEquals(fresh, context.Intern(fresh)));
        Check(context.Inspect<Probe>().Entries == 3);
        GC.KeepAlive(tail);
        GC.KeepAlive(kept);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] Populate(InterningContext context, int count)
    {
        var values = Enumerable.Range(100, count).Select(i => context.Intern(new Probe(i))).ToArray();
        var refs = Array.ConvertAll(values, v => new WeakReference(v));
        GC.KeepAlive(values);
        return refs;
    }

    private static void DeadBuckets()
    {
        foreach (bool trim in new[] { true, false })
        {
            var context = InterningContext.CreateWeak();
            AwaitRelease(Populate(context, 4096));
            var before = context.Inspect<Probe>();
            Check(before.Entries == 4096 && before.Buckets == 4096);
            if (trim)
            {
                context.Trim();
                var empty = context.Inspect<Probe>();
                Check(empty.Entries == 0 && empty.Buckets == 0);
            }
            var live = context.Intern(new Probe(-1)); // Automatic sweep on insertion 4097.
            var after = context.Inspect<Probe>();
            Check(after.Entries == 1 && after.Buckets == 1);
            Console.WriteLine($"{(trim ? "Trim" : "Auto")} (entries,buckets,capacity) {before} -> {after}");
            GC.KeepAlive(live);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] DropStrong()
    {
        var context = InterningContext.CreateStrong();
        var value = Temporary(context, 101);
        Collect();
        context.Trim();
        Check(ReferenceEquals(value.Target, context.Intern(new Probe(101))));
        return [new(context), value];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Context, Probe Held) DropContext(bool weak)
    {
        var context = weak ? InterningContext.CreateWeak() : InterningContext.CreateStrong();
        return (new(context), context.Intern(new Probe(1)));
    }

    private static void ContextLifetime()
    {
        AwaitRelease(DropStrong());
        foreach (bool weak in new[] { false, true })
        {
            var (context, held) = DropContext(weak);
            AwaitRelease(context);
            GC.KeepAlive(held);
        }

        foreach (var context in new[] { InterningContext.CreateWeak(), InterningContext.DefaultWeak })
        {
            AwaitRelease(Temporary(context, -123));
            context.Trim();
            var next = new Probe(-123);
            Check(ReferenceEquals(next, context.Intern(next)));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Pair Parent(InterningContext context)
        => context.Intern(new Pair(new Probe(200), new Probe(201)));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] TemporaryGraph(InterningContext context)
    {
        var pair = context.Intern(new Pair(new Probe(203), new Probe(204)));
        return [new(pair), new(pair.Left), new(pair.Right)];
    }

    private static void ParentLifetime()
    {
        var contexts = Contexts();
        var parents = Array.ConvertAll(contexts, Parent);
        Collect();
        for (int i = 0; i < contexts.Length; i++)
        {
            var context = contexts[i];
            var a = parents[i];
            var foreign = parents[(i + 1) % contexts.Length];
            context.Trim();
            Check(!ReferenceEquals(a, foreign) && !ReferenceEquals(a.Left, foreign.Left));
            Check(ReferenceEquals(a.Left, context.Intern(new Probe(200))));
            Check(ReferenceEquals(a.Right, context.Intern(new Probe(201))));
            var b = context.Intern(new Pair(foreign.Left, new Probe(202)));
            Check(!ReferenceEquals(a, b) && ReferenceEquals(a.Left, b.Left));
            Check(ReferenceEquals(a, context.Intern(new Pair(b.Left, foreign.Right))));
            Check(ReferenceEquals(a, context.Intern(foreign)));
            Check(ReferenceEquals(a, Parent(context)));
        }
        foreach (var weak in contexts.Skip(1))
        {
            AwaitRelease(TemporaryGraph(weak));
            weak.Trim();
            Check(weak.Inspect<Pair>().Entries >= 1);
        }
        GC.KeepAlive(parents);
    }
}
