using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Resources;
using Immutive.StructuralView;

namespace OrderExample;

[GenerateStructureSchema("estimate")]
internal sealed class Estimate(decimal amount, decimal shipping, decimal tax)
{
    internal static int Reads;

    [StructureSchemaMemberId("Net")]
    [Display(Name = nameof(EstimateLabels.Estimate_Net), ResourceType = typeof(EstimateLabels))]
    [DisplayFormat(DataFormatString = "{0:N2}")]
    public decimal Amount { get { Reads++; return amount; } }

    [Display(Name = nameof(EstimateLabels.Freight), ResourceType = typeof(EstimateLabels))]
    public decimal Shipping { get { Reads++; return shipping; } }

    [Display(Name = nameof(EstimateLabels.Estimate_Tax), ResourceType = typeof(EstimateLabels))]
    [StructureDisplayOrder(-1), DisplayFormat(DataFormatString = "{0:N2}")]
    public decimal Tax { get { Reads++; return tax; } }
}

internal static class EstimateLabels
{
    private static readonly ResourceManager Resources = new(typeof(EstimateLabels));
    public static string Estimate_Net => Resources.GetString(nameof(Estimate_Net))!;
    public static string Freight => Resources.GetString(nameof(Freight))!;
    public static string Estimate_Tax => Resources.GetString(nameof(Estimate_Tax))!;
}

internal static class DisplayDefaults
{
    private static readonly ResourceManager ExactResources = new(typeof(EstimateLabels));

    // この見積書では「型名_メンバー ID」を使い、送料だけは共通のキーで訳す。
    private static string Key(StructureFieldInfo field)
        => field.Id == Estimate.StructureFields.Shipping.Id ? nameof(EstimateLabels.Freight)
            : $"{nameof(Estimate)}_{field.MemberId}";

    // 表示時の言語の補完とは独立に、その言語のファイルだけを調べる。
    private static string[] MissingKeys(StructureSchema<Estimate> schema, CultureInfo language)
    {
        var translations = ExactResources.GetResourceSet(language, createIfNotExists: true, tryParents: false);
        return schema.GetFields().Select(Key)
            .Where(key => string.IsNullOrWhiteSpace(translations?.GetString(key))).ToArray();
    }

    public static void Verify()
    {
        var ja = CultureInfo.GetCultureInfo("ja-JP");
        var fr = CultureInfo.GetCultureInfo("fr");
        var style = new StructureStyle { UICulture = ja, Culture = CultureInfo.InvariantCulture };
        foreach (var schema in new[] { Estimate.StructureSchema, StructureSchema.From<Estimate>("estimate") })
        {
            Estimate.Reads = 0;
            // フランス語のファイルにない文言は、表示時には既定言語で補われる。
            Check(schema.GetFields().Select(f => f.GetDisplayName(fr)).SequenceEqual(["Montant", "Shipping", "Tax"]));
            Check(MissingKeys(schema, CultureInfo.InvariantCulture).Length == 0);
            Check(MissingKeys(schema, CultureInfo.GetCultureInfo("ja")).Length == 0);
            Check(MissingKeys(schema, fr).SequenceEqual(["Freight", "Estimate_Tax"]));
            Check(MissingKeys(schema, ja).SequenceEqual(["Estimate_Net", "Freight", "Estimate_Tax"]));
            Check(Estimate.Reads == 0);

            var comparison = schema.Compare(new Estimate(1000m, 100m, 110m), new Estimate(1200m, 200m, 140m));
            var paths = comparison.Changes.Select(c => c.Path).ToArray();
            Check(paths.Select(p => p.ToString()).SequenceEqual(["$.Net", "$.Shipping", "$.Tax"]));
            var regular = comparison.ForDisplay(style);
            Check(regular.After.Values.Select(n => (n.Name, n.Text))
                .SequenceEqual([("税額", "140.00"), ("商品代", "1,200.00"), ("送料", "200")]));

            var taxPath = StructurePath.Root.AppendMember(nameof(Estimate.Tax));
            var compact = style.WithType<decimal>(new() { Hidden = true })
                .WithMember(Estimate.StructureFields.Amount,
                    new() { Hidden = false, UseDefaultLabel = false, UseDefaultFormat = false })
                .WithPath(taxPath, new() { Hidden = false, ClearOrder = true });
            var view = comparison.ForDisplay(compact);
            Check(view.After.Values.Select(n => (n.Name, n.Text)).SequenceEqual([("Net", "1200"), ("税額", "140.00")]));
            Check(view.HiddenChangeCount == 1 && comparison.Changes.Select(c => c.Path).SequenceEqual(paths));
            Check(Estimate.Reads == 6);
        }
    }

    private static void Check(bool valid, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!valid) throw new InvalidOperationException($"表示の既定値と翻訳の検証 {line}");
    }
}
