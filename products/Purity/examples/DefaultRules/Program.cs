using Model = Immutive.Immutability.ModelContracts;
using Immutive.Purity;

[assembly: PureByDefault]
[assembly: Model.ByDefault]

var draft = new Draft { Quantity = 4 };
var year = Clock.Year();
var saved = new Order(300, draft.Quantity, year);
draft.Quantity = 5;

Console.WriteLine($"Saved total: {saved.Total()} cents");
Console.WriteLine($"Edited quantity: {draft.Quantity}");
Console.WriteLine($"Current year: {saved.IsCurrent(year)}");

[Model.Mutable]
public sealed class Draft
{
    public int Quantity { get; set; }
}

public sealed record Order(int Price, int Quantity, int Year)
{
    public long Total() => (long)Price * Quantity;
    public bool IsCurrent(int year) => Year == year;
}

public static class Clock
{
    [Impure] public static int Year() => DateTime.UtcNow.Year;
}
