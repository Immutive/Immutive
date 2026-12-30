using System;
using System.Threading;

namespace Immutive.Purity;

// Used only by the out-of-tree test build. Counters hold no Roslyn objects.
internal readonly struct Count : IDisposable
{
    private readonly int index;
    private readonly long before;
    private static readonly string[] names = "CALLBACK;CHECK;BODY;ROW;FIELDS;STORED;AUTOMATIC;SEQUENCE;QUERY;SINGLE;REFERENCE;LAMBDA;IMMUTABLE;GET_MODEL;CACHE_MISS;SYMBOL;ROOT;REBOUND;HELPER;VISITED;ATTR;SELECTION;CAPTURE;PROJECT_MISS;MEMBER;INPUT;LOOKUP".Split(';');
    private static readonly long[] visits = new long[names.Length];
    private static readonly long[] bytes = new long[names.Length];
    public Count(int slot) { index = slot; before = GC.GetAllocatedBytesForCurrentThread(); }
    public static void Hit(int slot) => Interlocked.Increment(ref visits[slot]);
    public void Dispose()
    {
        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Interlocked.Increment(ref visits[index]);
        Interlocked.Add(ref bytes[index], delta);
    }
    public static string Read()
    {
        var rows = new string[names.Length];
        for (int i=0; i<names.Length; i++)
            rows[i] = names[i]+"="+Interlocked.Exchange(ref visits[i],0)+":"+Interlocked.Exchange(ref bytes[i],0);
        return string.Join(" ",rows);
    }
}
