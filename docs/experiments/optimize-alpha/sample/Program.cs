using System.Diagnostics;
using System.Globalization;
using Immutive.Optimize;
using ReceiptTools;

if (args is ["--inspect", var file, var type])
{
    Environment.ExitCode = Discovery.Show(file,type);
    return;
}
if (args is ["--cost"])
{
    Cost();
    return;
}
if (args is ["--trace"])
    Environment.SetEnvironmentVariable("IMMUTIVE_OPTIMIZE_REPORT","trace");
else if (args is ["--off"])
    AppContext.SetSwitch("Immutive.Optimize.Disable",true);
else if (args.Length>0)
{
    Console.Error.WriteLine("Use --trace, --cost, --off or --inspect PATH_TO_TRUSTED_DLL FULL_TYPE_NAME");
    Environment.ExitCode=2;
    return;
}

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var invoice="Invoice 0042\r\n"+new string('x',1024);
var amounts=Enumerable.Range(0,64).Select(i=>(1200+i)+".5000").ToArray();
Console.WriteLine($"{invoice.Title()}   {Receipt.Amount(amounts[0]):N2}");

// This method mutates state. Every call must execute even after warmup.
for (int n=1;n<=4096;n++)
    if (Receipt.Next("same")!=n) throw new Exception("Skipped a side effect");
Console.WriteLine($"連番 / serial   1 → {Receipt.Calls}");
Console.WriteLine("                                          ns/call     B/call");
Func<string,string> rawTitle=Receipt.Title;
Func<string,decimal> rawAmount=Receipt.Amount;
Compare("first line",_=>rawTitle(invoice).Length,_=>invoice.Title().Length);

// Change the data, keep the same call site. No optimizer API in the calculation.
int mask=0;
int Direct(int i) => (int)rawAmount(amounts[i&mask]);
int Automatic(int i) => (int)Receipt.Amount(amounts[i&mask]);
Compare("repeat",Direct,Automatic);
mask=63;
Compare("cycle 64",Direct,Automatic);
mask=0;
Compare("repeat again",Direct,Automatic);
Optimizer.ClearCurrentThread();

static void Compare(string name, Func<int,int> direct, Func<int,int> configured)
{
    const int n = 8192;
    int? check=null;
    Func<int,int>[] calls = [direct, configured];
    double[][] ns = [new double[9],new double[9]];
    long[] bytes = new long[2];
    for (int batch=-2;batch<9;batch++)
    for (int step=0;step<2;step++)
    {
        int index=(batch+step)&1;
        var call=calls[index];
        int sum=0;
        long start=GC.GetAllocatedBytesForCurrentThread(), t=Stopwatch.GetTimestamp();
        for (int i=0;i<n;i++) sum+=call(i);
        double elapsed=Stopwatch.GetElapsedTime(t).TotalNanoseconds;
        bytes[index]=GC.GetAllocatedBytesForCurrentThread()-start;
        check??=sum;
        if (sum != check) throw new Exception("Different answers");
        if (batch >= 0) ns[index][batch]=elapsed/n;
    }
    for(int index=0;index<2;index++)
    {
        Array.Sort(ns[index]);
        Console.WriteLine($"{name,-14} {(index==0?"direct":"package"),-11} {ns[index][4],8:F1} ns  {bytes[index]/(double)n,6:F1} B/call");
    }
}

// Cumulative elapsed time in a fresh process. Compare with an unwoven build
// (-p:ImmutiveOptimize=off) to include initialization, inspection and training.
static void Cost()
{
    int[] milestones=[1,64,65,512,4096,32768,131072,1048576];
    long[] times=new long[milestones.Length], bytes=new long[milestones.Length];
    decimal total=0;
    long initial=GC.GetAllocatedBytesForCurrentThread();
    long start=Stopwatch.GetTimestamp();
    for (int i=1,j=0; i<=milestones[^1]; ++i)
    {
        total+=Receipt.Amount("1200.50");
        if (i!=milestones[j]) continue;
        times[j]=Stopwatch.GetTimestamp()-start;
        bytes[j++]=GC.GetAllocatedBytesForCurrentThread()-initial;
    }
    if (total!=milestones[^1]*1200.50m) throw new Exception("Unexpected sum");
    Console.WriteLine("calls,us,allocated_bytes");
    for (int j=0; j<times.Length; ++j)
        Console.WriteLine(FormattableString.Invariant($"{milestones[j]},{times[j]*1e6/Stopwatch.Frequency:F1},{bytes[j]}"));
}
