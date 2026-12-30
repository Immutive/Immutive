using Immutive.Purity;

var invoice = new Invoice(200, 3);
Console.WriteLine(invoice.Total(new Shipping(true)));
invoice.DraftUnits = 5;
Console.WriteLine(invoice.Total(new Shipping(false)));

sealed class Invoice(int price, int units)
{
    public int Price { get; } = price;
    public int Units { get; } = units;
    public int DraftUnits { get; set; }

    [Pure]
    public int Total(Shipping shipping) => Price * Units + shipping.Pick(Fees.Flat, 0);
}

readonly record struct Shipping(bool Required)
{
    public T Pick<T>(T charge, T none) => Required ? charge : none;
}

static class Fees
{
    public static readonly int Flat = Packing.Cost + 1;
}

static class Packing
{
    public static int Cost { get; } = 7;
}
