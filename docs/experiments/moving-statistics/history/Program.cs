using Immutive.ValueCollections;
using System.Diagnostics;
using System.Globalization;

// Out-of-sample consumer. Routing rules retain an undo history and index distinct paths.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var paths = Enumerable.Range(0,128).Select(i => new[]{"Inbox", $"Team-{i}", "Open"}).ToArray();
const int count = 65536;
Console.WriteLine("version,trial,ns_edit,bytes_edit,retained_B,groups,restored");
for (int trial=0; trial<=5; trial++)
{
    long start=GC.GetTotalMemory(true);
    var undo = ValueStack<Revision>.Empty;
    var index = new Dictionary<ValueArray<string>,int>(paths.Length);
    long bytes = GC.GetAllocatedBytesForCurrentThread();
    long t = Stopwatch.GetTimestamp();
    for (int i=0; i<count; i++)
    {
        var path = new ValueArray<string>(paths[i%paths.Length], StringComparer.OrdinalIgnoreCase);
        undo = undo.Push(new Revision(i,path));
        index[path]=i;
    }
    long elapsed = Stopwatch.GetTimestamp()-t;
    bytes = GC.GetAllocatedBytesForCurrentThread()-bytes;
    long live=GC.GetTotalMemory(true)-start;
    if (index.Count != paths.Length || undo.Count!=count) throw new Exception();
    var branch = undo.Pop().Push(new Revision(-1,undo.Peek().Path));
    if (branch.Peek().Id!=-1 || undo.Peek().Id!=count-1 || !ReferenceEquals(undo.Pop(),branch.Pop()))
        throw new Exception();
    for (int i=0;i<paths.Length;i++)
    {
        var lower = new ValueArray<string>(paths[i].Select(x=>x.ToLowerInvariant()),StringComparer.OrdinalIgnoreCase);
        if (index[lower]!=count-paths.Length+i) throw new Exception();
    }
    int restored=0;
    for (int i=count-1; i>=0; i--)
    {
        var revision=undo.Peek();
        if (revision.Id!=i || !revision.Path.SequenceEqual(paths[i%paths.Length])) throw new Exception();
        undo=undo.Pop();
        restored++;
    }
    if (!undo.IsEmpty) throw new Exception();
    if (trial>0) Console.WriteLine($"{args[0]},{trial},{elapsed*1e9/Stopwatch.Frequency/count:F2},{(double)bytes/count:F2},{live},{index.Count},{restored}");
    GC.KeepAlive(index);
}
sealed record Revision(int Id, ValueArray<string> Path);
