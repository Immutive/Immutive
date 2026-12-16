using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;

[GenerateStructureSchema("fees")]
internal sealed record Fees([property: StructureSchemaMemberId("prices")] Dictionary<string, int> Prices,
    int[] Amounts, int Total, LineFee[] Charges, Charges Current, Charges Previous);
internal sealed record LineFee(int Amount);
internal sealed record Charges(int[] Amounts);

internal static class ElementStyles
{
    internal static void Verify()
    {
        var fields = Fees.StructureFields;
        var plain = new StructureStyle { Culture = CultureInfo.InvariantCulture, DifferencesOnly = false }
            .WithTypeFormat<int>((n, culture) => n.ToString("D2", culture));
        var values = new StructureItemStyle().WithFormat<int>((n, c) => n.ToString("D4", c));
        var fees = new StructureItemStyle().WithFormat<int>((n, c) => n.ToString("D3", c));
        var keys = new StructureItemStyle { CollectionDisplay = StructureCollectionDisplay.Entries }
            .WithKeyFormat<string>((key, _) => "商品" + key);
        var style = plain.WithMember(fields.Prices.Source, keys)
            .WithElement(fields.Prices.Source, values)
            .WithElement(fields.Amounts.Source, fees)
            .WithElement(fields.Current.Amounts.Source, fees)
            .WithElement(fields.Charges.Source, new() { Label = _ => "手数料" });
        var before = new Fees(new() { ["A"] = 7 }, [8], 9, [new(1)], new([2]), new([3]));
        var after = before with { Prices = new() { ["A"] = 6, ["B"] = 4 }, Amounts = [8, 5] };

        foreach (var schema in new[] { Fees.StructureSchema, StructureSchema.From<Fees>("fees") })
        {
            var empty = schema.Read(before with { Prices = [], Amounts = [] });
            Check(!empty.ForDisplay(style).Values.Any(value => value.Text is "0007" or "008"));
            var compared = schema.Compare(before, after);
            var changes = compared.Changes.ToArray();
            var screen = compared.ForDisplay(style);
            Check(screen.Before.Values.Select(v => v.Text).SequenceEqual(["008", "01", "002", "03", "09", "商品A", "0007"]));
            Check(screen.After.Values.Select(v => v.Text).SequenceEqual(["008", "005", "01", "002", "03", "09", "商品A", "0006", "商品B", "0004"]));
            Check(compared.After.ForDisplay(plain).Values.Any(v => v.Text == "06"));
            var path = compared.After.Root.Children.Single(n => n.Path[0].MemberId == "prices").Children.First().Path;
            var exact = style.WithPath(path, new StructureItemStyle()
                .WithFormat<int>((_, _) => "特価").WithKeyFormat<string>((_, _) => "先頭"));
            Check(compared.After.ForDisplay(exact).Values.Select(v => v.Text).TakeLast(4).SequenceEqual(["先頭", "特価", "商品B", "0004"]));
            var sides = style.WithElement(fields.Prices.Source, values.WithFormat<int>((n, _) => $"旧{n}", StructureSide.Before)
                .WithFormat<int>((n, _) => $"新{n}", StructureSide.After));
            var display = compared.ForDisplay(sides);
            Check(display.Before.Values.Any(v => v.Text == "旧7") && display.After.Values.Any(v => v.Text == "新6"));
            Check(compared.ForDisplay(plain, style).After.Values.Any(v => v.Text == "0006"));
            Check(compared.Before.ForDisplay(sides).Values.Any(v => v.Text == "0007"));
            Check(compared.Changes.SequenceEqual(changes) && changes.Length == 3);
            var hidden = new StructureStyle().WithElement(fields.Amounts.Source, new() { Hidden = true });
            Check(!compared.After.ForDisplay(hidden).Values.Any(v => v.Text is "8" or "5"));
            Check(compared.After.ForDisplay(hidden.WithElement(fields.Amounts.Source, new())).Values.Any(v => v.Text == "8"));
        }

        int calls = 0;
        var manual = StructureSchema.Define<Fees>("fees", b =>
        {
            b.DictionaryValues<Dictionary<string, int>, string, int>("prices", x => { calls++; return x.Prices; });
            b.RepeatValues<int[], int>("Amounts", x => { calls++; return x.Amounts; });
        });
        var comparison = manual.Compare(before, after);
        Check(comparison.Changes.Count() == 3 && calls == 4);
        var rendered = comparison.ForDisplay(style);
        Check(rendered.Before.Values.Select(v => v.Text).SequenceEqual(["008", "商品A", "0007"]));
        Check(rendered.RenderHtml().Contains("0007") && rendered.RenderMarkdown().Contains("0006"));
        Check(comparison.ForDisplay(plain).Before.Values.Any(v => v.Text == "07") && calls == 4);

        var only = new StructureStyle().WithElement(fields.Amounts.Source, fees);
        var filtered = Fees.StructureSchema.Select(fields.Amounts.WhereDisplayValue(only, text => text == "005"));
        Check(filtered.Read(after).Values.Single().Value is 5);
        foreach (var side in Enum.GetValues<StructureSide>())
        {
            try { _ = plain.WithElement(fields.Amounts.Source, new StructureItemStyle().WithFormat<string>((v, _) => v, side)); }
            catch (ArgumentException) { continue; }
            throw new InvalidOperationException("要素型と異なる書式を登録できました。");
        }
    }

    private static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
