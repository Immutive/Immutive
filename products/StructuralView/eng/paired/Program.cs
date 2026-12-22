using System.Diagnostics;
using System.Globalization;
using Immutive.StructuralView;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const int FirstId = 50000;
var generated = Order.StructureSchema;
var reflected = StructureSchema.From<Order>("orders");
var methods = new List<Probe>
{
    Probe.For("Generated", generated),
    Probe.For("Reflection", reflected),
    Probe.For("Selected", generated.Select(Order.StructureFields.Lines.All().Price))
};
#if EXTERNAL
methods.AddRange(External.Create());
#endif

// ID は添字とも値とも重ならない。入力の並びと値から期待値を直接作る。
foreach (int n in args is ["--quick"] ? new[] { 32 } : new[] { 128, 1024, 4096 })
{
    var left = new Order(Enumerable.Range(0, n).Select(i => new Line(FirstId + i, i + 1)).ToArray());
    foreach (var pattern in new[] { "none", "first", "last", "sparse", "all" })
    {
        bool Update(int i) => pattern switch
        {
            "first" => i == 0, "last" => i == n - 1, "sparse" => i % 17 == 0, "all" => true, _ => false
        };
        var right = new Order(Enumerable.Range(0, n)
            .Select(i => new Line(FirstId + i, Update(i) ? -i - 1 : i + 1)).ToArray());
        var expected = Enumerable.Range(0, n).Where(Update)
            .Select(i => new Fact(FirstId + i, i + 1, -i - 1)).ToArray();
        foreach (var method in methods)
        {
            var id = $"{n}\t{pattern}\t{method.Name}";
            if (method.Optional && n > method.MaxSize)
            {
                Console.WriteLine($"# budget\t{id}");
                continue;
            }
            try
            {
                if (!method.Facts(left, right).OrderBy(x => x.Id).SequenceEqual(expected) ||
                    method.Count(left, right) != expected.Length || method.Any(left, right) != (expected.Length != 0))
                    throw new InvalidOperationException("key/member/value mismatch");
                Measure(id, "count", () => method.Count(left, right));
                Measure(id, "first", () => method.Any(left, right) ? 1 : 0);
            }
            catch (Exception error) when (method.Optional && error is not OutOfMemoryException)
            {
                // 出力の意味が異なる場合は比率の対象から外し、原因を残す。
                Console.WriteLine($"# incomparable\t{id}\t{error.GetType().Name}");
            }
        }
    }
}

var original = new Order([new(7, 10), new(8, 20)]);
foreach (var (name, right) in new (string, Order)[] {
    ("reorder", new([new(8, 20), new(7, 10)])), ("substitute", new([new(7, 20), new(9, 10)])),
    ("empty", new([])) })
    foreach (var probe in methods)
    {
        try
        {
            int count = probe.Count(original, right);
            if (!probe.Optional && count != (name == "reorder" ? 1 : name == "empty" ? 2 : 3))
                throw new InvalidOperationException($"{probe.Name}/{name}: {count}");
            Console.WriteLine($"# probe\t{probe.Name}\t{name}\t{count}");
        }
        catch (Exception error) when (probe.Optional && error is not OutOfMemoryException)
        {
            Console.WriteLine($"# probe\t{probe.Name}\t{name}\t{error.GetType().Name}");
        }
    }

static void Measure(string id, string operation, Func<int> action)
{
    int expected = action();
    var times = new double[5];
    var allocations = new long[5];
    for (int i = -2; i < times.Length; i++)
    {
        long start = Stopwatch.GetTimestamp();
        long before = GC.GetAllocatedBytesForCurrentThread();
        if (action() != expected) throw new InvalidOperationException("unstable result");
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        double time = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        if (i >= 0) { times[i] = time; allocations[i] = bytes; }
    }
    Array.Sort(times);
    Array.Sort(allocations);
    Console.WriteLine($"{id}\t{operation}\t{expected}\t{times[2]:F3}\t{allocations[2]}");
}

[GenerateStructureSchema("orders")]
public sealed record Order(Line[] Lines);
public sealed record Line(
#if EXTERNAL
    [property: SmartObjectDiffKit.DiffKey, Aqua.GraphCompare.ObjectKey]
#endif
    [property: StructureSchemaKey] int Id, int Price);
internal readonly record struct Fact(int Id, int Old, int New);
internal sealed record Probe(string Name, Func<Order, Order, int> Count, Func<Order, Order, bool> Any,
    Func<Order, Order, IEnumerable<Fact>> Facts, bool Optional = false, int MaxSize = int.MaxValue)
{
    internal static Probe For(string name, StructureSchema<Order> schema) =>
        new(name, (l, r) => schema.Compare(l, r).Changes.Count(), (l, r) => schema.Compare(l, r).HasChanges,
            (l, r) => schema.Compare(l, r).Changes.Select(c =>
                c.Kind == StructureChangeKind.Modified && c.Path.Count == 3 && c.Path[2].MemberId == nameof(Line.Price) &&
                c.Path[1].Key is int id && c.Before?.Value is int old && c.After?.Value is int value
                    ? new Fact(id, old, value) : throw new InvalidOperationException("Unexpected order change")));
}
