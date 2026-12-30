using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

var cart = Create(4096, 1);
var edit = Cart.StructureSchema.BeginEdit(cart);
edit.EnableHistory(8);
edit.Fields.Items.ByKey(7).Units.Set(99);
Check("edited", 99);
if (!edit.Undo()) throw new InvalidOperationException("Undo failed");
Check("undo", 7);
if (!edit.Redo()) throw new InvalidOperationException("Redo failed");
Check("redo", 99);

void Check(string step, int expected)
{
    int units = edit.Fields.Items.ByKey(7).Units.Value;
    if (units != expected || cart.Items[6].Units != 7) throw new InvalidOperationException(step);
    Console.WriteLine($"{step,-6}  item 7   draft {units,2}   original {cart.Items[6].Units}");
}

if (args.Contains("--edit"))
{
    Console.WriteLine("Enter item and units (7 14), u = undo, r = redo, empty line = exit");
    int selected = 7;
    while (Console.ReadLine() is { Length: > 0 } line)
    {
        if (line == "u") edit.Undo();
        else if (line == "r") edit.Redo();
        else if (line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var key, var input]
                 && int.TryParse(key, out int id) && id >= 1 && id <= cart.Items.Length
                 && int.TryParse(input, out int value) && value >= 0)
        {
            selected = id;
            edit.Fields.Items.ByKey(id).Units.Set(value);
        }
        else Console.WriteLine("Use 1..4096 and nonnegative units.");
        Console.WriteLine($"item {selected}   draft {edit.Fields.Items.ByKey(selected).Units.Value}   original {cart.Items[selected - 1].Units}");
    }
}

if (args.Contains("--compare"))
{
    // Stable identities for one session only. Changing the originals invalidates manual bindings.
    var session = Cart.StructureSchema.BeginEdit(cart);
    var table = session.Fields.Items;
    long expected = (long)cart.Items.Length * (cart.Items.Length + 1) / 2;
    void Sample(string label, Func<int, int> read)
    {
        var times = new double[7];
        long size = 0;
        for (int pass = -1; pass < 7; pass++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            long sum = 0;
            foreach (var item in cart.Items) sum += read(item.Id);
            double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            size = GC.GetAllocatedBytesForCurrentThread() - before;
            if (sum != expected) throw new InvalidOperationException(label);
            if (pass >= 0) times[pass] = us;
        }
        Array.Sort(times);
        Console.WriteLine(FormattableString.Invariant($"{label} 4096 rows {times[3]:F3} us [{times[0]:F3}, {times[^1]:F3}] {size} B"));
    }
    Sample("Fields", id => session.Fields.Items.ByKey(id).Units.Value);
    Sample("Handle", id => table.ByKey(id).Units.Value);
    long before = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    var map = cart.Items.ToDictionary(x => x.Id, x => table.ByKey(x.Id).Units);
    var setup = Stopwatch.GetElapsedTime(start);
    long setupBytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Console.WriteLine(FormattableString.Invariant($"Manual setup after handle warm-up {setup.TotalMicroseconds:F3} us {setupBytes} B"));
    Sample("Manual", id => map[id].Value);
}

if (!args.Contains("--measure")) return;
Console.WriteLine("rows stride reads/op median_us min_us max_us allocated_B/op");
foreach (var (count, stride, irregular) in new[] {
    (2,1,false), (16,1,false), (4096,1,false), (4096,2,false), (4096,100,false), (8192,2,false),
    (4096,-7,false), (4096,2,true), (4096,100,true), (8192,2,true) })
{
    var model = Create(count, stride);
    // Shift one interior key while keeping the endpoints and the width unchanged.
    if (irregular)
        model = new Cart(model.Items.SetItem(5, model.Items[5] with { Id = model.Items[5].Id + 1 }));
    string label = stride.ToString(System.Globalization.CultureInfo.InvariantCulture) + (irregular ? "*" : "");
    foreach (int reads in new[] { 1, 2, 32 })
    {
        int n = Math.Clamp(500_000 / (count * reads), 16, 1024);
        var times = new double[7];
        var bytes = new long[7];
        for (int pass = -1; pass < times.Length; pass++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++)
                Read(model, reads);
            double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds / n;
            long size = (GC.GetAllocatedBytesForCurrentThread() - before) / n;
            if (pass < 0) continue;
            times[pass] = us;
            bytes[pass] = size;
        }
        Array.Sort(times);
        Array.Sort(bytes);
        Console.WriteLine(FormattableString.Invariant($"{count} {label} {reads} {times[3]:F3} {times[0]:F3} {times[^1]:F3} {bytes[3]}"));
    }

    // Both runs keep sessions over a single shared original. Exclude the model and holder.
    var held = new CartEditSession[128];
    for (int i = 0; i < held.Length; i++) held[i] = Read(model, 2);
    Array.Clear(held);
    long baseline = GC.GetTotalMemory(true);
    for (int i = 0; i < held.Length; i++) held[i] = Read(model, 2);
    long retained = GC.GetTotalMemory(true) - baseline;
    var last = new WeakReference(held[^1]);
    Array.Clear(held);
    GC.GetTotalMemory(true);
    Console.WriteLine($"heap rows={count} stride={label} sessions=128 delta_B={retained} last_alive={last.IsAlive}");
    GC.KeepAlive(model);
}

[MethodImpl(MethodImplOptions.NoInlining)]
static CartEditSession Read(Cart model, int reads)
{
    var session = Cart.StructureSchema.BeginEdit(model);
    for (int i = 0; i < reads; i++)
    {
        var item = model.Items[^(1 + i % model.Items.Length)];
        if (session.Fields.Items.ByKey(item.Id).Units.Value != item.Units)
            throw new InvalidOperationException("Unexpected row");
    }
    return session;
}

static Cart Create(int count, int stride) =>
    new([.. Enumerable.Range(1, count).Select(i => new Item(i * stride, i))]);

public sealed record Item([property: StructureSchemaKey] int Id, int Units);
[GenerateStructureSchema("cart"), GenerateStructureEdits]
public sealed record Cart(ImmutableArray<Item> Items);
