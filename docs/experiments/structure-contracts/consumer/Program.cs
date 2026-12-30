using System.Diagnostics;
using System.Globalization;
using Immutive.StructuralView;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
foreach (var size in new[] { 1, 32 })
foreach (var existing in new[] { false, true })
{
    var schema = StructureSchema.Define<Order>("orders", b =>
    {
        b.Scalar("code", x => x.Code, contract: existing ? new(meaningId: "product") : null);
        for (int i = 1; i < size; i++)
            b.Scalar($"amount/{i}", x => x.Amount, contract: new(unitId: "JPY"));
    });
    var field = schema.GetField<string>("code");
    var comparer = StringComparer.OrdinalIgnoreCase;
    var check = schema.WithComparer(field, comparer, "fold");
    if (check.GetField<string>("code").Info.Contract != new StructureFieldContract(
            comparisonId: "fold", meaningId: existing ? "product" : null) ||
        check.Select(field).Compare(new("A", 1), new("a", 1)).HasChanges ||
        !schema.Select(field).Compare(new("A", 1), new("a", 1)).HasChanges)
        throw new InvalidOperationException();

    int count = size == 1 ? 12_000 : 800;
    for (int i = 0; i < count / 4; i++)
        GC.KeepAlive(schema.WithComparer(field, comparer, "fold"));
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();

    long before = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    for (int i = 0; i < count; i++)
        GC.KeepAlive(schema.WithComparer(field, comparer, "fold"));
    var elapsed = Stopwatch.GetElapsedTime(start);
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Console.WriteLine($"{size},{(existing ? "existing" : "new")},{count},{bytes / (double)count:F2},{elapsed.TotalNanoseconds / count:F2}");
}

sealed record Order(string Code, decimal Amount);
