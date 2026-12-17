// Input: Discount on a price of 100 | 価格 100 からの値引き額
// Try: Read the original price and audit the discount twice. Each snapshot is read once. | 元の価格を読んでから値引きを 2 回監査します。各時点の価格は 1 回だけ取得します。
using Immutive.StructuralView;

namespace Scenarios.Case05;

internal sealed record Offer(int Price);

public static class Example
{
    public static string Run(int input)
    {
        int reads = 0;
        var offers = StructureSchema.Define<Offer>("offers", b =>
            b.Scalar(nameof(Offer.Price), offer =>
            {
                // The counter only observes reads. It never affects the price.
                // 回数は観測用で、価格には影響しない。
                reads++;
                return offer.Price;
            }));
        var original = offers.Read(new Offer(100));
        var price = original.Values.Single().Value;
        var revised = offers.Read(new Offer(100 - input));
        var audit = offers.CompareTrees(original, revised);
        var change = audit.Changes.Single();
        var repeated = offers.CompareTrees(original, revised).Changes.Single();
        if (reads != 2 || !Equals(change.After?.Value, repeated.After?.Value))
            throw new InvalidOperationException("The second audit should reuse the original reads.");

        // A comparison side may depend on its counterpart. Keep the original Read results.
        // 比較の片側は相手に依存し得るので、元の Read の結果を残す。
        try { offers.CompareTrees(audit.Before, revised); }
        catch (ArgumentException)
        {
            return $"Price = {price} → {change.After!.Value}   Audits = 2   Reads = {reads}";
        }
        throw new InvalidOperationException("A comparison side cannot replace the original tree.");
    }
}
