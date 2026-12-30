// #492 control only. The interactive application builds without this file.
using Immutive.ValueCollections;

namespace BusinessDataManagement;

internal sealed record Sale(ValueArray<Offer?> Choices, long? Total = null,
    bool StockChecked = false, bool WithinBudget = false, bool Approved = false, bool Saved = false) : ISelection<Offer>
{
    internal bool Complete => !Choices.AsSpan().Contains(null);
}

// The order desk's definitions. None of the operations names its successor.
internal static class OrderDefinition
{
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

internal sealed partial class SaleProblem
{
    internal Sale Initial => new(new ValueArray<Offer?>(new Offer?[SlotCount]));

    internal static bool Valid(Sale s) =>
        (!s.Saved || s.Approved) && (!s.WithinBudget || s.Total.HasValue) && (!s.Approved || (s.StockChecked && s.Total.HasValue)) &&
        (!(s.StockChecked || s.Total.HasValue) || s.Complete);

    internal Route<Sale> Find(Sale start, IReadOnlySet<string> denied, int limit = 512)
    {
        var cheapest = Enumerable.Repeat(long.MaxValue, start.Choices.Count).ToArray();
        foreach (var (id, offer) in byId)
            if (!denied.Contains(id)) cheapest[offer.Slot] = Math.Min(cheapest[offer.Slot], offer.Cost);
        // Even ignoring competition for stock, each unresolved line must use
        // one offer. This is a lower bound, never an assumption of consent.
        long Remaining(Sale s)
        {
            long total = 0;
            for (int i = 0; i < cheapest.Length; i++)
                if (s.Choices[i] == null) total += cheapest[i];
            return total;
        }
        for (int i = 0; i < cheapest.Length; i++)
            if (start.Choices[i] == null && cheapest[i] == long.MaxValue)
                return new(SearchStatus.Unreachable, [], 0, 0);
        return Planner.Find(start, s => OrderDefinition.Goal(s, Policy),
            OrderDefinition.Actions(this).Where(op => !denied.Contains(op.Id)), Valid, limit, Remaining);
    }
}
