using Immutive.StructuralView;

namespace Competitors.Views;

internal sealed record InvoiceLine(int Id, int Quantity, int UnitPrice);
internal sealed record Invoice(InvoiceLine[] Lines);

internal static class ViewCases
{
    internal const string Baseline = "StructuralView";
    internal static readonly StructureSchema<InvoiceLine> Amount = StructureSchema.Define<InvoiceLine>(
        "line", b => b.Scalar("Total", x => x.Quantity * x.UnitPrice));
    internal static readonly StructureSchema<Invoice> Amounts = StructureSchema.Define<Invoice>(
        "invoice", b => b.Repeat(nameof(Invoice.Lines), x => x.Lines, x => x.Id, Amount));

    public static void Run()
    {
        // 数量も単価も変わる。積にだけ着目する。
        var left = new InvoiceLine(7, 2, 20);
        var same = new InvoiceLine(7, 4, 10);
        var changed = new InvoiceLine(7, 2, 21);
        foreach (var (method, read, pair) in SingleLine.Cases())
        {
            if (read(left) != 40 || read(changed) != 42 ||
                pair(left, same) is not null || pair(same, left) is not null ||
                pair(left, changed) != (40, 42) || pair(changed, left) != (42, 40))
                throw new InvalidOperationException($"{method} の金額が一致しません。");

            Bench.Measure("read", 1, "none", method, () => read(left));
            Bench.Measure("pair", 1, "none", method, () => pair(left, same));
            Bench.Measure("pair", 1, "last", method, () => pair(left, changed));
        }

        var methods = KeyedAmounts.Cases().ToArray();
        foreach (int size in new[] { 128, 1024 })
        foreach (var (scenario, count) in new[] { ("none", 0), ("last", 1), ("all", size) })
        {
            var before = new Invoice([.. Enumerable.Range(0, size).Select(i => new InvoiceLine(10001 + i * 3, 2, 20 + i))]);
            var after = new Invoice([.. before.Lines.Select((x, i) =>
                new InvoiceLine(x.Id, 1, 40 + i * 2 + (i >= size - count ? 1 : 0)))]);
            var reversed = new Invoice([.. after.Lines.Reverse()]);
            var expected = Enumerable.Range(size - count, count)
                .Select(i => (Id: 10001 + i * 3, Before: 40 + i * 2, After: 41 + i * 2)).ToArray();

            foreach (var (method, compare) in methods)
            {
                // 計測は同じ並び。順序を変えた場合も添字ではなく ID で対応させる。
                if (!compare(before, after).Order().SequenceEqual(expected) ||
                    !compare(before, reversed).Order().SequenceEqual(expected) ||
                    !compare(after, before).Order().SequenceEqual(expected.Select(x => (x.Id, x.After, x.Before))))
                    throw new InvalidOperationException($"{method} が返す ID と金額の不一致 {size} / {scenario}");

                Bench.Measure("keyed", size, scenario, method, () => compare(before, after));
            }
        }

        FourAmounts.Run();
        ViewChecks.Run();
    }
}
