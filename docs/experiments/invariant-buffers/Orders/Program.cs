using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using Immutive.Invariants;
using static Immutive.Invariants.InvariantQuery;

static Order? Change(int quantity) => Order.TryCreate(quantity, 40, 395, 15_548, 3, out var order, out _) ? order : null;
static InvariantQueryResult<int, Order> Repair(int limit) =>
    Scan(Integers(1, 100, nearestTo: 41), Change, limit, maxMatches: 1);
static InvariantQueryResult<int, Order> All() => Scan(Integers(1, 100), Change, 100);

foreach (int limit in new[] { 3, 4 })
{
    var result = Repair(limit);
    Console.WriteLine($"checks={result.CheckedCount} complete={result.IsComplete} " +
        (result.IsFeasible switch { true => $"offer={result.Matches[0].Model.Quantity}", false => "none", null => "unknown" }));
}
var choices = All();
if (Repair(3).IsFeasible != null || Repair(4).Matches.Single().Input != 39 ||
    !choices.IsComplete || choices.CheckedCount != 100 ||
    !choices.Matches.Select(m => m.Input).SequenceEqual(Enumerable.Range(1, 13).Select(i => 3 * i)))
    throw new Exception("Unexpected order choices");
Console.WriteLine(string.Join(", ", choices.Matches.Select(m => m.Model.Quantity)));
if (!args.Contains("--measure")) return;

static int Create(int q) => Order.TryCreate(q, 40, 395, 15_548, 3, out var value, out var failures)
    ? value.Quantity : -failures.Count;
Sample("valid", 100000, () => Create(39), 39);
Sample("one", 100000, () => Create(5), -1);
Sample("two", 100000, () => Create(42), -2);
Sample("three", 100000, () => Create(41), -3);
Sample("four", 100000, () => Create(101), -4);
Sample("no-accepted", 20000, () => Repair(3).CheckedCount, 3);
Sample("first", 20000, () => Repair(4).Matches[0].Input, 39);
Sample("all", 2000, () => All().Matches.Count, 13);
var fixedOrder = Change(39)!;
var inputs = new[] { 1, 2, 3, 4 };
Order? Accept(int _) => fixedOrder;
Sample("empty", 50000, () => Scan<int, Order>(inputs, _ => null, 4).Matches.Count, 0);
Sample("single", 50000, () => Scan(inputs, Accept, 4, 1).Matches.Count, 1);
Sample("multiple", 50000, () => Scan(inputs, Accept, 4).Matches.Count, 4);

static void Sample(string name, int n, Func<int> run, int expected)
{
    double[] times = new double[9];
    long[] bytes = new long[9];
    for (int j = -1; j < times.Length; j++)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < n; i++) if (run() != expected) throw new Exception(name);
        double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
        long size = (GC.GetAllocatedBytesForCurrentThread() - before) / n;
        if (j < 0) continue;
        bytes[j] = size;
        times[j] = ns;
    }
    Array.Sort(times);
    Array.Sort(bytes);
    Console.WriteLine(FormattableString.Invariant($"case {name} {expected} {n} {times[4]:F2} {times[0]:F2} {times[^1]:F2} {bytes[4]}"));
}

[GenerateInvariantFactory]
public sealed partial record Order
{
    [Range(1, 100)] public int Quantity { get; }
    public int Stock { get; }
    public int Price { get; }
    public int Available { get; }
    public int Pack { get; }
    [Invariant(nameof(Quantity), nameof(Stock))]
    private static bool InStock(int quantity, int stock) => quantity <= stock;
    [Invariant(nameof(Quantity), nameof(Price), nameof(Available))]
    private static bool WithinBudget(int quantity, int price, int available) => (long)quantity * price <= available;
    [Invariant(nameof(Quantity), nameof(Pack))]
    private static bool WholePacks(int quantity, int pack) => pack > 0 && quantity % pack == 0;
}
