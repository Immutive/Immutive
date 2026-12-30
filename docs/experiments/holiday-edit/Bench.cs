using Quartz.Impl.Calendar;
using System.Diagnostics;
using System.Globalization;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var first = new DateOnly(2028,1,1);
HolidayCalendar Calendar()
{
    var c = new HolidayCalendar { TimeZone = TimeZoneInfo.Utc };
    for(int i=0; i<128; i++) c.AddExcludedDay(first.AddDays(2*i));
    return c;
}

var calendar=Calendar();
var baseline=Calendar();
var queries = Enumerable.Range(0,256).Select(i=>new DateTimeOffset(first.AddDays(i).ToDateTime(TimeOnly.MinValue),TimeSpan.Zero)).ToArray();
var spare=first.AddDays(365);
Measure("time", 65536, 5000, i=> calendar.IsTimeIncluded(queries[i%256]) == ((i&1)==1));
Measure("add-remove", 16384, 50000, i=> calendar.AddExcludedDay(spare) && calendar.RemoveExcludedDay(spare));
Measure("clone", 4096, 250000, i=> ((HolidayCalendar)calendar.Clone()).DaysExcluded.Count==128);
Measure("calendar-equal", 2048, 0, i=> calendar.Equals(baseline));
#if S3
var forward = Enumerable.Range(0,8).Select(i=>(first.AddDays(2*i),first.AddDays(2*i+1))).ToArray();
var back = forward.Select(x=>(x.Item2,x.Item1)).ToArray();
var past = first.AddDays(-1);
var external = baseline.CaptureRevision();
var keys = new Dictionary<HolidayRevision,int>{{external, 42}};
Measure("reschedule", 4096, 250000, i=>calendar.TryReschedule((i&1)==0?forward:back));
Measure("guarded", 4096, 250000, i=>calendar.TryReschedule(calendar.CaptureRevision(),(i&1)==0?forward:back,past));
Measure("revision-key",4096,250000,i=>keys[calendar.CaptureRevision()]==42);
Measure("locked",2048,0,i=>!calendar.TryReschedule(external,forward,first));
var changed = Calendar();
changed.RemoveExcludedDay(first);
var invalid=changed.CaptureRevision();
Measure("stale",4096,0,i=>!calendar.TryReschedule(invalid,forward,past));
if(!calendar.Equals(baseline))throw new Exception("round trip");
// A new date is moved in every edit. Keep the snapshots live, not just the last two keys.
var saved=new HolidayRevision[2048];
var old=first;
var before=GC.GetTotalMemory(true);
for(int i=0;i<saved.Length;i++)
{
    var next=spare.AddDays(i);
    if (!calendar.TryReschedule([(old,next)]))throw new Exception("save");
    saved[i]=calendar.CaptureRevision();
    old=next;
}
var live=GC.GetTotalMemory(true)-before;
if(!saved[0].Days.Contains(spare)||saved[^1].Days.Contains(spare))throw new Exception("stability");
Console.WriteLine($"{args[0]},{args[1]},keep,{saved.Length},,,{live},");
GC.KeepAlive(saved);
#endif

void Measure(string name,int n,int budget,Func<int,bool> check)
{
    for(int i=0;i<512;i++) if(!check(i))throw new Exception("warmup "+name);
    GC.Collect();
    long startB = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    for(int i=0;i<n;i++) if(!check(i))throw new Exception(name);
    long ticks=Stopwatch.GetTimestamp()-start;
    long bytes=GC.GetAllocatedBytesForCurrentThread()-startB;
    Console.WriteLine($"{args[0]},{args[1]},{name},{n},{ticks*1e9/Stopwatch.Frequency/n:F3},{(double)bytes/n:F2},,{budget}");
}
