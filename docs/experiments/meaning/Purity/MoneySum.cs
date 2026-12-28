// Certificate for changing the grouping of decimal addition. As long as
// every coefficient is nonnegative and no addition loses scale, the total
// fits at the maximum scale. Every prefix (and subgroup) is bounded by that
// total. Negative values, including signed zero, take the original LINQ path.
internal readonly record struct MoneySum(decimal Value, bool Unsafe)
{
    public bool Safe => !Unsafe;
    public static MoneySum Of(decimal value) => new(value, decimal.IsNegative(value));

    public static MoneySum Combine(MoneySum a, MoneySum b)
    {
        if (!a.Safe || !b.Safe) return new(0, true);
        try
        {
            decimal sum = a.Value + b.Value;
            return new(sum, sum.Scale != Math.Max(a.Value.Scale, b.Value.Scale));
        }
        catch (OverflowException) { return new(0, true); }
    }

    // Equal numeric prices with different scales may have different observable totals.
    public static bool Identical(decimal x, decimal y) =>
        x == y && x.Scale == y.Scale && decimal.IsNegative(x) == decimal.IsNegative(y);
}
