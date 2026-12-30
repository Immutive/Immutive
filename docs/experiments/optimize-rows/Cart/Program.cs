using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using Immutive.Immutability;
using Immutive.Invariants;
using Immutive.Purity;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;
using Immutive.ValueCollections;

int count = args.Length > 0 ? int.Parse(args[0]) : 4096;
if (count is < 2 or > 8192) throw new ArgumentOutOfRangeException(nameof(count));
var cart = new Cart([.. Enumerable.Range(1, count).Select(i => new Item(i, 3))]);
var edit = Cart.StructureSchema.BeginEdit(cart);
edit.EnableHistory(20);
var quantities = new ValueList<int>(cart.Items.Select(x => x.Units));
var revised = quantities.SetItem(1, 5);
Console.WriteLine($"Sum {Total(quantities)} -> {Total(revised)}");
edit.Fields.Items.ByKey(2).Units.Set(5);
Display();
if (!edit.Undo() || ReadAll() != 3L * count || !edit.Redo() || ReadAll() != 3L * count + 2)
    throw new InvalidOperationException("History mismatch");

int iterations = Math.Max(1, 4096 / count);
if (args.Contains("--compare"))
{
    // This comparison keeps all row identities and the editor fixed. Rebuild on replacement.
    Sample("Fields per read", ReadAll);
    var rows = edit.Fields.Items;
    long ReadTable()
    {
        long total = 0;
        foreach (var item in cart.Items) total += rows.ByKey(item.Id).Units.Value;
        return total;
    }
    Sample("One table handle", ReadTable);
    long start = Stopwatch.GetTimestamp();
    long before = GC.GetAllocatedBytesForCurrentThread();
    var fields = cart.Items.ToDictionary(x => x.Id, x => rows.ByKey(x.Id).Units);
    long built = GC.GetAllocatedBytesForCurrentThread() - before;
    Console.WriteLine($"Manual setup after table warm-up: {Stopwatch.GetElapsedTime(start).TotalMicroseconds:F2} us, {built} B allocated");
    Sample("Manual field map", () =>
    {
        long total = 0;
        foreach (var item in cart.Items) total += fields[item.Id].Value;
        return total;
    });
}
void Sample(string name, Func<long> work)
{
    var times = new double[7];
    long allocated = 0;
    for (int batch = -1; batch < times.Length; batch++)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
            if (work() != 3L * count + 2) throw new InvalidOperationException("Wrong total");
        double micros = Stopwatch.GetElapsedTime(start).TotalMicroseconds / iterations;
        allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
        if (batch >= 0) times[batch] = micros;
    }
    Array.Sort(times);
    Console.WriteLine($"{name} x {count}: {times[3]:F2} us [{times[0]:F2}, {times[^1]:F2}], {allocated} B");
}
if (args.Contains("--edit"))
{
    Console.WriteLine($"1..{count} and units, u = undo, r = redo, empty line = exit");
    while (Console.ReadLine() is { Length: > 0 } line)
    {
        if (line == "u") edit.Undo();
        else if (line == "r") edit.Redo();
        else if (line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var code, var input]
                 && int.TryParse(code, out int id) && id >= 1 && id <= count)
            edit.Fields.Items.ByKey(id).Units.SetInput(input, s => (int.TryParse(s, out int n) && n is >= 0 and <= 99, n));
        else Console.WriteLine("Use id and units (0..99).");
        Display();
    }
}

void Display()
{
    if (edit.HasInvalidInput) { Console.WriteLine("Pending input"); return; }
    long total = ReadAll();
    bool valid = Capacity.TryCreate(checked((int)total), 3 * count + 10, out _, out _);
    Console.WriteLine($"Units {total}, within limit = {valid}");
}

long ReadAll()
{
    long sum = 0;
    foreach (var item in cart.Items)
        sum += edit.Fields.Items.ByKey(item.Id).Units.Value;
    return sum;
}

static int Total(ValueList<int> items) => items.Sum(item => item);

[Immutable] public sealed record Item([property: StructureSchemaKey] int Id, int Units);

[Immutable, GenerateStructureSchema("cart"), GenerateStructureEdits]
public sealed record Cart(ImmutableArray<Item> Items);

[Immutable, GenerateInvariantFactory]
public sealed partial record Capacity
{
    [Range(0, 1000000)] public int Total { get; }
    [Range(1, 1000000)] public int Limit { get; }

    [Invariant(nameof(Total), nameof(Limit)), Pure]
    private static bool Fits(int total, int limit) => total <= limit;
}
