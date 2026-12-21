using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Immutive.StructuralView;
using Quantity = Immutive.StructuralView.StructureReportValue<int>;

namespace Workflows;

internal enum CountStage { Open, Closed }
internal enum Bin
{
    [StructureDisplayName("North")] N,
    [StructureDisplayName("East")] E,
    [StructureDisplayName("South")] S
}

internal sealed record StockTotal(int Units,
    [property: Display(Name = "unit cost"), DisplayFormat(DataFormatString = "{0:N2}")] decimal UnitCost);

[GenerateStructureSchema("stocktake")]
internal sealed record CountSheet(
    [property: Display(Name = "Count ticket", Order = -1), DisplayFormat(DataFormatString = "No. {0:D4}")] int Ticket,
    CountStage Stage, [property: StructureSchemaIgnore] decimal UnitCost, Dictionary<Bin, Quantity> Bins)
{
    // Only confirmed quantities contribute to the total.
    // 合計には確定した数量だけを含めます。
    public StockTotal Total => new(Bins.Values.OfType<Quantity.Value>().Sum(q => q.Data), UnitCost);
}

internal static class Localization
{
    public static string Run(int input)
    {
        // Correct bin N and finish counting bins E and S.
        // 棚 N の数量を訂正し、棚 E と棚 S の数量を確定します。
        var north = new Quantity.Value(100);
        var scan = new Quantity.Error("SCAN", "Reader 3 offline");
        var draft = new CountSheet(42, CountStage.Open, 12m, new()
        {
            [Bin.N] = north, [Bin.E] = new Quantity.Unavailable("PENDING"),
            [Bin.S] = scan
        });
        var final = draft with
        {
            Stage = CountStage.Closed, UnitCost = 13m,
            Bins = new()
            {
                [Bin.N] = north with { Data = input },
                [Bin.E] = new Quantity.Value(3), [Bin.S] = new Quantity.Value(4)
            }
        };
        var comparison = CountSheet.StructureSchema.Compare(draft, final);

        // Give the counting team a short list of changes and keep costs on the audit copy.
        // 現場用は変更点に絞り、仕入単価は監査用にだけ表示します。
        var floor = Report("ja-JP").WithType<decimal>(new() { Hidden = true });
        var audit = AuditCopy(Report("en-US"));
        var recount = comparison.ForDisplay(floor);
        var review = comparison.ForDisplay(audit);
        if (recount.HiddenChangeCount != 1 || review.HiddenChangeCount != 0 ||
            recount.ChangeCount != review.ChangeCount)
            throw new InvalidOperationException("Only the unit cost change should be hidden.");

        if (recount.Before.Values.Any(n => n.Text.Contains(scan.Detail!)) ||
            !review.Before.Values.Any(n => n.Text.Contains(scan.Detail!)))
            throw new InvalidOperationException("Scanner diagnostics belong only on the audit copy.");

        using var output = new StringWriter { NewLine = "\n" };
        recount.WriteMarkdown(output);
        output.WriteLine();
        review.WriteMarkdown(output);
        return output.ToString();
    }

    private static StructureStyle Report(string language)
    {
        var ui = CultureInfo.GetCultureInfo(language);
        bool ja = ui.TwoLetterISOLanguageName == "ja";
        var fields = CountSheet.StructureFields;
        var report = new StructureStyle
        {
            UICulture = ui, Culture = ui, NumberFormat = "N0",
            Layout = new StructureLayout.Flat { UseFullPath = true },
            PathSeparator = ja ? "・" : " / ",
            Labels = new StructureLabels
            {
                Group = ja ? "内訳" : "Breakdown",
                Item = ja ? "棚卸項目" : "Count sheet", Before = ja ? "初回" : "Initial",
                After = ja ? "再集計" : "Recount", Change = ja ? "判定" : "Result",
                HiddenChangesFormat = ja ? "監査用のみの変更 {0} 件" : "{0} changes on the audit copy only",
                ResourceResolver = CommonLabel
            }
        };

        // Keep the parent's name when flattening the total into the printed sheet.
        // 集計欄を一段上に移しても、印刷した項目名に親の名前を残します。
        return report.WithEnumLabels<CountStage>((stage, culture) => (stage, culture.TwoLetterISOLanguageName) switch
            {
                (CountStage.Open, "ja") => "集計中",
                (CountStage.Closed, "ja") => "確定",
                _ => null
            })
            .WithMember(fields.Stage, new() { Label = _ => ja ? "状態" : "Status" })
            .WithMember(fields.Total.Source, new()
            {
                Label = _ => ja ? "在庫" : "Stock", Flatten = true, FlattenSeparator = " ",
                FlattenSeparatorProvider = culture => culture.TwoLetterISOLanguageName == "ja" ? "の" : null
            })
            .WithMember<StockTotal>(nameof(StockTotal.Units), new() { Label = _ => ja ? "数量" : "units" })
            .WithMember(fields.Bins.Source, new() { Label = _ => ja ? "棚" : "Bin" })
            .WithElement(fields.Bins.Source, new StructureItemStyle()
                .WithKeyFormat<Bin>((bin, _) => (bin, ja) switch
                {
                    (Bin.N, true) => "北", (Bin.E, true) => "東", (Bin.S, true) => "南", _ => null
                })
                .WithFormat<Quantity>((q, culture) => q switch
                {
                    Quantity.Unavailable { Code: "PENDING" } => ja ? "未計数" : "Pending",
                    Quantity.Error { Code: "SCAN" } => ja ? "読取失敗" : "Scan failed",
                    _ => q.ToString(report.NumberFormat, culture)
                }));
    }

    private static string? CommonLabel(string key, CultureInfo ui) => key switch
    {
        "RenderLabels.Modified" => ui.TwoLetterISOLanguageName == "ja" ? "更新" : "Updated",
        "RenderLabels.Unchanged" => ui.TwoLetterISOLanguageName == "ja" ? "同じ" : "Same",
        _ => null
    };

    private static StructureStyle AuditCopy(StructureStyle report)
    {
        // Use the ticket and bin codes from the source system. Include scanner diagnostics here.
        // 監査では元システムの伝票番号と棚コードを使い、読取機の診断内容も記載します。
        var fields = CountSheet.StructureFields;
        var labels = report.Labels!;
        const string arrow = "⇒";
        var audit = report with
        {
            DifferencesOnly = false, SegmentPrefix = "〈", SegmentSuffix = "〉",
            Layout = report.Layout! with { InlineValues = true },
            Labels = labels with
            {
                Item = "Audit field", InlineSeparator = arrow,
                Value = $"{labels.Before} {arrow} {labels.After}"
            }
        };
        return audit.WithMember(fields.Ticket, new()
            {
                ClearOrder = true, UseDefaultLabel = false, UseDefaultFormat = false
            })
            .WithElement(fields.Bins.Source, new StructureItemStyle { UseDefaultKeyFormat = false }
                .WithFormat<Quantity>((q, culture) => q switch
                {
                    Quantity.Unavailable pending => pending.Code,
                    Quantity.Error error => $"{error.Code} ({error.Detail})",
                    _ => q.ToString("N0", culture)
                }));
    }
}
