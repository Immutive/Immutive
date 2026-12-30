namespace BusinessDataManagement;

// One slot for each shortage. A null entry means the customer has not agreed
// on a disposition. An omission is a real, distinct decision.
internal sealed record Offer(int Slot, int Sku, int Requested, int Keep, int Substitute, int Cost)
{
    internal int Extra => Substitute == 0 ? 0 : Requested - Keep;
    internal int Shortfall => Requested - Keep - Extra;
    internal string Id => Substitute != 0 ? $"substitute:{Sku}:{Substitute}" :
        Keep == 0 ? $"omit:{Sku}" : $"reduce:{Sku}";
}

internal sealed partial class SaleProblem
{
    private readonly Catalog catalog;
    private readonly Book book;
    private readonly string customer;
    private readonly Dictionary<int, int> requested;
    private readonly Dictionary<int, int> fixedLines = [];
    internal SalesPolicy Policy { get; }
    internal long Version { get; }
    internal int SlotCount { get; }
    internal IReadOnlyList<Offer> Offers { get; }
    private readonly Dictionary<string, Offer> byId;
    internal Offer Lookup(string id) => byId[id];

    internal SaleProblem(Catalog catalog, Book book, long version, Draft draft, SalesPolicy policy)
    {
        this.catalog = catalog;
        this.book = book;
        Version = version;
        Policy = policy;
        customer = draft.Customer;
        if (!Book.ValidCustomer(customer) || draft.Lines.IsDefaultOrEmpty || draft.Lines.Length > Book.Limit ||
            draft.Lines.Any(l => l is null || l.Id <= 0 || catalog.Get(l.Product) == null ||
                Book.LineTotals.OutsideRange(l.Quantity)) ||
            draft.Lines.DistinctBy(l => l.Id).Count() != draft.Lines.Length)
            throw new ArgumentException("Invalid request.", nameof(draft));
        if (policy.Minimum is < 1 or > 100 || policy.Pack is < 1 or > 100 || policy.BudgetCheckFromCents < 0 ||
            policy.Substitutes.Any(x => x.Product == x.Replacement ||
                catalog.Get(x.Product) == null || catalog.Get(x.Replacement) == null || x.Cost < 0) ||
            policy.Substitutes.DistinctBy(x => (x.Product, x.Replacement)).Count() != policy.Substitutes.Length ||
            policy.ReduceCost < 0 || policy.OmitCost < 0)
            throw new ArgumentException("Invalid policy.", nameof(policy));

        requested = draft.Lines.GroupBy(l => l.Product).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        var offers = new List<Offer>();
        int slot = 0;
        foreach (var (sku, wanted) in requested)
        {
            // Use the generated factories as membership tests over a bounded
            // domain. Do not ask for concessions on a line we can fill.
            var best = QuantitiesFor(sku, wanted).First();
            if (best?.Quantity == wanted)
            {
                fixedLines.Add(sku, wanted);
                continue;
            }

            int keep = best?.Quantity ?? 0;
            foreach (var sub in policy.Substitutes.Where(x => x.Product == sku))
            {
                // A substitution covers exactly the gap. Do not reuse a scarce
                // requested item as a replacement. Shared stock is checked in CanBook.
                int target = sub.Replacement;
                if (Allocate(target, requested.GetValueOrDefault(target) + wanted - keep, out _))
                    offers.Add(new(slot, sku, wanted, keep, target, sub.Cost));
            }

            var terms = Evidence.Best(QuantitiesFor(sku, keep), [policy.ReduceCost, policy.OmitCost],
                (a, mask) => OrderOffer.TryCreate(wanted, a, (mask & 1) != 0, (mask & 2) != 0,
                    requested.Count > 1, policy.Minimum, policy.Pack, out _, out _));
            foreach (var (a, cost) in terms)
                offers.Add(new(slot, sku, wanted, a?.Quantity ?? 0, 0, cost));
            slot++;
        }
        SlotCount = slot;
        Offers = offers.AsReadOnly();
        byId = offers.ToDictionary(x => x.Id);
    }

    internal Completion<Offer, Quote> Derive() => new(SlotCount,
        Offers.Select(x => new Option<Offer>(x.Slot, x.Id, x.Cost, x)),
        s => Quote.Create(Price(s), CanBook(s), s.Choices.Sum(x => x!.Shortfall),
            Policy.RequireAll, Policy.BudgetCheckFromCents),
        "budget", (q, budget) => Checkout.TryCreate(q, budget, out _, out _));

    private IEnumerable<Allocation?> QuantitiesFor(int sku, int requested)
    {
        for (int n = Math.Min(requested, 100); n > 0; n--)
            if (Allocate(sku, n, out var allocation)) yield return allocation;
        yield return null;
    }

    private bool Allocate(int sku, int units, out Allocation? allocation) =>
        Allocation.TryCreate(catalog.Get(sku)!.OnHand, book.Reserved.GetValueOrDefault(sku),
            units, out allocation, out _);

    // This table only contains quantities, not the customer's decisions.
    internal Dictionary<int, int> Quantities(ISelection<Offer> state)
    {
        var totals = new Dictionary<int, int>(fixedLines);
        foreach (var x in state.Choices)
        {
            if (x == null) continue;
            if (x.Keep > 0) totals.Add(x.Sku, x.Keep);
            if (x.Extra > 0) totals[x.Substitute] = totals.GetValueOrDefault(x.Substitute) + x.Extra;
        }
        return totals;
    }

    internal long Price(ISelection<Offer> s) => Quantities(s).Sum(x => (long)catalog.Get(x.Key)!.Price * x.Value);

    internal Draft DraftFor(ISelection<Offer> s) => new(customer, [.. Quantities(s).OrderBy(x => x.Key)
        .Select((x, i) => new Line(i + 1, x.Key, x.Value))]);

    // Reuse the application's authoritative stock, line-count and nonempty
    // order rules. This only constructs a private immutable snapshot.
    internal bool CanBook(ISelection<Offer> s) => !s.Choices.AsSpan().Contains(null) && Version < long.MaxValue &&
        book.Add(catalog, Version + 1, DraftFor(s), out _) == null;

    internal PlannedLine[] Lines(ISelection<Offer>? preview, Book stock)
    {
        var quantities = preview == null ? [] : Quantities(preview);
        return [.. requested.Keys.Union(quantities.Keys).Order().Select(sku =>
        {
            var p = catalog.Get(sku)!;
            return new PlannedLine(sku, p.Name, requested.GetValueOrDefault(sku), quantities.GetValueOrDefault(sku),
                stock.Available(p), p.Price);
        })];
    }
}
