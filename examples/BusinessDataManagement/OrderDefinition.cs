using System.Collections.Immutable;
using Immutive.ValueCollections;

namespace BusinessDataManagement;

internal sealed record Substitute(int Product, int Replacement, int Cost);
internal sealed record SalesPolicy(ImmutableArray<Substitute> Substitutes, int Minimum,
    int ReduceCost = 3, int OmitCost = 10, bool RequireAll = false, long BudgetCheckFromCents = long.MaxValue);

internal sealed record Sale(ValueArray<Offer?> Choices, long? Total = null,
    bool StockChecked = false, bool WithinBudget = false, bool Approved = false, bool Saved = false)
{
    internal bool Complete => !Choices.AsSpan().Contains(null);
}

// The order desk's definitions. None of the operations names its successor.
internal static class OrderDefinition
{
    internal static SalesPolicy Standard(int minimum = 1) =>
        new([new Substitute(1, 11, Cost: 1)], minimum, BudgetCheckFromCents: 20_000);

    internal static bool Goal(Sale s, SalesPolicy policy) =>
        s.Saved && (!policy.RequireAll || s.Choices.All(x => x!.Shortfall == 0));

    internal static IEnumerable<Operation<Sale>> Actions(SaleProblem p)
    {
        yield return new("save", 0, StepKind.Commit,
            s => s.Approved, s => s with { Saved = true });

        yield return new("confirm", 0, StepKind.Review,
            s => s.StockChecked && s.Total.HasValue && !s.Approved &&
                 (s.Total < p.Policy.BudgetCheckFromCents || s.WithinBudget),
            s => s with { Approved = true });

        yield return new("budget", 0, StepKind.Question,
            s => s.Total >= p.Policy.BudgetCheckFromCents && !s.WithinBudget,
            s => s with { WithinBudget = true });

        foreach (var offer in p.Offers)
            yield return new(offer.Id, offer.Cost, StepKind.Question,
                s => s.Choices[offer.Slot] is null,
                s => s with { Choices = s.Choices.SetItem(offer.Slot, offer) });

        yield return new("stock", 0, StepKind.Automatic,
            s => s.Complete && !s.StockChecked && p.CanBook(s),
            s => s with { StockChecked = true });

        yield return new("price", 0, StepKind.Automatic,
            s => s.Complete && s.Total is null,
            s => s with { Total = p.Price(s) });
    }
}
