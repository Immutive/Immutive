using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Immutive.StructuralView;

namespace TableTests;

[GenerateStructureSchema("prices")]
internal sealed record Prices(Dictionary<string, string> Products);

[GenerateStructureSchema("notes")]
internal sealed record Notes(Note[] Lines);
internal sealed record Note([property: StructureSchemaKey] int Id, int Amount, string? Text);

internal static class TableContent
{
    internal static void Check()
    {
        CheckMarkup();
        UseCase.Verified(44);
        CheckWideCells();
        UseCase.Verified(45);
    }

    private static void CheckMarkup()
    {
        var basic = new StructureStyle
        {
            Culture = CultureInfo.InvariantCulture,
            UICulture = CultureInfo.InvariantCulture,
            DifferencesOnly = false,
            Labels = new()
            {
                Modified = "<changed>", Key = "key<&>", Value = "value<&>", Before = "<before>", After = "<after>"
            }
        };
        var entries = basic.WithMember(Prices.StructureFields.Products.Source,
            new StructureItemStyle { CollectionDisplay = StructureCollectionDisplay.Entries });
        var before = new Prices(new() { ["A<&"] = "first-value\n<brand>" });
        var after = new Prices(new() { ["A<&"] = "last-value & fee" });
        int count = 0;
        foreach (var schema in new[] { Prices.StructureSchema, StructureSchema.From<Prices>("prices") })
        {
            var result = schema.Compare(before, after);
            var change = result.Changes.Single();
            foreach (var left in new[] { basic, entries })
            foreach (var right in new[] { basic, entries })
            {
                var screen = result.ForDisplay(left, right);
                Require(screen.Changes.Single().Change == change);
                foreach (var layout in ComparisonLayout.Layouts())
                foreach (bool inline in new[] { false, true })
                foreach (var priority in Enum.GetValues<StructureComparisonOrder>())
                {
                    var settings = layout with { InlineValues = inline, ComparisonOrder = priority };
                    try
                    {
                        CheckHtml(screen, settings);
                        StructuredReports.CheckTables(screen, settings);
                        count++;
                    }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException(
                            $"辞書の展開 {left == entries}/{right == entries}、配置 {settings}", error);
                    }
                }
            }
        }
        Require(count == 224);
        Console.WriteLine($"辞書の HTML・JSON・XML の構造と値を {count} 組で確認しました。");
    }

    private static void CheckHtml(StructureDisplayComparison screen, StructureLayout settings)
    {
        string html = screen.RenderHtml(settings);
        using var writer = new StringWriter { NewLine = "\n" };
        screen.WriteHtml(writer, settings);
        Require(writer.ToString() == html);

        // 出力断片を一つの要素に包み、見出しとセルを実際の階層で調べる。
        // Wrap the fragment in one element to check the actual nesting of headings and cells.
        var root = XElement.Parse("<section>" + html + "</section>");
        var tables = root.Elements("table").ToArray();
        Require(tables.Length > 0);
        foreach (var table in tables)
        {
            var headings = table.Element("thead")!.Elements("tr").Single().Elements("th").ToArray();
            Require(headings.Length > 0 && headings.All(th => th.Attribute("scope")?.Value == "col"));
            foreach (var row in table.Element("tbody")!.Elements("tr"))
            {
                Require(row.Elements("th").Single().Attribute("scope")?.Value == "row");
                Require(row.Elements().Count() == headings.Length);
            }
        }
        Require(!root.Descendants("changed").Any() && !root.Descendants("brand").Any());
        Require(root.Descendants("br").Count() == 1 && root.Value.Contains("A<&"));
        string text = root.Descendants("tr").Single(row => row.Value.Contains("<changed>")).Value;
        Require(text.Contains("first-value") && text.Contains("<brand>") && text.Contains("last-value & fee"));
        Require(text.IndexOf("first-value", StringComparison.Ordinal) < text.IndexOf("last-value", StringComparison.Ordinal));
    }

    private static void CheckWideCells()
    {
        var visible = new StructureStyle
        {
            UICulture = CultureInfo.GetCultureInfo("ja-JP"), Culture = CultureInfo.InvariantCulture,
            DifferencesOnly = false,
            Layout = new StructureLayout.Flat(StructureTableShape.Wide) { InlineValues = false, ChangedSubtreeDepth = 3 }
        };
        var path = StructurePath.Root.AppendMember(nameof(Notes.Lines)).AppendKey(1).AppendMember(nameof(Note.Amount));
        var hidden = visible with { HiddenPaths = [path] };
        var before = new Notes([new(1, 15, null), new(2, 30, "abc"), new(3, 47, "end")]);
        var after = new Notes([new(1, 20, ""), new(2, 30, "cd"), new(4, 72, "new")]);
        foreach (var schema in new[] { Notes.StructureSchema, StructureSchema.From<Notes>("notes") })
        {
            var result = schema.Compare(before, after);
            var original = result.Changes.ToArray();
            CheckCells(result.ForDisplay(visible, visible), "15", "20");
            CheckCells(result.ForDisplay(hidden, visible), "*未投影*", "20");
            CheckCells(result.ForDisplay(visible, hidden), "15", "*未投影*");
            CheckCells(result.ForDisplay(hidden, hidden), "*非表示*", "*非表示*");
            Require(original.SequenceEqual(result.Changes));
        }
    }

    private static void CheckCells(StructureDisplayComparison screen, string before, string after)
    {
        StructuredReports.CheckTables(screen);
        string[] lines = screen.RenderMarkdown().Split('\n');
        var table = XElement.Parse("<section>" + screen.RenderHtml() + "</section>").Elements("table").Single();
        var headers = table.Element("thead")!.Element("tr")!.Elements("th").Select(h => h.Value).ToList();
        CheckCell(1, "Amount (変更前)", before);
        CheckCell(1, "Amount (変更後)", after);
        CheckCell(1, "Text (変更前)", "(null) (*null*)");
        CheckCell(1, "Text (変更後)", "*空文字列*");
        CheckCell(2, "Amount (変更前)", "30");
        CheckCell(3, "Amount (変更後)", "*欠損*");
        CheckCell(4, "Amount (変更前)", "*欠損*");

        void CheckCell(int id, string column, string expected)
        {
            int index = headers.IndexOf(column);
            Require(index > 0);
            string row = lines.Single(line => line.StartsWith($"| {id} |", StringComparison.Ordinal));
            Require(row.Split('|')[index + 1].Trim() == expected);
            var element = table.Element("tbody")!.Elements("tr").Single(r => r.Element("th")!.Value == id.ToString());
            var cell = element.Elements().ElementAt(index);
            Require(cell.Value == expected.Replace("*", "") && cell.Elements("em").Any() == expected.Contains('*'));
        }
    }

    private static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? test = null)
    {
        if (!ok) throw new InvalidOperationException(test);
    }
}
