using System.Globalization;
using Immutive.StructuralView;
using OrderExample;

namespace Playground.Core;

public enum Layout { Tree, Flat, Grouped }

public sealed record FieldLabels(string Shipping, string UnitPrice, string Quantity, string Subtotal);

public sealed record ResultRow(string Path, string Name, int? LineId, string? Before, string? After,
    string Kind, string Status);

public sealed record Report(int ChangeCount, int HiddenChangeCount, int EvaluationCount,
    IReadOnlyList<ResultRow> Rows, StructureDisplayComparison Screen, StructureLayout Output, string Code)
{
    // Render only the requested format, reusing names and values already resolved for display.
    // 表示時に解決した名前と値を使い、要求された形式だけを出力する。
    public string Html => Screen.RenderHtml(Output);
    public string Markdown => Screen.RenderMarkdown(Output);
    public string Json => Screen.RenderJson(Output);
    public string Xml => Screen.RenderXml(Output);
}

public sealed class Workshop
{
    // Replace the order and its line list together. The previous comparison may still use both.
    // 注文と明細一覧を一緒に差し替える。以前の比較が両方を参照していることがある。
    public Order Before { get; set; } = OrderCase.Before();
    public Order After { get; set; } = OrderCase.After();
    public Picker Picker { get; set; } = new();

    private sealed record Evaluation(Order Before, Order After, Picker Picker, StructureComparison Comparison, string Code);
    private Evaluation? evaluated;
    public int EvaluationCount { get; private set; }

    public void Reset()
    {
        Before = OrderCase.Before();
        After = OrderCase.After();
        Picker = new();
        evaluated = null;
        EvaluationCount = 0;
    }

    public string Save() => Picker.CanSave ? Picker.Build().Schema.SaveSelection()
        : throw new InvalidOperationException("Choose specific fields with ByKey or All before saving.");

    public void Restore(string json) => Picker = Picker.From(Order.StructureSchema.RestoreSelection(json));

    public static FieldLabels FieldNames(string language)
    {
        var ui = CultureInfo.GetCultureInfo(language);
        var fields = Order.StructureSchema.GetDescendants()
            .Where(field => field.Kind == StructureFieldKind.Scalar)
            .ToDictionary(field => field.MemberId!, field => field.GetDisplayName(ui));
        return new(fields[nameof(ShippingOptions.Cost)], fields[nameof(Line.UnitPrice)],
            ui.TwoLetterISOLanguageName == "ja" ? "数量" : fields[nameof(Line.Quantity)], fields[nameof(Line.Subtotal)]);
    }

    public Report Render(string language = "en-US", string culture = "en-US", Layout layout = Layout.Flat,
        bool hideShipping = false)
    {
        StructureLayout output = layout switch
        {
            Layout.Tree => new StructureLayout.Tree(),
            Layout.Flat => new StructureLayout.Flat(),
            Layout.Grouped => new StructureLayout.Grouped(),
            _ => throw new ArgumentOutOfRangeException(nameof(layout))
        };
        output = output with { ChangedSubtreeDepth = null };

        // Reuse the same comparison for every language, number format and output layout.
        // 言語、数値書式、出力レイアウトを変えても比較をやり直さない。
        if (evaluated is null || !ReferenceEquals(Before, evaluated.Before) ||
            !ReferenceEquals(After, evaluated.After) || Picker != evaluated.Picker)
        {
            var (schema, code) = Picker.Build();
            evaluated = new(Before, After, Picker, schema.Compare(Before, After), code);
            EvaluationCount++;
        }

        var ui = CultureInfo.GetCultureInfo(language);
        bool ja = ui.TwoLetterISOLanguageName == "ja";
        var style = new StructureStyle
        {
            UICulture = ui,
            Culture = CultureInfo.GetCultureInfo(culture),
            PathSeparator = ja ? "・" : " / ",
            DifferencesOnly = false
        }.WithMember<Order>(nameof(Order.Shipping), new() { Order = 1, Hidden = hideShipping })
            .WithMember<Line>(nameof(Line.Id), new() { Order = 1, Label = _ => ja ? "明細 ID" : "Line ID" })
            .WithMember<Line>(nameof(Line.UnitPrice), new() { Order = 2 })
            .WithMember<Line>(nameof(Line.Quantity), new() { Order = 3, Label = _ => ja ? "数量" : "Quantity" })
            .WithMember<Line>(nameof(Line.Subtotal), new() { Order = 4 });
        var screen = evaluated.Comparison.ForDisplay(style);
        return new(screen.ChangeCount, screen.HiddenChangeCount, EvaluationCount, Rows(screen, evaluated, style).ToArray(),
            screen, output, evaluated.Code);
    }

    private static IEnumerable<ResultRow> Rows(StructureDisplayComparison screen, Evaluation result,
        StructureStyle style)
    {
        foreach (var (before, after) in screen.EnumeratePairs())
        {
            var node = (after ?? before)!;
            if (node.ChangeKind == StructureChangeKind.Reordered)
            {
                // Only the relative order of surviving keys belongs to this change.
                // 並べ替えの対象は両側に残った明細だけ。追加と削除は別に示す。
                var order = node.DirectChange!.Change;
                yield return new(node.DisplayPath, node.Name, null, string.Join(" → ", order.BeforeOrder),
                    string.Join(" → ", order.AfterOrder), "Reordered", node.Status);
            }
            if (node.Kind != StructureNodeKind.Scalar) continue;
            var source = node.GetSourcePath();
            int? key = source.Count > 1 ? source[1].Key as int? : null;
            // Several visible values can belong to one added or removed line.
            // 追加・削除した明細の複数の値が、一つの変更に対応する。
            var kind = node.RelatedChange?.Change.Kind.ToString() ?? "Unchanged";
            string status = node.Status.Length != 0 ? node.Status :
                (node.RelatedChange?.After ?? node.RelatedChange?.Before)?.Status ?? "";
            yield return new(node.DisplayPath, node.Name, key, before?.Text, after?.Text, kind, status);
        }

        // A missing key on both sides has no display nodes and creates no change.
        // 両方にない明細は表示ツリーに現れず、変更にも数えない。
        if (result.Picker is { Scope: Scope.ByKey, HasLines: true } picker &&
            result.Comparison.Before.Values.Any(value => value.Status == StructureValueStatus.Missing) &&
            result.Comparison.After.Values.Any(value => value.Status == StructureValueStatus.Missing))
        {
            var lines = Order.StructureSchema.GetFields().Single(field => field.MemberId == nameof(Order.Lines));
            string name = lines.GetDisplayName(style.UICulture);
            string path = name + style.PathSeparator + picker.Key.ToString(style.Culture);
            yield return new(path, name, picker.Key, null, null, "Missing",
                style.UICulture.TwoLetterISOLanguageName == "ja" ? "欠損" : "Missing");
        }
    }
}
