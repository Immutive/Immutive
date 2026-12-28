// Unnamed enum values still throw at runtime. Keep CS8509 for missing named cases.
#pragma warning disable CS8524
static string Name(Verdict verdict) => verdict switch
{
    Verdict.Accepted => "Accepted",
    Verdict.InvalidQuantity => "InvalidQuantity",
    Verdict.InsufficientStock => "InsufficientStock",
};
#pragma warning restore CS8524

while (Console.ReadLine() is { } line)
{
    var row = Array.ConvertAll(line.Split(' '), int.Parse);
#if INVARIANTS
    if (!Allocation.TryCreate(row[0], row[1], row[2], out var state, out _))
#else
    if (Allocation.Create(row[0], row[1], row[2]) is not { } state)
#endif
    {
        Console.WriteLine("InvalidState");
        continue;
    }

    foreach (int requested in row.AsSpan(3))
    {
        var result = state.Replace(requested);
        state = result.State;
        Console.WriteLine($"{Name(result.Verdict)} {state.Stock} {state.Others} {state.Current}");
    }
}
