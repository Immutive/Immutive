using System.Diagnostics;
using System.Reflection;
using System.Text;
using Rows = Immutive.ValueCollections.ValueList<int>;

using var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Invoice.cs")!);
var source=reader.ReadToEnd();
var timer=Stopwatch.StartNew();
var plan=await Plan.Analyze(source);
Check(plan.Scope==Scope.SingleEdit,plan.Reason);
var binding=new Binding(plan);
Console.WriteLine($"BIND {timer.Elapsed.TotalMilliseconds:F2} ms incl. Roslyn/JIT, emitted {Encoding.UTF8.GetByteCount(plan.EmitSession())} B");
if (args.Contains("--show")) Console.WriteLine(plan.EmitSession());
var raw=binding.Raw;
var fast=binding.Create();
var hand=new Manual();
var mutable=await Variant(source.Replace("ValueList<int>","System.Collections.Generic.List<int>")
    .Replace("rows = rows.SetItem(index, value);","rows[index] = value;"),Scope.Original,"mutable-input");
var original=mutable.Build().GetType("Invoice",true)!.GetMethod("Total")!.CreateDelegate<Func<List<int>,long>>();
List<int> list=[100];
Check(original(list)==1,"mutable initial");
list[0]=250;
Check(original(list)==2,"mutated input");
await Variant(source.Replace("[Pure]",""),Scope.Original,"no-check");
var hidden=await Variant(source.Replace("[Pure]", "public static int Rate=1; [Pure]")
    .Replace("value / 100","value * Rate"), Scope.Original,"PURE001");
var settings=new Binding(hidden);
var read=settings.Create();
Rows one=[100];
Check(read.Read(one)==100,"initial rate");
settings.Source.GetField("Rate")!.SetValue(null,3);
Check(read.Read(one)==300,"stale total with mutable state");
await Variant(source.Replace("value / 100","100 / value"), Scope.Original,"PURE002");
await Variant(source.Replace("value / 100","System.Math.Sign(value)"),Scope.Original,"PURE003");
await Variant(source.Replace("SetItem(index, value)","SetItem(index, value + 1)"),Scope.SameSnapshot,"unknown-edit");
await Variant(source.Replace("(long)Points(x)","(long)Points(x) + 1"),Scope.Original,"unknown-reduction");
await Variant(source.Replace("long Total(ValueList<int> rows)",
    "ValueList<int> rows = ValueList<int>.Empty; public static long Total(ValueList<int> unrelated)"),
    Scope.Original,"unknown-reduction");
var overflow=await Variant(source.Replace("int Points","long Points")
    .Replace("value / 100","value == 0 ? 0L : long.MaxValue"),Scope.SameSnapshot,"sum-overflow-possible");
var wide=new Binding(overflow);
var widePlan=wide.Create();
Rows large=[1,0];
Check(widePlan.Read(large)==long.MaxValue && widePlan.Read(large)==long.MaxValue,"long replay");
try { widePlan.Edit(ref large,1,1); throw new Exception("lost overflow"); }
catch (OverflowException) { Check(large[1]==1,"order of assignment and exception"); }

var rng=new Random(440);
Rows rows=new(Enumerable.Range(0,32));
long expected=raw.Total(rows);
Check(fast.Read(rows)==expected && hand.Read(rows)==expected,"first scan");
for (int j=0;j<2048;j++)
{
    if (j%37==0) rows=rows.SetItem(0,j*100); // missed edit from outside the session
    if (j%53==0) rows=new Rows([..rows, j]);
    int at=rng.Next(rows.Count);
    int amount=j%3==0 ? int.MinValue : j%3==1 ? int.MaxValue : rng.Next();
    Rows a=rows,b=rows;
    expected=raw.Edit(ref rows,at,amount);
    Check(fast.Edit(ref a,at,amount)==expected && hand.Edit(ref b,at,amount)==expected &&
          rows.SequenceEqual(a) && rows.SequenceEqual(b),"oracle");
    rows=a;
    hand.Read(a);
}
Check(fast.Deltas>1800 && fast.Scans>40,"missing fallback");
foreach (var f in new[] {raw.Edit,fast.Edit,hand.Edit})
{
    Rows r=rows;
    try { f(ref r,-1,123); throw new Exception("lost invalid index"); }
    catch (ArgumentOutOfRangeException) { Check(ReferenceEquals(r,rows),"invalid edit changed rows"); }
}
Console.WriteLine($"PASS Delta 2048 edits, auto delta={fast.Deltas} scans={fast.Scans}, exceptions, mutable rate, external updates");
if (args.Contains("--check")) return;

var million=new Rows(Enumerable.Range(1,1_000_000));
Rows plain=million, derived=million, manual=million;
var auto=binding.Create();
hand=new Manual();
// Three different paths in the persistent tree. Restore the original value
// after each change so any number of repetitions has the same oracle.
int[] positions=[99,99,389_021,389_021,999_989,999_989];
int[] values=[1000,100,-4432,389_022,1100,999_990];
Measure.Run("delta-edit",values.Length,
    i=>raw.Edit(ref plain,positions[i],values[i]),
    i=>auto.Edit(ref derived,positions[i],values[i]),
    i=>hand.Edit(ref manual,positions[i],values[i]),fastRepeats:4096);
Check(auto.Scans==1,"unexpected rescan");
Console.WriteLine($"WORK Started with 1,000,000 rows. scans={auto.Scans}, patches={auto.Deltas}, retained=one current list and one sum");
var small=new Rows(Enumerable.Range(0,4096));
Measure.Run("delta-cold",96,
    _=>raw.Total(small), _=>binding.Create().Read(small), _=>new Manual().Read(small));
Measure.Run("delta-same",96,
    _=>raw.Total(small), _=>auto.Read(small), _=>hand.Read(small),fastRepeats:2048);
var alternative=small.SetItem(0,302);
Measure.Run("delta-external",96,
    i=>raw.Total(i%2==0?small:alternative),i=>auto.Read(i%2==0?small:alternative),i=>hand.Read(i%2==0?small:alternative));

static async Task<Plan> Variant(string text,Scope scope,string reason)
{
    var p=await Plan.Analyze(text);
    Check(p.Scope==scope && p.Reason==reason,$"expected {reason}, got {p.Scope}/{p.Reason}");
    Console.WriteLine($"CHECK {p.Reason} => {scope}");
    return p;
}
static void Check(bool valid,string why)
{
    if (!valid) throw new InvalidOperationException(why);
}

internal delegate long Edit(ref Rows rows,int index,int value);
internal sealed class Binding
{
    public Type Source {get;}
    public (Func<Rows,long> Total,Edit Edit) Raw {get;}
    private readonly Func<Derived> create;
    internal Binding(Plan plan)
    {
        var compiled=plan.Build();
        Source=compiled.GetType("Invoice",true)!;
        Raw=(Source.GetMethod("Total")!.CreateDelegate<Func<Rows,long>>(),Source.GetMethod("Edit")!.CreateDelegate<Edit>());
        var session=compiled.GetType("Session",true)!;
        create=()=>new Derived(session);
    }
    public Derived Create()=>create();
}

internal sealed class Derived(Type type)
{
    private readonly object instance=Activator.CreateInstance(type)!;
    public Func<Rows,long> Read => field ??= type.GetMethod("Read")!.CreateDelegate<Func<Rows,long>>(instance);
    public Edit Edit => field ??= type.GetMethod("Edit")!.CreateDelegate<Edit>(instance);
    public int Deltas=>(int)type.GetField("DeltaCount")!.GetValue(instance)!;
    public int Scans=>(int)type.GetField("Scans")!.GetValue(instance)!;
}

// Written independently, with the same one-snapshot limit.
internal sealed class Manual
{
    private Rows? last;
    private long sum;
    internal long Read(Rows rows)
    {
        if (!ReferenceEquals(last,rows))
        {
            long next=0;
            foreach (int x in rows) next+=x/100;
            last=rows;
            sum=next;
        }
        return sum;
    }
    internal long Edit(ref Rows rows,int index,int amount)
    {
        var old=rows;
        rows=old.SetItem(index,amount);
        if (!ReferenceEquals(last,old)) return Read(rows);
        sum+=amount/100L-old[index]/100L;
        last=rows;
        return sum;
    }
}
