using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;
#if !BASELINE
using Immutive.PrefixSums;
#endif

Measure(false);
#if !BASELINE
Measure(true);
var (mark, editor, input) = Release();
GC.Collect();
GC.WaitForPendingFinalizers();
GC.Collect();
if (editor.IsAlive || input.IsAlive) throw new Exception("Checkpoint retained a session or model");
GC.KeepAlive(mark);
Console.WriteLine("Checkpoint retained, session and model released.");

var edit = Plan.StructureSchema.BeginEdit(new("opening", 10, [8, -9, 5]));
var fields = edit.Fields;
string noteId = fields.Note.Id, limitId = fields.Limit.Id;
PrefixSumIndex index = PrefixSumIndex.Create(edit.Original.Movements.AsSpan());
int first = index.IndexOfFirstOutside(0, edit.Original.Limit);
var before = edit.CaptureCheckpoint();
Console.WriteLine($"initial: net {index.Total}, first violation {first} (zero based, -1 = none)");
bool demo = args.Length == 0;
string[] commands = demo ? ["note=check", "1=-3", "limit=9", "0=?", "1=-2", "0=7", "batch"] : args;
int step = 0;
foreach (var command in commands)
{
    string action;
    if (command == "batch")
        edit.Batch(f => { f.Movements.ByIndex(2).Set(4); f.Limit.Set(10); });
    else
    {
        var pair = command.Split('=', 2);
        if (pair.Length != 2) throw new ArgumentException("Expected note=text, limit=n or index=n");
        if (pair[0] == "note") fields.Note.Set(pair[1]);
        else if (pair[0] == "limit")
            fields.Limit.SetInput(pair[1], s => (long.TryParse(s, out var v) && v >= 0, v));
        else if (int.TryParse(pair[0], out int row) && (uint)row < (uint)fields.Movements.Count)
            fields.Movements.ByIndex(row).SetInput(pair[1], s => (long.TryParse(s, out var v), v));
        else throw new ArgumentException("Choose a movement from 0 to 2");
    }

    var id = edit.GetSingleChangedFieldId(before);
    if (id == noteId)
        action = "reuse";
    else if (id == limitId)
    {
        first = index.IndexOfFirstOutside(0, fields.Limit.Value);
        action = "query";
    }
    else
    {
        // The changed column alone cannot identify a specific row.
        if (!edit.TryBuild(out var plan, out var error))
        {
            if (!edit.HasInvalidInput) throw error!;
            Console.WriteLine($"{command}: pending");
            if (demo && step is not (3 or 4)) throw new Exception(command);
            step++;
            continue; // Keep the checkpoint corresponding to the last complete result.
        }
        index = PrefixSumIndex.Create(plan.Movements.AsSpan());
        first = index.IndexOfFirstOutside(0, plan.Limit);
        action = "rebuild";
    }
    before = edit.CaptureCheckpoint();
    Console.WriteLine($"{command}: {action}, net {index.Total}, first violation {first}");

    // Test oracle only. Do this independently of the optimized display.
    if (!edit.TryBuild(out var full, out var failure)) throw failure!;
    Int128 total = 0;
    int expected = -1;
    for (int i = 0; i < full.Movements.Length; i++)
    {
        total += full.Movements[i];
        if (expected == -1 && (total < 0 || total > full.Limit)) expected = i;
    }
    if (first != expected || index.Total != total) throw new Exception(command);
    if (demo && action != (step switch { 0 => "reuse", 2 => "query", _ => "rebuild" }))
        throw new Exception("Unexpected path " + command);
    step++;
}

[MethodImpl(MethodImplOptions.NoInlining)]
static (EditCheckpoint, WeakReference, WeakReference) Release()
{
    var source = new Plan("demo", 10, [1, 2, 3]);
    var session = Plan.StructureSchema.BeginEdit(source);
    var mark = session.CaptureCheckpoint();
    session.Fields.Note.Set("changed");
    return (mark, new(session), new(source));
}
#endif

static void Measure(bool observe)
{
    var session = Plan.StructureSchema.BeginEdit(new("original", 10, [1, 2, 3]));
    var field = session.Fields.Note;
    var id = field.Id;
    for (int round = 0; round < 2; round++)
    {
        const int n = 8192;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < n; i++)
        {
#if !BASELINE
            var mark = observe ? session.CaptureCheckpoint() : default;
#endif
            field.Set(i % 2 == 0 ? "first" : "second");
#if !BASELINE
            if (observe && session.GetSingleChangedFieldId(mark) != id) throw new Exception(id);
#endif
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        if (round == 1) Console.WriteLine($"Observe {observe}: {bytes / (double)n:F2} B/edit");
    }
}

[GenerateStructureSchema("stock-plan"), GenerateStructureEdits]
internal sealed record Plan(string Note, long Limit, ImmutableArray<long> Movements);
