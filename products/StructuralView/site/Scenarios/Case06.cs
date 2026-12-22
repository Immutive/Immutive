// Input: Price increase | 値上げ額
// Try: Increase both prices by the same amount. One change identifies the whole price, the other its Amount field. | 二つの価格を同じ額だけ上げます。変更箇所が価格全体と Amount 項目に分かれます。
using Immutive.StructuralView;

namespace Scenarios.Case06;

[StructureSchemaScalar]
internal sealed record Price(int Amount);

[GenerateStructureSchema("quote")]
internal sealed record Quote(Price Retail, [property: StructureSchemaStructure] Price Wholesale);

public static class Example
{
    public static string Run(int input)
    {
        var before = new Quote(new(100), new(80));
        var after = new Quote(new(100 + input), new(80 + input));
        var changes = Quote.StructureSchema.Compare(before, after).Changes.ToArray();

        // Only Wholesale expands the Price record into its members.
        // Price の内訳を展開するのは Wholesale だけ。
        var retail = changes.Single(c => c.Path[0].MemberId == nameof(Quote.Retail));
        var wholesale = changes.Single(c => c.Path[0].MemberId == nameof(Quote.Wholesale));
        if (retail.Path.Count != 1 || retail.After?.Value is not Price price ||
            wholesale.Path.LastSegment?.MemberId != nameof(Price.Amount) || wholesale.After?.Value is not int amount)
            throw new InvalidOperationException("Unexpected price structure.");
        return $"{retail.Path} = Price({price.Amount})   {wholesale.Path} = {amount}";
    }
}
