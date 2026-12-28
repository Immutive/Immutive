internal readonly record struct Line(decimal Price, int Quantity, int Memo);
internal readonly record struct Order(Shared<Line> Lines);

[Derive]
internal static partial class Pricing
{
    public static decimal Total(Order order)
        => order.Lines.Sum(x => x.Price * x.Quantity);
}
