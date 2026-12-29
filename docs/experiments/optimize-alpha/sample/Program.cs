using System.Diagnostics;
using System.Globalization;
using Immutive.Optimize;
using ReceiptTools;

if (args is ["--inspect", var file, var type])
{
    Environment.ExitCode = Discovery.Show(file,type);
    return;
}
if (args.Length != 0 && args is not ["--off"])
{
    Console.Error.WriteLine("Use --off or --inspect PATH_TO_TRUSTED_DLL FULL_TYPE_NAME");
    Environment.ExitCode = 2;
    return;
}

bool disable = args.Contains("--off");
if (disable) AppContext.SetSwitch("Immutive.Optimize.Disable",true);
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var input = "Invoice 0042\r\n"+new string('x',1024);
var title = input.Title();
var total = Receipt.Amount("1200.50");
int first = Receipt.Next("A"), second = Receipt.Next("A");
Console.WriteLine($"{title}   {total:N2}   serial {first} → {second}");
Status((Func<string,string>)Receipt.Title, OptimizationKind.FirstSegment);
Status((Func<string,decimal>)Receipt.Amount, OptimizationKind.InvariantNumber);
Status((Func<string,int>)Receipt.Next, OptimizationKind.Unsupported);
if (first != 1 || second != 2 || title != "Invoice 0042" || total != 1200.50m) throw new Exception("Unexpected result");

// Method groups are untouched, so they give a direct path to the original DLL.
Func<string,string> rawTitle=Receipt.Title;
Func<string,decimal> rawAmount=Receipt.Amount;
var texts=Enumerable.Range(0,64).Select(i=>i+" "+input).ToArray();
var amounts=Enumerable.Range(0,64).Select(i=>(1200+i)+".5000").ToArray();
Compare("first line",i=>rawTitle(texts[i&63]).Length,i=>texts[i&63].Title().Length);
Compare("same amount",i=>(int)rawAmount(amounts[0]),i=>(int)Receipt.Amount(amounts[0]));
Compare("vary amount",i=>(int)rawAmount(amounts[i&63]),i=>(int)Receipt.Amount(amounts[i&63]));
Optimizer.ClearCurrentThread();

void Status(Delegate method, OptimizationKind expected)
{
    var actual=Optimizer.GetStatus(method);
    Console.WriteLine($"{method.Method.Name,-12} {actual}");
    if (actual != (disable ? OptimizationKind.Disabled : expected))
        throw new Exception("Check the Release build, SDK, selected method and Hot Reload settings.");
}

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
        Console.WriteLine($"{name,-14} {(index==0?"direct":"configured"),-11} {ns[index][4],8:F1} ns  {bytes[index]/(double)n,6:F1} B/call");
    }
}
