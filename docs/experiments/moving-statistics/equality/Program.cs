using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using Immutive.ValueCollections;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.WriteLine("width,round,method,operation,ns_op,B_op");
foreach (int n in new[] {16,512})
{
    var a = Enumerable.Range(0, n).Select(i => i switch {0 => -0d, 1 => double.NaN, _ => (double)i}).ToImmutableArray();
    var b = a.SetItem(0, 0d).SetItem(1, BitConverter.Int64BitsToDouble(0x7ff8000012345678));
    var c = b.SetItem(n-1, -2d);
    if (a == b) throw new Exception();
    for (int trial=1; trial<=4; trial++)
    {
        void Test<T>(string name, Func<ImmutableArray<double>,T> make) where T : class, IEquatable<T>
        {
            T x = make(a), y = make(b), z = make(c);
            if (!x.Equals(y) || x.Equals(z) || y.GetHashCode()!=x.GetHashCode()) throw new Exception();
            var cache = new Dictionary<T,int>{{x,1}};
            if (cache[y]!=1) throw new Exception();
            void Measure(string op, Func<int> work)
            {
                const int count=65536;
                for (int i=0;i<4096;++i) work();
                GC.Collect();
                long bytes=GC.GetAllocatedBytesForCurrentThread();
                long start=Stopwatch.GetTimestamp();
                int sum=0;
                for (int i=0;i<count;++i) sum+=work();
                long elapsed=Stopwatch.GetTimestamp()-start;
                bytes=GC.GetAllocatedBytesForCurrentThread()-bytes;
                GC.KeepAlive(sum);
                Console.WriteLine($"{n},{trial},{name},{op},{elapsed*1e9/Stopwatch.Frequency/count:F2},{(double)bytes/count:F2}");
            }
            Measure("newAndHash", () => make(b).GetHashCode());
            Measure("equal", () => x.Equals(y)?1:0);
            Measure("hit", () => cache[y]);
        }
        void Standard() => Test("standard", v => new StandardKey(v));
        void Product() => Test("value", v => new ValueArray<double>(v));
        if (trial%2==1) { Standard(); Product(); } else { Product(); Standard(); }
    }
}

// Same backing store and element rules. Single-threaded private control with cached hash.
sealed class StandardKey(ImmutableArray<double> source) : IEquatable<StandardKey>
{
    readonly ImmutableArray<double> items = source;
    int? cached;
    public bool Equals(StandardKey other) => other != null && items.AsSpan().SequenceEqual(other.items.AsSpan());
    public override bool Equals(object other) => Equals(other as StandardKey);
    public override int GetHashCode()
    {
        if (cached is int h) return h;
        var hash = new HashCode();
        hash.Add(items.Length);
        foreach (double x in items) hash.Add(x);
        int result = hash.ToHashCode();
        cached = result;
        return result;
    }
}
