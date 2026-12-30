using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Immutive.Immutability;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

// Standalone probe for #483. Uses private field names only to check the lifetime of the
// actual position array. Never include this instrumentation in a timed build or a product.
bool enabled = args.Single() switch { "auto" => true, "off" => false, _ => throw new ArgumentException() };
foreach (int count in new[] { 16, 4096, 8192 })
{
    const int samples = 128;
    int stride = count == 8192 ? 2 : 1;
    var model = new Cart([.. Enumerable.Range(1, count).Select(i => new Item(i * stride, i))]);
    var held = new CartEditSession[samples];
    var arrays = new WeakReference?[samples];
    var sessions = new WeakReference[samples];
    var stale = new EditField<int>[samples];

    // Warm up reflection, generated factories and replacement before taking a baseline.
    Open(model, stride, held, sessions, arrays);
    Replace(held, stale);
    Array.Clear(stale);
    Array.Clear(sessions);
    Array.Clear(arrays);
    long before = Collect();
    Open(model, stride, held, sessions, arrays);
    long delta = Collect() - before;
    int live = Alive(arrays);
    if (live != (enabled ? samples : 0)) throw new Exception("unexpected initial indexes");
    Replace(held, stale);
    Collect();
    int after = Alive(arrays);
    int pinned = Alive(sessions);
    if (after != 0) throw new Exception("expired index still reachable");
    GC.KeepAlive(stale);
    Array.Clear(stale);
    Collect();
    int remaining = Alive(sessions);
    if (remaining != 0) throw new Exception("released session still reachable");
    Console.WriteLine($"{args[0]} rows={count} sessions={samples} heapDelta={delta} " +
        $"indexes={live} afterReload={after} sessionsWithStaleFields={pinned} afterRelease={remaining}");
}

// One shared original, 100 successive groups of 128 fresh sessions.
// Observe natural GC counts inside each ten-group interval and force a full GC only at its end.
{
    const int n = 128;
    var model = new Cart([.. Enumerable.Range(1, 4096).Select(i => new Item(i, i))]);
    var held = new CartEditSession[n];
    var arrays = new WeakReference?[n];
    var sessions = new WeakReference[n];
    var stale = new EditField<int>[n];
    Collect();
    for (int batch = 1; batch <= 10; batch++)
    {
        int gen0 = GC.CollectionCount(0);
        int gen1 = GC.CollectionCount(1);
        int gen2 = GC.CollectionCount(2);
        for (int group = 0; group < 10; group++)
        {
            Open(model, 1, held, sessions, arrays);
            Replace(held, stale);
            Array.Clear(stale);
        }
        int g0 = GC.CollectionCount(0) - gen0;
        int g1 = GC.CollectionCount(1) - gen1;
        int g2 = GC.CollectionCount(2) - gen2;
        long heap = Collect();
        if (Alive(sessions) != 0 || Alive(arrays) != 0) throw new Exception("last group retained");
        Console.WriteLine($"{args[0]} completed={batch * n * 10} g0={g0} g1={g1} g2={g2} heap={heap}");
    }
    GC.KeepAlive(model);
}

static long Collect()
{
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    return GC.GetTotalMemory(false);
}
static int Alive(WeakReference?[] refs) => refs.Count(r => r?.IsAlive == true);

[MethodImpl(MethodImplOptions.NoInlining)]
static void Open(Cart model, int stride, CartEditSession[] held, WeakReference[] sessions, WeakReference?[] arrays)
{
    const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
    var draftField = typeof(CartEditSession).BaseType!.GetField("draft", flags)!;
    for (int i = 0; i < held.Length; i++)
    {
        var edit = held[i] = Cart.StructureSchema.BeginEdit(model);
        sessions[i] = new(edit);
        var last = model.Items[^1];
        if (edit.Fields.Items.ByKey(stride).Units.Value != 1 ||
            edit.Fields.Items.ByKey(last.Id).Units.Value != last.Units)
            throw new Exception("wrong field");
        var draft = draftField.GetValue(edit)!;
        var index = draft.GetType().GetField("OriginalIndex", flags)!.GetValue(draft);
        if (index == null) continue;
        var map = (int[])index.GetType().GetField("positions", flags)!.GetValue(index)!;
        if (map.Length != last.Id - stride + 1) throw new Exception("wrong width");
        arrays[i] = new(map);
    }
}

[MethodImpl(MethodImplOptions.NoInlining)]
static void Replace(CartEditSession[] held, EditField<int>[] stale)
{
    for (int i = 0; i < held.Length; i++)
    {
        var edit = held[i];
        var original = edit.Original;
        stale[i] = edit.Fields.Items.ByKey(original.Items[0].Id).Units;
        edit.ObserveExternal(original with { });
        if (!edit.ReloadExternal()) throw new Exception("failed reload");
    }
    Array.Clear(held);
}

[Immutable] public sealed record Item([property: StructureSchemaKey] int Id, int Units);
[Immutable, GenerateStructureSchema("cart"), GenerateStructureEdits]
public sealed record Cart(ImmutableArray<Item> Items);
