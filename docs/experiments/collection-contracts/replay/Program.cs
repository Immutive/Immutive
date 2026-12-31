using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.Collections;
using Immutive.SemanticCollections;
using Immutive.ValueCollections;
using Reports;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length == 0)
{
    var query = typeof(Search).Assembly;
    var refs = query.GetReferencedAssemblies().Select(x => x.Name).Order().ToArray();
    Check(refs.SequenceEqual(["Immutive.Collections.Abstractions", "netstandard"]));
    Console.WriteLine($"{Environment.Version} consumer refs: {string.Join(", ", refs)}");
    ValueArray<int> scores = [100, 90, 60, 60, 45];
    var view = new CheckedScores(scores);
    var events = StoredSequence.Copy([0, 30, 30, 45, 90], allowDuplicates:true);
    var schedule = SteppedSequence.Create(0, 15, 7);
    Check(Search.CountInRange(view, 60, 90) == 3);
    Check(Search.CountInRange(events, 30, 45) == 3);
    Check(Search.CountInRange(schedule, 30, 45) == 2);
    try { _ = new CheckedScores([45, 60]); throw new Exception(); } catch (ArgumentException) {}
    Check(Search.CountInRange(new CheckedScores([60, 45]), 60, 60) == 1);
    foreach (var low in new[]{int.MinValue, 0, 45, 49, 60, 63, 89, 99, 100, 101, int.MaxValue})
    foreach (var high in new[]{int.MinValue, 0, 45, 49, 60, 63, 89, 99, 100, 101, int.MaxValue})
        Check(Search.CountInRange(view, low, high) == scores.Count(x => x >= Math.Min(low,high) && x <= Math.Max(low,high)));
    Console.WriteLine("Matches 3, 3, 2. Rejected wrong order, recovered. 121 score queries matched.");
    return;
}

Console.WriteLine("runtime,n,source,method,round,ns,bytes,checksum");
foreach (int n in new[] { 1024, 65536 })
foreach (bool stored in new[] { false, true })
{
    double[] input = Enumerable.Range(0,n).Select(x => stored ? x / 3 : x * .25d).ToArray();
    SortedSequence values = stored ? StoredSequence.Copy(input, allowDuplicates:true) : SteppedSequence.Create(0,.25,n);
    double[] probes = Enumerable.Range(0,257).Select(i => input[i*509%n] + i%2*.125).ToArray();
    long sum = probes.Sum(k => (long)input.Count(x => x >= k && x <= k+2));
    int repeats = args.Length > 1 ? int.Parse(args[1]) : 100;
    for (int round=-6; round<18; round++)
    for (int slot=0; slot<3; slot++)
    {
        int id = (round + 6 + (round%2 == 0 ? slot : 2-slot))%3;
        long b = GC.GetAllocatedBytesForCurrentThread();
        long t = Stopwatch.GetTimestamp();
        long actual=0;
        for(int r=0;r<repeats;r++)
            actual+=id switch {0=>Concrete(values,probes),1=>Abstract(values,probes),_=>ArraySearch(input,probes)};
        var elapsed=Stopwatch.GetElapsedTime(t);
        long bytes=GC.GetAllocatedBytesForCurrentThread()-b;
        Check(actual==sum*repeats);
        if(round<0) continue;
        string method = id switch {0=>"concrete",1=>"contract",_=>"array"};
        Console.WriteLine($"{Environment.Version},{n},{(stored?"stored":"stepped")},{method},{round},{elapsed.TotalNanoseconds/(repeats*probes.Length):F2},{bytes},{actual}");
    }
}
[MethodImpl(MethodImplOptions.NoInlining)]
static long Concrete(SortedSequence s, double[] keys)
{
    long n=0;
    foreach(var k in keys) n+=s.Range(k,k+2).Count;
    return n;
}
[MethodImpl(MethodImplOptions.NoInlining)]
static long Abstract(ISortedSequence<double> s, double[] keys)
{
    long n=0;
    foreach(var k in keys) n+=Search.CountInRange(s,k,k+2);
    return n;
}
[MethodImpl(MethodImplOptions.NoInlining)]
static long ArraySearch(double[] s, double[] keys)
{
    long n=0;
    foreach(var k in keys) n+=Cut(k+2,true)-Cut(k,false);
    return n;
    int Cut(double x, bool include)
    {
        int l=0,r=s.Length;
        while(l<r)
        {
            int mid=l+((r-l)>>1);
            if(include?s[mid]<=x:s[mid]<x) l=mid+1;
            else r=mid;
        }
        return l;
    }
}
static void Check(bool ok) { if (!ok) throw new Exception("Mismatch"); }
