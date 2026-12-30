using Immutive.ValueCollections;
using System.Diagnostics;
using System.Globalization;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.WriteLine("shape,round,bytes_node,live_B,push_ns,pop_ns,cold_hash_ns_element,hot_hash_ns,equal_ns_element");
Run("slot", (1d,2d,3d));
Run("reference", "navigate");
Run("long", 42L);
Run("int", 42);

static void Run<T>(string kind, T item)
{
    const int n = 131072;
    ValueStack<T> Fill()
    {
        var node = ValueStack<T>.Empty;
        for (int i=0; i<n; i++) node = node.Push(item);
        return node;
    }
    for (int turn=0; turn<=5; ++turn)
    {
        long startLive = GC.GetTotalMemory(true);
        long b = GC.GetAllocatedBytesForCurrentThread();
        long t = Stopwatch.GetTimestamp();
        var stack = Fill();
        double push = Elapsed(t);
        b = GC.GetAllocatedBytesForCurrentThread()-b;
        long live = GC.GetTotalMemory(true)-startLive;
        var p = stack;
        t = Stopwatch.GetTimestamp();
        while (!p.IsEmpty) p = p.Pop();
        double pop = Elapsed(t);
        t = Stopwatch.GetTimestamp();
        int code = stack.GetHashCode();
        double cold = Elapsed(t);
        t = Stopwatch.GetTimestamp();
        for (int i=0; i<n; ++i) if (stack.GetHashCode()!=code) throw new Exception();
        double hot = Elapsed(t);
        var other = Fill();
        t = Stopwatch.GetTimestamp();
        if (!other.Equals(stack)) throw new Exception();
        double equal = Elapsed(t);
        if (turn>0) Console.WriteLine($"{kind},{turn},{(double)b/n:F2},{live},{push:F2},{pop:F2},{cold:F2},{hot:F2},{equal:F2}");
        GC.KeepAlive(stack);
    }
    static double Elapsed(long t) => (Stopwatch.GetTimestamp()-t)*1e9/Stopwatch.Frequency/n;
}
