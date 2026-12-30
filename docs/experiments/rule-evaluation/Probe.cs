using Immutive.Invariants;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;

// The edited value is the sum of the current rows. OnHand, Reserved, Minimum
// and Capacity are fixed here. Validation of individual rows stays in the app.
#if RULES
var quantity = Allocation.Rules.Where(r => r.Members.Contains(nameof(Allocation.Quantity))).ToArray();
var slots = Budget.Rules.Where(r => r.Members.Contains(nameof(Budget.Allocated))).ToArray();
Console.WriteLine("Quantity: " + string.Join(", ", quantity.Select(r => r.Code)));
Console.WriteLine("Allocated: " + string.Join(", ", slots.Select(r => r.Code)));
int Check(int n)
{
    int count = 0;
    foreach (var rule in quantity)
        if (rule.IsSatisfied(new(40, 0, n)) == false) count++;
    foreach (var rule in slots)
        if (rule.IsSatisfied(new(1, 32, n)) == false) count++;
    return count;
}
int Full(int n)
{
    var sale = new Allocation.Input(40, 0, n).Evaluate();
    var pool = new Budget.Input(1, 32, n).Evaluate();
    return sale.Violations.Count + pool.Violations.Count;
}
#else
int Full(int n)
{
    Allocation.TryCreate(40, 0, n, out _, out var sale);
    Budget.TryCreate(1, 32, n, out _, out var pool);
    return sale.Count + pool.Count;
}
#endif
int Hand(int n) => (n is < 1 or > 100 ? 1 : 0) + (n > 40 ? 1 : 0)
                 + (n is < 1 or > 64 ? 1 : 0) + (n > 32 ? 1 : 0);
int stale = 0;
for (int n = 0; n <= 101; n++)
{
    if (Full(n) != Hand(n)) stale++;
#if RULES
    if (Full(n) != Check(n)) throw new Exception("Result mismatch");
#endif
}
Console.WriteLine($"Manual discrepancies: {stale}");
if (stale != (args[0] == "extra" ? 81 : 0)) throw new Exception("Unexpected discrepancies");
Measure("hand", Hand);
Measure("full", Full);
#if RULES
Measure("selected", Check);
#endif

static void Measure(string name, Func<int, int> check)
{
    int sum = 0;
    for (int i = 0; i < 20000; i++) sum += check(i % 102);
    const int count = 102000;
    var start = Stopwatch.GetTimestamp();
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < count; i++) sum += check(i % 102);
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    var time = Stopwatch.GetElapsedTime(start);
    Console.WriteLine($"{name} {sum} {bytes / (double)count:F1} B/pair {time.TotalNanoseconds / count:F1} ns/pair");
}
