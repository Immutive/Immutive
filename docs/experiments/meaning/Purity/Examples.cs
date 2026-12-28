// Ordinary static helpers and a computed property. Neither needs a dependency list.
internal readonly record struct Trade(long Price, int Units, int Divisor, int Note)
{
    public long Amount => checked(Price * Units);
}

internal readonly record struct Ledger(Shared<Trade> Entries);
internal static class Costs
{
    [Pure]
    public static long Net(Trade t) => t.Amount / t.Divisor;

    [Pure]
    public static long Wide(int price, int count) => checked((long)price * count);
}

[Derive]
internal static partial class Balance
{
    public static long Total(Ledger book) => book.Entries.Sum(x => Costs.Net(x));
}

internal readonly record struct Offer(bool Active, decimal Price, int Quantity);
internal readonly record struct Basket(Shared<Offer> Lines);

[Derive]
internal static partial class Offers
{
    public static decimal Total(Basket order) =>
        order.Lines.Sum(x => x.Active ? x.Price * x.Quantity : 0m);
}
