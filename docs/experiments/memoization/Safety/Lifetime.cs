using System.Runtime.CompilerServices;
using Interning;

internal static partial class Checks
{
    sealed record Back(Key Input);
    sealed record Probe(object Owner, WeakReference Input, WeakReference Output);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Probe CreateProbe(string mode)
    {
        var input = new Key(45);
        Func<Key,Back> compute = mode == "captured" ? _ => new(input) : static k => new(k);
        Func<Key,Back> read = mode == "strong" ? ByValue(compute) : Memoization.ByIdentity(compute).Get;
        var output = read(input);
        object owner = mode switch
        {
            "external" => (read, output),
            "live" => (read, input),
            "discard" => input,
            _ => read
        };
        return new(owner, new(input), new(output));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int ProbeCase(string mode, bool input, bool output)
    {
        var probe = CreateProbe(mode);
        // A dead CWT can require more than one finalizer pass to free dependent handles.
        for (int pass = 1; pass <= 5; pass++)
        {
            Live();
            bool match = probe.Input.IsAlive == input && probe.Output.IsAlive == output;
            GC.KeepAlive(probe.Owner);
            if (match) return pass;
        }
        throw new InvalidOperationException($"GC {mode} input={probe.Input.IsAlive} output={probe.Output.IsAlive}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference Parent, WeakReference Value) CutBranch(Func<Key, Back> read, Key original)
    {
        var branch = original with { Id = 10 };
        return (new(branch), new(read(branch)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference Representative, WeakReference Value) Canonical(
        InterningContext pool, Func<Plain,Payload> read, Plain duplicate)
    {
        var original = new Plain(1, 0);
        var answer = read(Canonicalize(pool, original));
        Check(ReferenceEquals(answer, read(Canonicalize(pool, duplicate))));
        Check(!ReferenceEquals(duplicate, Canonicalize(pool, duplicate)));
        return (new(original), new(answer));
    }

    static void Lifetimes()
    {
        const int repeats = 5;
        for (int i = 0; i < repeats; i++)
        {
            ProbeCase("cycle", false, false);
            ProbeCase("external", true, true);
            ProbeCase("captured", true, true);
            ProbeCase("live", true, true);
            ProbeCase("strong", true, true);
            int passes = ProbeCase("discard", true, false);
            Console.WriteLine($"GC discard trial={i+1} passes={passes}");

            var read = Memoization.ByIdentity<Key,Back>(k => new(k));
            var original = new Key(9);
            var answer = read.Get(original);
            var branch = CutBranch(read.Get, original);
            Live();
            Check(!branch.Parent.IsAlive && !branch.Value.IsAlive);
            Check(ReferenceEquals(answer, read.Get(original)));

            foreach (bool strong in new[] { false, true })
            {
                int calls = 0;
                var pool = strong ? InterningContext.CreateStrong() : InterningContext.CreateWeak();
                var memo = Memoization.ByIdentity<Plain, Payload>(k => { calls++; return new(k, 0); });
                var duplicate = new Plain(1, 0);
                var tracked = Canonical(pool, memo.Get, duplicate);
                Live();
                Check(tracked.Representative.IsAlive == strong && tracked.Value.IsAlive == strong);
                Check(memo.Get(Canonicalize(pool, duplicate)).Input.Id == duplicate.Id);
                Check(calls == (strong ? 1 : 2));
                GC.KeepAlive(pool);
            }

            var weak = InterningContext.CreateWeak();
            var items = Enumerable.Range(0, 40).Select(id => new Plain(id, 0)).ToArray();
            foreach (var item in items)
                Check(ReferenceEquals(Canonicalize(weak, item), item));
            foreach (var item in items.Reverse())
                Check(ReferenceEquals(Canonicalize(weak, new(item.Id, 0)), item));
        }
        Console.WriteLine($"GC: {repeats} passes for back-edge, live key/result, capture, strong, " +
            "discard table, drop fork, strong/weak representatives including collisions.");
    }
}
