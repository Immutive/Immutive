using System.Diagnostics;
using System.Collections.Immutable;
using System.Globalization;
using Immutive.ValueCollections;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var day = new DateOnly(2028, 1, 1);
var dates = new ValueSortedSet<DateOnly>(Enumerable.Range(0,120).Select(day.AddDays));
var moves = Enumerable.Range(120,8).ToDictionary(day.AddDays, i => i-120);
Measure("date-keys8", dates, moves.Keys, false, 4000);
var keys = new ValueSortedSet<int>(Enumerable.Range(0,4096));
Measure("int-first", keys, new HashSet<int>{0,-1,-2}, true, 500);
Measure("int-last", keys, new HashSet<int>{-1,-2,4095}, true, 500);
Measure("int-miss", keys, new HashSet<int>{-1,-2,-3}, false, 500);
Measure("int-cross", keys, Enumerable.Repeat(-1,32).Append(5).ToArray(), true, 500);
Measure("int-large", keys, Enumerable.Repeat(-1,32768).ToArray(), false, 80);
var names = new ValueSortedSet<string>(Enumerable.Range(0,256).Select(i => "SKU-" + i));
Measure("stock", names, new[]{"skip","SKU-230"}, true, 2000);
var reverse = Comparer<int>.Create((a,b) => b.CompareTo(a));
Measure("custom", new ValueSortedSet<int>(Enumerable.Range(0,128),reverse), new[]{-2,3}, true, 2000);
var input = new[]{day,day.AddDays(1)};
var repeated = new[]{input[1],input[1]};
Console.WriteLine($"# proper,{new HashSet<DateOnly>(input).IsProperSupersetOf(repeated)},{input.ToImmutableSortedSet().IsProperSupersetOf(repeated)},{new ValueSortedSet<DateOnly>(input).IsProperSupersetOf(repeated)}");

void Measure<T>(string name, ValueSortedSet<T> set, IEnumerable<T> probes, bool expected, int n)
{
    for(int i=0;i<64;i++) if (set.Overlaps(probes)!=expected) throw new Exception(name);
    GC.Collect();
    long before = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    int matches = 0;
    for(int i=0;i<n;i++) if(set.Overlaps(probes)) matches++;
    var ticks = Stopwatch.GetTimestamp()-start;
    var bytes = GC.GetAllocatedBytesForCurrentThread()-before;
    if(matches!=(expected?n:0)) throw new Exception(name);
    Console.WriteLine($"{args[0]},{args[1]},{name},{n},{ticks*1e9/Stopwatch.Frequency/n:F2},{(double)bytes/n:F2}");
}
