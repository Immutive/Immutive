using Riok.Mapperly.Abstractions;

namespace Competitors.Views;

internal sealed class Amount
{
    public int Total { get; set; }
}

internal sealed record LineTotal(int Id, int Total);
internal sealed record InvoiceTotals(LineTotal[] Lines);
internal sealed record Summary
{
    public int Cases { get; set; }
    public int Excess { get; set; }
    public int PriceBand { get; set; }
    public int Total { get; set; }
}

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
internal static partial class LineMapper
{
    [MapPropertyFromSource(nameof(Amount.Total), Use = nameof(Total))]
    public static partial Amount Project(InvoiceLine line);

    [MapPropertyFromSource(nameof(LineTotal.Total), Use = nameof(Total))]
    private static partial LineTotal WithId(InvoiceLine line);

    public static partial InvoiceTotals Project(Invoice invoice);

    [MapPropertyFromSource(nameof(Summary.Cases), Use = nameof(Cases))]
    [MapPropertyFromSource(nameof(Summary.Excess), Use = nameof(Excess))]
    [MapPropertyFromSource(nameof(Summary.PriceBand), Use = nameof(PriceBand))]
    [MapPropertyFromSource(nameof(Summary.Total), Use = nameof(Total))]
    public static partial Summary Summarize(InvoiceLine line);

    [UserMapping(Default = false)] private static int Cases(InvoiceLine x) => x.Quantity / 12;
    [UserMapping(Default = false)] private static int Excess(InvoiceLine x) => Math.Max(0, Total(x) - 100);
    [UserMapping(Default = false)] private static int PriceBand(InvoiceLine x) => x.UnitPrice / 10;
    [UserMapping(Default = false)] private static int Total(InvoiceLine x) => x.Quantity * x.UnitPrice;
}
