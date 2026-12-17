using Immutive.StructuralView;

namespace OrderExample;

// Share each lookup within a single read. A later read may see new prices.
// アプリ側で明細ごとに単価を共有する。別の読み取りに前の価格を持ち越さない。
internal sealed class PricedLine(Line line, Func<Line, decimal> lookup)
{
    private readonly Lazy<decimal> price = new(() => lookup(line));

    internal int Id => line.Id;
    internal int Quantity => line.Quantity;
    internal decimal UnitPrice => price.Value;

    internal static StructureSchema<PricedLine> Define()
    {
        var amounts = StructureSchema.Define<PricedLine>("prices", b =>
        {
            b.Scalar("Quantity", x => x.Quantity);
            b.Scalar("UnitPrice", x => x.UnitPrice);
            b.Scalar("Total", x => x.UnitPrice * x.Quantity,
                contract: new(calculationId: "line-total/v1"));
        });
        return amounts.Extend(b => b.Scalar("Tax", x => x.UnitPrice * x.Quantity * 0.10m,
            contract: new(calculationId: "tax-10-percent/v1")));
    }
}
