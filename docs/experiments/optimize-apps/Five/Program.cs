using System.ComponentModel.DataAnnotations;
using Immutive.Immutability;
using Immutive.Invariants;
using Immutive.Optimize;
using Immutive.Purity;
using Immutive.StructuralView;
using Immutive.ValueCollections;

var initial = new ValueList<DailyLoad>(Enumerable.Repeat(new DailyLoad(10), 256));
Check(Total(initial) == 2560, "initial");
var session = Dispatch.StructureSchema.BeginEdit(Dispatch.Create(2, 5));
session.EnableHistory(8);
session.Fields.Boxes.SetInput("?", _ => (false, 0));
session.Fields.PerBox.Set(8);
Check(!session.TryBuild(out _, out var format) && format is FormatException, "held");
Check(Total(initial) == 2560, "previous output during invalid input");
session.Fields.Boxes.Set(20);
Check(!session.TryBuild(out _, out var rejected) && rejected is InvariantException, "over capacity");
session.Fields.Boxes.Set(3);
Check(session.TryBuild(out var fixedOrder, out _) && fixedOrder.Boxes == 3 && fixedOrder.PerBox == 8,
    "both edits must be applied together");
var revised = initial.SetItem(42, new DailyLoad(fixedOrder.Boxes * fixedOrder.PerBox));
Check(Total(revised) == 2574, "updated");
Check(session.Undo() && !session.TryBuild(out _, out _), "undo to rejected order");
Check(session.Redo() && session.TryBuild(out var accepted, out _) && accepted == fixedOrder, "redo");
var multiple = revised.SetItem(0, new(7)).SetItem(1, new(12));
Check(Total(multiple) == 2573, "missing single-step lineage");
Check(Total([new(1), new(2)]) == 3, "small input");

var observed = Optimization.Current;
Check(observed.Scans == 2 && observed.Hits == 1 && observed.Updates == 1 && observed.Bypasses == 1,
    $"unexpected execution paths {observed}");
GC.KeepAlive(initial);
GC.KeepAlive(revised);
Console.WriteLine($"PASS five products, dispatch history and checked totals {observed}");

static int Total(ValueList<DailyLoad> days) => days.Sum(day => day.Units);

static void Check(bool valid, string step)
{
    if (!valid) throw new InvalidOperationException(step);
}

[Immutable]
public readonly record struct DailyLoad(int Units);

[Immutable, GenerateInvariantFactory, GenerateStructureSchema("dispatch"), GenerateStructureEdits]
public sealed partial record Dispatch
{
    [Range(1, 20)] public int Boxes { get; }
    [Range(1, 10)] public int PerBox { get; }

    [Invariant(nameof(Boxes), nameof(PerBox)), Pure]
    private static bool Fits(int boxes, int perBox) => (long)boxes * perBox <= 100;
}
