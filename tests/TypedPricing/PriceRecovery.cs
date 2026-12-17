using System;
using System.Globalization;
using System.Linq;
using Immutive.StructuralView;
using Price = Immutive.StructuralView.StructureReportValue<decimal>;

internal static class PriceRecovery
{
    internal static void Check()
    {
        var items = PriceList.StructureFields.Items;
        var schema = PriceList.StructureSchema;
        if (items.Price.Info is not { IsNumeric: true } info || info.BasicType != typeof(decimal))
            throw new InvalidOperationException("価格に数値書式を設定できません。");

        var before = new PriceList([
            new(7, new Price.Error("IMPORT")),
            new(8, new Price.Value(120m)),
            new(9, new Price.Text("取込失敗")),
            new(10, new Price.Value(150m)),
            new(11, new Price.Unavailable("PENDING"))
        ]);
        var after = new PriceList([
            new(11, new Price.Value(180m)),
            new(10, new Price.Error("IMPORT")),
            new(9, new Price.Value(200m)),
            new(8, new Price.Text("120.00")),
            new(7, new Price.Value(300m))
        ]);

        var language = CultureInfo.GetCultureInfo("ja-JP");
        var style = new StructureStyle { UICulture = language, Culture = CultureInfo.InvariantCulture }
            .WithTypeFormat<Price>((price, culture) => price switch
            {
                Price.Value number => number.Data.ToString("F2", culture),
                Price.Text text => text.Data,
                Price.Error { Code: "IMPORT" } => language.TwoLetterISOLanguageName == "ja" ? "取込失敗" : "Import failed",
                Price.Unavailable { Code: "PENDING" } => "価格未着",
                _ => price.ToString()
            });

        // 検索は左右のどちらかが条件を満たせば一致する。
        // A match on either side includes the product in the comparison.
        var matches = items.WhereDisplayValue(items.Price, style, text => text == "取込失敗");
        var search = schema.Select(matches.Price).Compare(before, after);
        var candidates = search.Changes.Where(c => c.Kind == StructureChangeKind.Modified).ToArray();
        if (!candidates.Select(c => (int)c.Path[^2].Key!).Order().SequenceEqual([7, 9, 10]))
            throw new InvalidOperationException("表示文字の検索");

        // 回復は明示されたエラーから数値への変更に限定する。
        // Count a recovery only when an explicit error becomes a numeric price.
        var recovered = candidates.Single(c => c.Before?.Value is Price.Error && c.After?.Value is Price.Value);
        var id = (int)recovered.Path[^2].Key!;
        if (id != 7) throw new InvalidOperationException("価格が回復した商品");

        // 表示言語に依存せず「価格未着」から入荷価格が判明した商品を抽出する。
        // Use the status code to find newly available prices in any UI language.
        var pending = items.Where(items.Price, price => price is Price.Unavailable { Code: "PENDING" });
        var arrived = schema.Select(pending.Price).Compare(before, after);
        var update = arrived.Changes.Single(c => c.Kind == StructureChangeKind.Modified);
        if (update.Path[^2].Key is not 11 || update.Before?.Value is not Price.Unavailable ||
            update.After?.Value is not Price.Value { Data: 180m })
            throw new InvalidOperationException("価格未着から数値への変更");

        // 商品 8 は画面ではどちらも 120.00 だが、元の値の種類が変わっている。
        // Both prices for product 8 display as 120.00. The value changed from a number to text.
        var all = schema.Select(items.All().Price);
        var changes = schema.RestoreSelection(all.SaveSelection()).Compare(before, after);
        var display = changes.ForDisplay(style);
        if (changes.Changes.Count(c => c.Kind == StructureChangeKind.Modified) != 5 ||
            !display.After.Values.Any(n => n.Text == "120.00" && n.HasDisplayCollision))
            throw new InvalidOperationException("数値から代替文字への変更");
        Console.WriteLine($"価格が回復した商品 {id}");
        Console.WriteLine(arrived.ForDisplay(style).RenderMarkdown());
        Console.WriteLine(display.RenderMarkdown());
        UseCase.Verified(18);
        UseCase.Verified(22);
    }
}

[GenerateStructureSchema("prices")]
internal sealed record PriceList(Product[] Items);
internal sealed record Product([property: StructureSchemaKey] int Id, Price Price);
