using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using Immutive.StructuralView;

namespace Workflows;

internal static class Preview
{
    private sealed record Hall(Section[] Sections, string Memo);
    private sealed record Section([property: StructureSchemaKey] int Id, string Zone, Seats Capacity);
    private sealed record Seats([property: Display(Name = "BAL"), DisplayFormat(DataFormatString = "{0:D4}")] int Available);
    private sealed record Template(string Heading, int? Order, bool ClearOrder = false);

    public static string Run(int input)
    {
        // The ticket desk chooses a heading in its report file. Only allow a public name here.
        // 窓口の帳票ファイルで見出しを指定する。公開してよい項目名だけを許可する。
        var template = JsonSerializer.Deserialize<Template>("""{"Heading":"Zone","Order":1}""")!;
        if (template.Heading != nameof(Section.Zone))
            throw new InvalidOperationException("Choose the public zone name for the heading.");
        var sections = new StructureItemStyle
        {
            DisplayKey = StructureDisplayKey.FromMember(template.Heading),
            CollectionDisplay = StructureCollectionDisplay.Original, UseDefaultKeyFormat = false
        };
        var capacity = new StructureItemStyle
        {
            Label = ui => ui.TwoLetterISOLanguageName == "ja" ? "座席" : "Seats",
            Flatten = true, FlattenSeparator = " ",
            FlattenSeparatorProvider = ui => ui.TwoLetterISOLanguageName == "ja" ? "の" : null,
            Order = template.Order, ClearOrder = template.ClearOrder
        };
        var count = new StructureItemStyle { UseDefaultLabel = false, UseDefaultFormat = false };
        var memo = StructurePath.Root.AppendMember(nameof(Hall.Memo));
        var style = new StructureStyle
        {
            Culture = CultureInfo.InvariantCulture, UICulture = CultureInfo.InvariantCulture,
            UseDefaults = true, UseDefaultPlacement = true, HiddenPaths = [memo], DifferencesOnly = true,
            SegmentPrefix = "〈", SegmentSuffix = "〉",
            Layout = new StructureLayout.Flat { UseFullPath = true, InlineValues = true, ChangedSubtreeDepth = 2 }
        };

        // Flag ambiguous settings before composing the report. Keep internal codes out of the headings.
        // 帳票を組み立てる前に曖昧な設定を検出し、見出しに内部コードが混ざるのを防ぐ。
        if (sections.DisplayKey is null || sections.CollectionDisplay == StructureCollectionDisplay.Entries ||
            !style.HiddenPaths.Contains(memo))
            throw new InvalidOperationException("Check the zone heading and office memo.");
        if (style.UseDefaults && (sections.UseDefaultKeyFormat != false ||
            count.UseDefaultLabel != false || count.UseDefaultFormat != false))
            throw new InvalidOperationException("Remove the ledger codes and zero padding.");
        if (capacity.Hidden == true || capacity.Flatten != true ||
            (style.UseDefaultPlacement && capacity.Order.HasValue == capacity.ClearOrder))
            throw new InvalidOperationException("Show the seat count and choose either a priority or source order.");
        string? separator = capacity.FlattenSeparatorProvider?.Invoke(style.UICulture) ?? capacity.FlattenSeparator;
        string heading = capacity.Label?.Invoke(style.UICulture) + separator + nameof(Seats.Available);
        style = style.WithMember<Hall>(nameof(Hall.Sections), sections)
            .WithMember<Section>(nameof(Section.Id), new() { Hidden = true })
            .WithMember<Section>(template.Heading, new() { Hidden = true })
            .WithMember<Section>(nameof(Section.Capacity), capacity)
            .WithMember<Seats>(nameof(Seats.Available), count);

        var upper = new Section(7, "Balcony", new(100));
        var floor = new Section(9, "Stalls", new(12));
        var revised = new Hall([upper with { Capacity = new(input) }, floor, new(2, "Box", new(4))], "Reviewed");
        var changes = StructureSchema.From<Hall>("seating").Compare(new([upper, floor], "Draft"), revised);
        var screen = changes.ForDisplay(style);
        var print = new StructureLayout.Grouped { Depth = 2, ChangedSubtreeDepth = 2 };

        // Check the same change in the on-screen list and the printed section for each zone.
        // 画面の一覧と、区画ごとに分けた印刷用の表で同じ変更を確かめる。
        string Mark(string name) => style.SegmentPrefix + name + style.SegmentSuffix;
        string path = Mark(nameof(Hall.Sections)) + style.PathSeparator + Mark(upper.Zone);
        Check(print);
        return Check(style.Layout!);

        string Check(StructureLayout layout)
        {
            var report = screen.RenderMarkdown(layout);
            if (layout.ChangedSubtreeDepth is < 2 || layout.ComparisonOrder != StructureComparisonOrder.After)
                throw new InvalidOperationException("Expand new sections and follow the revised seating plan.");
            string field;
            if (layout is StructureLayout.Flat flat && flat.Shape == StructureTableShape.Path && flat.UseFullPath)
                field = path + style.PathSeparator + Mark(heading);
            else if (layout is StructureLayout.Grouped grouped && grouped.Shape == StructureTableShape.Path &&
                grouped.Depth == 2 && report.Contains("### " + path))
                field = Mark(heading);
            else
                throw new InvalidOperationException("Show the zone in the path or above its table.");
            string join = layout.InlineValues ? " → " : " | ";
            if (!report.Contains(Mark("Box")) || !report.Contains($"*Missing*{join}4 |") ||
                report.Contains(Mark(floor.Zone)) == style.DifferencesOnly || report.Contains(revised.Memo))
                throw new InvalidOperationException("Check the new zone, unchanged seats and office memo.");
            string expected = $"| {field} | {upper.Capacity.Available}{join}{input} | Modified |";
            return report.Split('\n').Single(line => line.TrimEnd() == expected).Trim('|', ' ', '\r');
        }
    }
}
