// Replace Demo/Program.cs in the #553 test kit. Only uses APIs in both versions.
using System.Collections.Immutable;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

var input = new Plan("original", 10, [1, 2, 3]);
var shared = Plan.StructureSchema.BeginEdit(input);
var note = shared.Fields.Note;
var limit = shared.Fields.Limit;
Sample("BeginEdit", _ => GC.KeepAlive(Plan.StructureSchema.BeginEdit(input)));
Sample("BeginEdit+write", _ =>
{
    var session = Plan.StructureSchema.BeginEdit(input);
    session.Fields.Note.Set("first");
    if (session.Fields.Note.Value != "first") throw new Exception();
});
Sample("same", i => note.Set((i & 1) == 0 ? "first" : "second"));
Sample("alternating", i =>
{
    if ((i & 1) == 0) note.Set((i & 2) == 0 ? "first" : "second");
    else limit.Set((i & 2) == 0 ? 7 : 8);
});
if (note.Value != "second" || limit.Value != 8) throw new Exception();
#if !BASELINE
Sample("BeginEdit+checkpoint", _ =>
{
    var session = Plan.StructureSchema.BeginEdit(input);
    var mark = session.CaptureCheckpoint();
    if (session.GetSingleChangedFieldId(mark) != null) throw new Exception();
});
#endif

static void Sample(string label, Action<int> run)
{
    const int n = 8192;
    for (int pass = 0; pass < 2; ++pass)
    {
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < n; ++i) run(i);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        if (pass == 1) Console.WriteLine($"{label} {bytes / (double)n:F2}");
    }
}

[GenerateStructureSchema("stock-plan"), GenerateStructureEdits]
internal sealed record Plan(string Note, long Limit, ImmutableArray<long> Movements);
