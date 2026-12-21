using System.Globalization;
using System.Reflection;
using Immutive.StructuralView;

namespace Workflows;

// The application decides what may appear on its public price card.
// 公開用の価格表に掲載できる項目をアプリ側で指定する。
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
internal sealed class PublishPriceAttribute : Attribute;

[StructureDisplayResource(typeof(EstimateLabels), KeyPattern = "Estimate_{Id}")]
internal abstract class PriceListEntry(int price)
{
    [PublishPrice, StructureDisplayName("Item")]
    public abstract string Title { get; }

    [PublishPrice, StructureSchemaMemberId("Net"), StructureDisplayOrder(2)]
    public int Price { get; } = price;
}

[GenerateStructureSchema("price-card")]
internal sealed class PriceCard(int price) : PriceListEntry(price)
{
    [StructureDisplayName(typeof(PriceCard), nameof(ProductLabel)), StructureDisplayOrder(1)]
    public override string Title => "Tea";

    public static string ProductLabel(CultureInfo ui) => ui.TwoLetterISOLanguageName == "ja" ? "商品名" : "Product";

    [PublishPrice, StructureDisplayName("追加"), StructureDisplayOrder(3)]
    [StructureDisplay(Flatten = true, FlattenSeparator = "/", FlattenSeparatorKey = "Join",
        FlattenSeparatorResourceType = typeof(EstimateLabels))]
    public DeliveryCharge Extra { get; } = new(5);

    [StructureDisplay(Hidden = true)]
    public int Cost => Price / 2;

    [StructureDisplay(CollectionDisplay = StructureCollectionDisplay.Entries)]
    public Dictionary<string, int> SupplierQuotes { get; } = new() { ["Supplier A"] = 3 };

    [StructureSchemaIgnore]
    public string InternalNote => "Draft";
}

internal sealed record DeliveryCharge([property: PublishPrice,
    StructureDisplayResourceKey(EstimateLabels.Freight, ResourceType = typeof(EstimateLabels))] int Shipping);

internal static class Metadata
{
    public static string Run(int input)
    {
        var model = typeof(PriceCard);
        var id = model.GetCustomAttribute<GenerateStructureSchemaAttribute>()!.Id;
        var ui = CultureInfo.GetCultureInfo("ja");
        var excluded = new List<string>();
        var approved = Inspect(model, ui, excluded).ToArray();
        if (!approved.Select(c => c.Id).SequenceEqual(["Title", "Net", "Extra.Shipping"]) ||
            !approved.Select(c => c.Caption).SequenceEqual(["商品名", "商品代", "追加送料"]))
            throw new InvalidOperationException("Review the approved columns before publishing.");

        // Select only the reviewed leaves. Hidden fields would still be readable from an unfiltered tree.
        // 確認済みの末端項目だけを選ぶ。全体を取得すると元の値には非表示の項目も残る。
        var fields = PriceCard.StructureFields;
        var selected = PriceCard.StructureSchema.Select(fields.Title, fields.Price, fields.Extra.Shipping);
        var inspected = StructureSchema.From<PriceCard>(id).RestoreSelection(selected.SaveSelection());
        var product = new PriceCard(input);
        var style = new StructureStyle { UICulture = ui, Culture = ui, Layout = new StructureLayout.Flat() };
        var tree = selected.Read(product);
        var screen = tree.ForDisplay(style);
        var report = screen.RenderMarkdown();
        if (tree.Values.Count() != approved.Length ||
            !screen.Values.Select(n => n.Name).SequenceEqual(approved.Select(c => c.Caption)) ||
            !report.Contains($"| 商品代 | {input} |") || report != inspected.Read(product).RenderMarkdown(style))
            throw new InvalidOperationException("The rendered price card differs from the approved list.");

        // The CLI shows the internal review. Publish only the Markdown table.
        // CLI では社内確認用の一覧も示す。公開するのは Markdown の表だけ。
        return $"{id} · {string.Join(", ", approved.Select(c => c.Id))}\n" +
            $"Excluded · {string.Join(", ", excluded)}\n{report}";
    }

    private static IEnumerable<(string Id, string Caption)> Inspect(Type model, CultureInfo ui, List<string> excluded)
    {
        var properties = model.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .OrderBy(p => p.GetCustomAttribute<StructureDisplayOrderAttribute>(inherit: false)?.Order ?? int.MaxValue)
            .ThenBy(p => p.Name, StringComparer.Ordinal);
        foreach (var property in properties)
        {
            // The permission follows an override. Read display settings from the effective declaration.
            // 公開許可はオーバーライド先にも引き継ぐ。表示設定は実際に使われる宣言から読む。
            var display = property.GetCustomAttribute<StructureDisplayAttribute>(inherit: false);
            string? reason = property.IsDefined(typeof(StructureSchemaIgnoreAttribute), inherit: false) ? "ignored"
                : display?.Hidden == true ? "hidden"
                : display?.CollectionDisplay == StructureCollectionDisplay.Entries ? "supplier keys"
                : property.GetCustomAttribute<PublishPriceAttribute>(inherit: true) is null ? "no approval"
                : null;
            if (reason is not null)
            {
                excluded.Add($"{property.Name} ({reason})");
                continue;
            }
            string id = property.GetCustomAttribute<StructureSchemaMemberIdAttribute>(inherit: false)?.Id ?? property.Name;
            string caption = Caption(property, id, ui);
            if (display?.Flatten != true)
            {
                yield return (id, caption);
                continue;
            }

            // An empty Japanese separator is intentional. Only a missing translation uses the fallback.
            // 日本語の区切りは空文字。訳がないときだけ既定の区切りを使う。
            string? join = display.FlattenSeparator;
            if (display.FlattenSeparatorKey is { } key && display.FlattenSeparatorResourceType is { } type)
                join = StructureResourceKey.GetString(type, key, ui) ?? join;
            foreach (var child in Inspect(property.PropertyType, ui, excluded))
                yield return ($"{id}.{child.Id}", caption + join + child.Caption);
        }
    }

    private static string Caption(PropertyInfo property, string id, CultureInfo ui)
    {
        // This catalog permits a single known label provider and a key pattern based on member IDs.
        // この価格表では確認済みの表示名関数とメンバー ID によるキー規則を使う。
        var name = property.GetCustomAttribute<StructureDisplayNameAttribute>(inherit: false);
        if (name?.Text is { } text) return text;
        if (name?.Provider == typeof(PriceCard) && name.Method == nameof(PriceCard.ProductLabel))
            return PriceCard.ProductLabel(ui);
        if (name is not null) throw new InvalidOperationException($"Review the label provider for {property.Name}.");
        var key = property.GetCustomAttribute<StructureDisplayResourceKeyAttribute>(inherit: false);
        var defaults = property.DeclaringType!.GetCustomAttribute<StructureDisplayResourceAttribute>(inherit: false);
        var resource = key?.ResourceType ?? defaults?.ResourceType;
        var label = key?.Key ?? defaults?.KeyPattern.Replace("{Id}", id, StringComparison.Ordinal);
        if (resource is not null && label is not null && StructureResourceKey.GetString(resource, label, ui) is { } value)
            return value;
        throw new InvalidOperationException($"Review the label for {property.Name}.");
    }
}
