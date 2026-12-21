using Immutive.StructuralView;
using OrderExample;

namespace Playground.Core;

public sealed record LookupExample(int Lookups, int Quantity, decimal? UnitPrice, decimal? Total, decimal? Tax)
{
    // Run the same price example as ViewComposition, using a line from the edited order.
    // 編集した注文の明細で ViewComposition と同じ単価取得の例を実行する。
    public static LookupExample Read(Line input, bool withAmounts)
    {
        int lookups = 0;
        decimal Lookup(Line line)
        {
            lookups++;
            return line.UnitPrice;
        }

        var prices = PricedLine.Define().MapSource<Line>(line => new PricedLine(line, Lookup));
        var selected = withAmounts ? prices : prices.Select(prices.GetField<int>("Quantity"));
        var result = selected.Read(input);
        var values = result.Values.ToDictionary(v => v.Path[0].MemberId!, v => v.Value);
        _ = result.ForDisplay(new());
        return new(lookups, (int)values["Quantity"]!, (decimal?)values.GetValueOrDefault("UnitPrice"),
            (decimal?)values.GetValueOrDefault("Total"), (decimal?)values.GetValueOrDefault("Tax"));
    }
}
