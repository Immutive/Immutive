using System.Runtime.CompilerServices;
using Immutive.Memoization;

static partial class Program
{
    sealed record Back(Key Input);
    enum Root { Memo, Key, Output, Closure, Fifo, Evicted, DiscardMemo }
    sealed record Probe(object Keep, WeakReference Input, WeakReference Output);

    // End the scope of all temporary strong references before checking reachability.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static Probe Create(Root root)
    {
        var key = new Key(5);
        Func<Key, Back> compute = root == Root.Closure ? _ => new(key) : static k => new(k);
        Func<Key, Back> read = root is Root.Fifo or Root.Evicted
            ? Memoize.ByValue(compute, EqualityComparer<Key>.Default, 1).Get
            : Memoize.ByIdentity(compute).Get;
        var result = read(key);
        if (root == Root.Evicted) _ = read(new Key(7));
        object keep = root switch
        {
            Root.Key => (read, key),
            Root.Output => (read, result),
            Root.DiscardMemo => key,
            _ => read
        };
        return new(keep, new(key), new(result));
    }

    static void Lifetime()
    {
        for (int trial = 0; trial < 3; trial++)
        foreach (Root root in Enum.GetValues<Root>())
        {
            var probe = Create(root);
            bool input = root is not (Root.Memo or Root.Evicted);
            bool output = input && root != Root.DiscardMemo;
            // Finalization of a discarded table can need more than one collection.
            for (int pass = 0; pass < 5; pass++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                if (probe.Input.IsAlive == input && probe.Output.IsAlive == output) break;
                if (pass == 4)
                    throw new Exception($"GC {root}, key={probe.Input.IsAlive}, result={probe.Output.IsAlive}");
            }
            GC.KeepAlive(probe.Keep);
        }
    }
}
