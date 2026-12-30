using System.ComponentModel.DataAnnotations;
using Immutive.Immutability;
using Immutive.Invariants;

if (args.Length != 0 && (args.Length != 3 || !args.All(a => int.TryParse(a, out _))))
{
    Console.Error.WriteLine("dotnet run --project Demo -- <quantity> <stock> <limit>");
    return 2;
}

Environment.SetEnvironmentVariable("RECHECK", "exact");
int[] next = args.Length == 0 ? [5, 10, 4] : args.Select(int.Parse).ToArray();
Console.WriteLine("0=quantity  1=stock  2=limit  3=quantity<=stock  4=quantity<=limit");
Console.WriteLine("audit step rule requested skipped failed in_session blocked");
Check("first", 5, 10, 20);
Check("next", next[0], next[1], next[2]);
Check("repeat", next[0], next[1], next[2]);
return 0;

static void Check(string step, int quantity, int stock, int limit)
{
    bool ok = Request.TryCreate(quantity, stock, limit, out var request, out var errors);
    Console.WriteLine($"{step} ({quantity}, {stock}, {limit}) accepted={ok}");
    if (request == null)
        foreach (var e in errors) Console.WriteLine($"  {e.Code} ({string.Join(", ", e.Members)})");
    Window.Audit.Flush(step); // The probe only reads the counters.
}

[Immutable, GenerateInvariantFactory]
public sealed partial record Request
{
    [Range(1, 100)] public int Quantity { get; }
    [Range(1, 100)] public int Stock { get; }
    [Range(1, 100)] public int Limit { get; }
    [Invariant(nameof(Quantity), nameof(Stock))]
    private static bool Enough(int quantity, int stock) => quantity <= stock;
    [Invariant(nameof(Quantity), nameof(Limit))]
    private static bool Within(int quantity, int limit) => quantity <= limit;
}
