using System.Collections;
using System.Globalization;
using Immutive.StructuralView;
using OrderExample;

internal static partial class DisplayTree
{
    private static void CheckRepeatedOutput()
    {
        var line = StructureSchema.Define<Line>("line", b => b.Scalar(nameof(Line.UnitPrice), x => x.UnitPrice));
        var manual = StructureSchema.Define<Order>("orders", b => b.Repeat(nameof(Order.Lines), o => o.Lines, l => l.Id, line));
        foreach (var source in new[] { Order.StructureSchema, manual, StructureSchema.From<Order>("orders") })
        {
            var lines = source.GetRepeat<Line>(nameof(Order.Lines));
            var price = lines.Element.GetField<decimal>(nameof(Line.UnitPrice));
            foreach (var schema in new[]
            {
                source, source.Select(lines.All().Get(price)), source.Select(lines.ByKey(2).Get(price)),
                source.Select(lines.Where(price, x => x == 20m).Get(price))
            })
            {
                var before = new TrackedList([new(1, 10, 1), new(2, 20, 1)]);
                var after = new TrackedList([new(1, 10, 1), new(2, 25, 1)]);
                var comparison = schema.Compare(new(new(0), before), new(new(0), after));
                Check(before.Reads == 0 && after.Reads == 0);
                var changes = comparison.ForDisplay(Style).Changes.Select(c => c.Change).ToArray();
                Check(changes.Length > 0 && comparison.Changes.SequenceEqual(changes));
                Check(before.Reads == 2 && after.Reads == 2);
                foreach (bool only in new[] { true, false })
                {
                    var display = comparison.ForDisplay(Style with { DifferencesOnly = only });
                    Check(display.Changes.Select(c => c.Change).SequenceEqual(changes));
                    Check(display.RenderMarkdown().Length > 0 && display.RenderHtml().Length > 0);
                }
                Check(comparison.RenderMarkdown().Length > 0 && comparison.RenderHtml().Length > 0);
                Check(before.Reads == 2 && after.Reads == 2);
            }
        }
    }

    private sealed class TrackedList(Line[] lines) : IReadOnlyList<Line>
    {
        internal int Reads { get; private set; }
        public int Count => lines.Length;
        public Line this[int index] { get { Reads++; return lines[index]; } }
        public IEnumerator<Line> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static void CheckTranslations()
    {
        var parcel = new Parcel { Id = 7, Charge = 400m, Total = 500m, Options = DeliveryMode.Express | DeliveryMode.Insured };
        var ja = CultureInfo.GetCultureInfo("ja");
        foreach (var schema in new[] { Parcel.StructureSchema, StructureSchema.From<Parcel>("parcel") })
        {
            var read = schema.Read(parcel);
            foreach (var ui in new[] { ja, CultureInfo.InvariantCulture, ja })
            {
                bool japanese = ui == ja;
                string[] missing = japanese ? ["Parcel_Total"] : [];
                Check(schema.GetMissingTranslations(ui).Select(key => key.Key).SequenceEqual(missing));
                // 二つの型引数で使うジェネリック型と基底型の固定 ID、フィールド、Flags の翻訳を同時に確認する。
                // Exercise two generic instantiations, fixed IDs on base types, fields and translated flags together.
                string[] expected = japanese
                    ? ["番号", "数量", "商品", "内容", "内容", "送料", "Total", "配送方法", "速達", "保険"]
                    : ["Number", "Quantity", "Product", "Item", "Item", "Charge", "Total", "Delivery", "Express", "Insured"];
                var screen = read.ForDisplay(Style with { UICulture = ui });
                var actual = screen.EnumerateNodes().Where(node => node.Depth > 0).Select(node => node.Name);
                Check(actual.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal)));
            }
        }
    }
}
