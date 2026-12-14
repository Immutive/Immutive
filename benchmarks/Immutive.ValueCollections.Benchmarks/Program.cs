using System.Diagnostics;
using Immutive.ValueCollections;

Console.WriteLine("# Immutive.ValueCollections benchmark");
Console.WriteLine();
Console.WriteLine($"Runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}; {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}; median of 5 rounds; time per operation.");
Console.WriteLine();
Console.WriteLine("| Type | N | Operation | µs | Allocated B |");
Console.WriteLine("|---|---:|---|---:|---:|");
foreach (int n in new[] { 32, 4096 })
{
    var pairs = Enumerable.Range(0,n).Select(i => new KeyValuePair<int,int>(i,i)).Reverse().ToArray();
    foreach (var storage in Enum.GetValues<ValueDictionaryStorage>())
    {
        IValueDictionary<int,int> Make() => new ValueDictionaryBuilder<int,int>(pairs,storage).Build();
        var a = Make(); var b = Make();
        if (!a.Equals(b) || a.GetHashCode() != b.GetHashCode()) throw new Exception("Equality contract");
        var probe = n/2;
        Report(storage.ToString(),n,"construct",() => Make().Count);
        Report(storage.ToString(),n,"lookup",() => a[probe]);
        Report(storage.ToString(),n,"equal",() => a.Equals(b) ? 1 : 0);
        Report(storage.ToString(),n,"hash-cached",() => a.GetHashCode());
        Report(storage.ToString(),n,"hash-uncached-algorithm",() => ValueEquality.DictionaryHash(a));
        Report(storage.ToString(),n,"update",() => a.SetItem(probe,-1)[probe]);
        var updates = Enumerable.Range(0,16).Select(i => new KeyValuePair<int,int>(i,-i)).ToArray();
        Report(storage.ToString(),n,"bulk-16",() => a.SetItems(updates).Count);
        Report(storage.ToString(),n,"builder-edit-16",() => { var builder = a.ToBuilder(); builder.SetItems(updates); return builder.Build().Count; });
        Report(storage.ToString(),n,"repeated-update-16",() => { var map = a; foreach (var pair in updates) map = map.SetItem(pair.Key,pair.Value); return map.Count; });
    }
    foreach (var storage in Enum.GetValues<ValueSetStorage>())
    {
        var data = pairs.Select(p=>p.Key).ToArray();
        IValueSet<int> Make() => new ValueSetBuilder<int>(data,storage).Build();
        var a = Make(); var b = Make();
        if (!a.Equals(b) || a.GetHashCode() != b.GetHashCode()) throw new Exception("Equality contract");
        Report(storage+"Set",n,"construct",() => Make().Count);
        Report(storage+"Set",n,"lookup",() => a.Contains(n/2) ? 1 : 0);
        Report(storage+"Set",n,"equal",() => a.Equals(b) ? 1 : 0);
        Report(storage+"Set",n,"hash-cached",() => a.GetHashCode());
        Report(storage+"Set",n,"hash-uncached-algorithm",() => ValueEquality.SetHash(a));
        Report(storage+"Set",n,"update",() => a.Add(-1).Count);
    }
    var array = Enumerable.Range(0,n).ToValueArray(); var list = Enumerable.Range(0,n).ToValueList();
    var array2 = new ValueArray<int>(array); var list2 = new ValueList<int>(list);
    var tail = Enumerable.Range(0,n).ToValueStack(); var sa = tail.Push(-1); var sb = tail.Push(-1);
    var independent = new ValueStack<int>(sa.ToArray());
    Report("Array",n,"equal",() => array.Equals(array2)?1:0);
    Report("List",n,"equal",() => list.Equals(list2)?1:0);
    Report("Array",n,"index",() => array[n/2]);
    Report("List",n,"index",() => list[n/2]);
    var wrappedBaseline = new WrappedStack(System.Collections.Immutable.ImmutableStack<int>.Empty, 0);
    foreach (var item in Enumerable.Range(0,n)) wrappedBaseline = wrappedBaseline.Push(item);
    Report("WrappedImmutableStack",n,"push",() => AllocationSink.Consume(wrappedBaseline.Push(-1)));
    Report("Stack",n,"push",() => AllocationSink.Consume(tail.Push(-1)));
    Report("WrappedImmutableStack",n,"pop",() => AllocationSink.Consume(wrappedBaseline.Pop()));
    Report("Stack",n,"pop",() => AllocationSink.Consume(tail.Pop()));
    Report("Stack",n,"shared-tail-equal",() => sa.Equals(sb)?1:0);
    Report("Stack",n,"independent-equal",() => sa.Equals(independent)?1:0);
}
static void Report(string kind,int n,string operation,Func<int> action)
{
    int checksum=0;
    for(int i=0;i<32;i++) checksum^=action();
    int iterations=1;
    while(iterations<1048576)
    {
        var start=Stopwatch.GetTimestamp();
        for(int i=0;i<iterations;i++) checksum^=action();
        if(Stopwatch.GetElapsedTime(start).TotalMilliseconds>=8) break;
        iterations*=2;
    }
    double[] us=new double[5], bytes=new double[5];
    for(int r=0;r<5;r++)
    {
        long allocated=GC.GetAllocatedBytesForCurrentThread(), start=Stopwatch.GetTimestamp();
        for(int i=0;i<iterations;i++) checksum^=action();
        us[r]=Stopwatch.GetElapsedTime(start).TotalMicroseconds/iterations;
        bytes[r]=(GC.GetAllocatedBytesForCurrentThread()-allocated)/(double)iterations;
    }
    GC.KeepAlive(checksum);
    Array.Sort(us); Array.Sort(bytes);
    Console.WriteLine(FormattableString.Invariant($"| {kind} | {n} | {operation} | {us[2]:F4} | {bytes[2]:F1} |"));
}

// Compare a BCL immutable stack wrapper with the node-based value stack.
sealed class WrappedStack(System.Collections.Immutable.ImmutableStack<int> items, int count)
{
    // Include count and two hash-cache fields in the wrapper allocation model.
    private readonly int hash = 0, ready = 0;
    public int Count { get; } = count;
    public WrappedStack Push(int item) => new(items.Push(item), checked(Count + 1));
    public WrappedStack Pop() => new(items.Pop(), Count - 1);
    public override int GetHashCode() => HashCode.Combine(hash, ready, Count);
}

// Escape the result so JIT cannot eliminate stack-node allocation.
static class AllocationSink
{
    private static object? last;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public static int Consume(object value) { System.Threading.Volatile.Write(ref last, value); return 1; }
}
