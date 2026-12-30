using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using Immutive.ValueCollections;
using Stats = (double Mean, double Variance, double Min, double Max);

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string[] arms = ["math","accord","quanta","original","real","tick"];
Func<double, Stats> Make(string name, int width)
{
    if(name == "real") return new RealWindow(width).Push;
    if(name == "tick") return new TickWindow(width).Push;
    if(name == "original")
    {
        var w = new StandaloneProbe.MovingStatistics(width);
        return x => {w.Push(x); return (w.Mean,w.Variance,w.Minimum,w.Maximum);};
    }
    return Peer.Create(name,width);
}
static string Hex(double x) => BitConverter.DoubleToUInt64Bits(x).ToString("x16");
if(args[0]=="check")
{
    var cases = File.ReadLines(args[1]).Select(line=>line.Split('\t')).GroupBy(row=>row[0]).ToArray();
    foreach(var name in arms)
    foreach(var c in cases)
    {
        int w = int.Parse(c.First()[1]);
        if(w==1 || (name=="tick" && c.Key!="integers" && !c.Key.StartsWith("ticks"))) continue;
        var push=Make(name,w);
        foreach(var row in c)
        {
            var x=BitConverter.UInt64BitsToDouble(Convert.ToUInt64(row[3],16));
            var (m,v,l,h)=push(x);
            Console.WriteLine($"{name}\t{c.Key}\t{row[2]}\t{Hex(m)}\t{Hex(v)}\t{Hex(l)}\t{Hex(h)}");
        }
    }
    return;
}
if(args[0]=="limits")
{
    foreach(var a in new[]{"tick","real"})
    {
        foreach(int n in new[]{int.MinValue,0,1,65537,int.MaxValue})
        {
            try {Make(a,n); throw new Exception("invalid window accepted");}
            catch(ArgumentOutOfRangeException) {}
        }
        foreach(int w in new[]{2,3,16,17,511,512,513,4096,65535,65536})
        {
            var push=Make(a,w);
            for(int i=0;i<w;i++) push(int.MaxValue);
            if(a=="tick") foreach(double x in new[]{1.125,double.NaN,double.NegativeInfinity,double.PositiveInfinity,2147483648d,-2147483649d})
            {
                try {push(x);throw new Exception("invalid tick accepted");}
                catch(ArgumentOutOfRangeException) {}
            }
            var r=push(int.MinValue);
            double expected=Math.Pow(4294967295d,2)/w;
            if(Math.Abs(r.Variance-expected)>expected*4e-16 || r.Min!=int.MinValue || r.Max!=int.MaxValue) throw new Exception("range");
            for(int j=1;j<w;j++) r=push(int.MinValue);
            if(r.Mean!=int.MinValue || r.Variance!=0 || r.Min!=int.MinValue || r.Max!=int.MinValue) throw new Exception("eviction");
            Console.WriteLine($"{a},{w},ok");
        }
    }
    return;
}
if(args[0]=="history"){ History.Run(int.Parse(args[1])); return; }
if(args[0]!="time") throw new ArgumentException();
int round=int.Parse(args[1]);
foreach(int w in new[]{16,512,4096,65536})
foreach(string pattern in new[]{"varied","rising"})
{
    int n=w==65536 ? w : 16384;
    var input=new double[n];
    for(int i=0;i<n;i++) input[i]=pattern=="rising" ? i : (i*7919 % 9973)-4986;
    foreach(string name in arms.Skip(round%arms.Length).Concat(arms.Take(round%arms.Length)))
    {
        if(w==65536 && name is not ("real" or "tick")) continue;
        var warm=Make(name,w);
        for(int i=0;i<w+512;i++) warm(input[i%n]);
        var pool=new Func<double,Stats>[w>4096?8:32];
        long live=GC.GetTotalMemory(true);
        long start=GC.GetAllocatedBytesForCurrentThread();
        for(int j=0;j<pool.Length;j++)pool[j]=Make(name,w);
        long created=GC.GetAllocatedBytesForCurrentThread()-start;
        for(int j=0;j<pool.Length;j++)for(int k=0;k<w;k++)pool[j](input[k]);
        long change=GC.GetTotalMemory(true)-live;
        GC.KeepAlive(pool);
        var push=Make(name,w);
        for(int k=0;k<w;k++)push(input[k]);
        double keep=0;
        GC.Collect();
        start=GC.GetAllocatedBytesForCurrentThread();
        long t=Stopwatch.GetTimestamp();
        foreach(double x in input)
        {
            var s=push(x);
            keep+=s.Mean+s.Variance+s.Min+s.Max;
        }
        long elapsed=Stopwatch.GetTimestamp()-t;
        long allocated=GC.GetAllocatedBytesForCurrentThread()-start;
        if(!double.IsFinite(keep))throw new Exception($"non-finite checksum {name}");
        var times=new long[n];
        for(int i=0;i<n;i++)
        {
            long a=Stopwatch.GetTimestamp();
            var s=push(input[i]);
            times[i]=Stopwatch.GetTimestamp()-a;
            keep+=s.Mean+s.Variance+s.Min+s.Max;
        }
        GC.KeepAlive(keep);
        Array.Sort(times);
        double ns=1e9/Stopwatch.Frequency;
        Console.WriteLine($"{round},{name},{w},{pattern},{n},{ns*elapsed/n:F3},{ns*times[(int)Math.Ceiling(n*.99)-1]:F2},{ns*times[^1]:F2},{(double)allocated/n:F3},{created/pool.Length},{(double)change/pool.Length:F1}");
    }
}
