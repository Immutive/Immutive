using Immutive.Invariants;

int[] bounds = [-1, 0, 1, 10, 20, 30, 40, int.MaxValue];
foreach (var x in bounds)
foreach (var y in bounds)
{
    bool expected = x >= 0 && x < y;
    var failure = DeliveryWindow.Validate(x, y);
    if (expected != (failure == null)) throw new Exception("Validate");
    if (DeliveryWindow.TryCreate(x, y, out var value) != expected ||
        (expected ? value?.Start != x || value.End != y : value != null))
        throw new Exception("TryCreate");
    try
    {
        var created = DeliveryWindow.Create(x, y);
        if (!expected || created.Start != x || created.End != y) throw new Exception("Create");
    }
    catch (InvariantException ex) when (!expected && ex.Violation.Code == failure?.Code) { }
}
if (DeliveryWindow.Validate(20, 10) is not { Code: "InvalidRange", Members: ["Start", "End"] })
    throw new Exception("Targets");
Console.WriteLine("64 cases, Create / TryCreate / Validate passed");

int[] points = [-1, 0, 1, 999, 1000, 1001];
foreach (var x in points)
foreach (var y in points)
    if (MeasurementRange.TryCreate(x, y, out _) != (0 <= x && x <= y && y <= 1000))
        throw new Exception("Range");
Console.WriteLine("36 inclusive Range cases passed");

[GenerateInvariantFactory]
public sealed partial class MeasurementRange
{
    [System.ComponentModel.DataAnnotations.Range(0, 1000)]
    public int Lower { get; }
    [System.ComponentModel.DataAnnotations.Range(0, 1000)]
    public int Upper { get; }
    [Invariant(nameof(Lower), nameof(Upper))]
    private static bool Ordered(int x, int y) => x <= y;
}
