using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using Immutive.ValueCollections;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.WriteLine("mode,round,operation,ns_op,bytes_op");
foreach (bool folded in new[]{false,true})
{
    string[] tokens = ["One",null,"Two","Three","Four"];
    var values = Enumerable.Range(0,64).Select(i => tokens[i%5]).ToImmutableArray();
    var alt = values.Select(s => folded ? s?.ToUpperInvariant() : s).ToImmutableArray();
    IEqualityComparer<string> comparer = folded ? StringComparer.OrdinalIgnoreCase : EqualityComparer<string>.Default;
    ValueArray<string> New() => new(values,comparer);
    var key = New();
    var same = new ValueArray<string>(alt,comparer);
    var list = new ValueList<string>(alt,comparer);
    if (!key.Equals(same) || !key.Equals(list) || !list.Equals(key) ||
        key.GetHashCode()!=list.GetHashCode() || key.GetHashCode()!=ValueEquality.OrderedHash(key))
        throw new Exception();
    var cache = new Dictionary<ValueArray<string>,int>{{key,7}};
    for (int r=0;r<=4;r++)
    {
        void Measure(string op, Func<int> act)
        {
            const int n=32768;
            GC.Collect();
            long bytes=GC.GetAllocatedBytesForCurrentThread();
            long start=Stopwatch.GetTimestamp();
            int sum=0;
            for (int i=0; i<n; i++) sum+=act();
            long elapsed=Stopwatch.GetTimestamp()-start;
            bytes=GC.GetAllocatedBytesForCurrentThread()-bytes;
            GC.KeepAlive(sum);
            if (r>0) Console.WriteLine($"{(folded?"folded":"default")},{r},{op},{elapsed*1e9/Stopwatch.Frequency/n:F2},{(double)bytes/n:F2}");
        }
        Measure("newAndHash",()=>New().GetHashCode());
        Measure("cached",()=>key.GetHashCode());
        Measure("equal",()=>key.Equals(same)?1:0);
        Measure("hit",()=>cache[same]);
    }
}
