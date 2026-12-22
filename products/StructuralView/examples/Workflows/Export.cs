using System.Globalization;
using System.IO.Compression;
using Immutive.StructuralView;

namespace Workflows;

[GenerateStructureSchema("dispatch")]
internal sealed record Dispatch(DispatchLine[] Lines);

internal sealed record DispatchLine(
    [property: StructureSchemaKey, StructureDisplay(Hidden = true)] int Id,
    string Product, int Quantity, Parcel? Parcel,
    [property: StructureDisplay(CollectionDisplay = StructureCollectionDisplay.Entries)]
    Dictionary<string, string?> Instructions);

internal sealed record Parcel(string Box);

internal static class Export
{
    public static string Run(int input)
    {
        var tea = new DispatchLine(7, "Tea", 100, null, new() { ["Gift"] = null });
        var cup = new DispatchLine(8, "Cup", 2, null, []);
        var fee = new DispatchLine(9, "Handling", 1, null, []);
        var packed = tea with { Quantity = input, Parcel = new("A"), Instructions = new() { ["Gift"] = "" } };
        var comparison = Dispatch.StructureSchema.Compare(
            new([tea, cup, fee]), new([fee with { Product = "Handling & packing" }, cup, packed]));

        // Link the original import rows to the visible packing rows. Keep line IDs for the office.
        // 元の取込行と梱包画面の行を対応付ける。社内の照合には明細 ID を残す。
        var lines = Dispatch.StructureFields.Lines;
        var path = StructurePath.Root.AppendMember(nameof(Dispatch.Lines));
        var style = new StructureStyle
        {
            Culture = CultureInfo.InvariantCulture, UICulture = CultureInfo.InvariantCulture,
            DifferencesOnly = false, HiddenPaths = [path.AppendKey(fee.Id)],
            Layout = new StructureLayout.Flat { ChangedSubtreeDepth = null }
        }.WithMember(lines.Quantity, new StructureItemStyle().WithFormat<int>((n, c) => n.ToString(c) + " pcs"));
        var imported = style.WithMember(lines.Source, new() { DisplayKey = StructureDisplayKey.SourceIndex });
        var packing = style.WithMember(lines.Source, new() { DisplayKey = StructureDisplayKey.DisplayIndex });
        var screen = comparison.ForDisplay(imported, packing);
        var target = path.AppendKey(tea.Id);
        var line = screen.After.EnumerateNodes().Single(n => n.GetSourcePath().Equals(target));
        int? oldRow = screen.GetSourceIndex(line, StructureSide.Before);
        int? newRow = screen.GetSourceIndex(line, StructureSide.After);
        if (oldRow != 0 || newRow != 2 || line.DisplayIndex != 1 || screen.GetCounterpart(line)?.Name != "0" ||
            line.Name != "1" || screen.HiddenChangeCount != 1 || screen.UnrepresentedChangeCount != 0)
            throw new InvalidOperationException("Check the packing list against the import.");

        // The gift message was explicitly cleared. A new parcel replaces the whole empty branch.
        // ギフト欄は未入力から明示的な空欄に変わった。梱包情報は枝全体が新たに入った。
        var gift = line.EnumerateNodes().Single(n => n.Role == StructureDisplayRole.MapEntry &&
            n.Children.Any(c => c.Role == StructureDisplayRole.MapKey && c.Text == "Gift"));
        var message = gift.Children.Single(c => c.Role == StructureDisplayRole.Node);
        if (!message.IsEmptyString || screen.GetCounterpart(message) is not { IsNull: true } ||
            !line.Children.Any(n => n.IsBoundary && n.Kind == StructureNodeKind.Group))
            throw new InvalidOperationException("Confirm the parcel and gift instructions.");

        var office = style.WithMember(lines.Source, new() { DisplayKey = StructureDisplayKey.Identity })
            with { DifferencesOnly = true, HiddenPaths = [] };
        foreach (var format in new[] { "md", "html", "json", "xml" })
            VerifyExport(format, comparison, office, screen, input);
        return $"Tea × {input}, import row {oldRow + 1} → {newRow + 1}, packing row {line.DisplayIndex + 1}";
    }

    private sealed record Report(string Name, string Preview, Action<TextWriter> Write);

    private static void VerifyExport(string format, StructureComparison comparison, StructureStyle office,
        StructureDisplayComparison screen, int quantity)
    {
        // Reuse the approved screen for handover and packing. Keep the audit in the internal archive.
        // 引き継ぎと梱包には確認済みの画面を使う。変更記録を含む ZIP は社内用とする。
        var list = screen.After;
        Report[] reports = format switch
        {
            "md" => [
                new("audit", comparison.RenderMarkdown(office), w => comparison.WriteMarkdown(w, office)),
                new("handover", screen.RenderMarkdown(), w => screen.WriteMarkdown(w)),
                new("packing", list.RenderMarkdown(), w => list.WriteMarkdown(w))
            ],
            "html" => [
                new("audit", comparison.RenderHtml(office), w => comparison.WriteHtml(w, office)),
                new("handover", screen.RenderHtml(), w => screen.WriteHtml(w)),
                new("packing", list.RenderHtml(), w => list.WriteHtml(w))
            ],
            "json" => [
                new("audit", comparison.RenderJson(office), w => comparison.WriteJson(w, office)),
                new("handover", screen.RenderJson(), w => screen.WriteJson(w)),
                new("packing", list.RenderJson(), w => list.WriteJson(w))
            ],
            "xml" => [
                new("audit", comparison.RenderXml(office), w => comparison.WriteXml(w, office)),
                new("handover", screen.RenderXml(), w => screen.WriteXml(w)),
                new("packing", list.RenderXml(), w => list.WriteXml(w))
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };

        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var report in reports)
            {
                var file = archive.CreateEntry($"{report.Name}.{format}");
                using var writer = new StreamWriter(file.Open()) { NewLine = "\n" };
                report.Write(writer);
            }
        }

        // Check the actual ZIP against the previews. Only the audit should include the handling charge.
        // ZIP を読み戻し、プレビューと照合する。手数料を含めるのは社内の変更記録だけ。
        buffer.Position = 0;
        using var saved = new ZipArchive(buffer, ZipArchiveMode.Read);
        foreach (var report in reports)
        {
            string name = $"{report.Name}.{format}";
            using var reader = new StreamReader(saved.GetEntry(name)!.Open());
            string text = reader.ReadToEnd();
            if (text != report.Preview || !text.Contains(quantity.ToString(CultureInfo.InvariantCulture) + " pcs") ||
                text.Contains("Handling") != (report.Name == "audit"))
                throw new InvalidOperationException($"Check the preview for {name}.");
        }
    }
}
