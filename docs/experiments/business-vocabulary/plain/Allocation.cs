public enum Verdict { Accepted, InvalidQuantity, InsufficientStock }

public sealed record Allocation
{
    public int Stock { get; }
    public int Others { get; }
    public int Current { get; }

    private Allocation(int stock, int others, int current) =>
        (Stock, Others, Current) = (stock, others, current);

    private static bool ValidQuantity(int current) => current is >= 1 and <= 100;

    public static Allocation? Create(int stock, int others, int current) =>
        stock is >= 0 and <= 100 && others is >= 0 and <= 100 &&
        ValidQuantity(current) && others + current <= stock
            ? new(stock, others, current)
            : null;

    public (Verdict Verdict, Allocation State) Replace(int requested)
    {
        if (Create(Stock, Others, requested) is { } next)
            return (Verdict.Accepted, next);
        return (ValidQuantity(requested) ? Verdict.InsufficientStock : Verdict.InvalidQuantity, this);
    }
}
