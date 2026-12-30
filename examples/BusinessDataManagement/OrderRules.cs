using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

namespace BusinessDataManagement;

internal sealed record Substitute(int Product, int Replacement, int Cost);
internal sealed record SalesPolicy(ImmutableArray<Substitute> Substitutes, int Minimum,
    int ReduceCost = 3, int OmitCost = 10, bool RequireAll = false, long BudgetCheckFromCents = long.MaxValue, int Pack = 1)
{
    internal static SalesPolicy Standard(int minimum = 1, int pack = 1) =>
        new([new Substitute(1, 11, Cost: 1)], minimum, BudgetCheckFromCents: 20_000, Pack: pack);
}

[GenerateInvariantFactory]
internal sealed partial record Quote
{
    public long Total { get; }
    public bool Available { get; }
    [Range(0, 10_000)] public int Missing { get; }
    public bool RequireAll { get; }
    public long BudgetCheckFromCents { get; }
}

[GenerateInvariantFactory]
internal sealed partial class Checkout
{
    public Quote Order { get; }
    public bool Budget { get; }

    [Invariant(nameof(Order), nameof(Budget))]
    private static bool Allowed(Quote q, bool budget) =>
        q.Available && (!q.RequireAll || q.Missing == 0) &&
        (q.Total < q.BudgetCheckFromCents || budget);
}
