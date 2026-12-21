using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml.Linq;
using Immutive.StructuralView;

internal static class StructuredReports
{
    internal static void Check()
    {
        const string name = "<Note>&\"|";
        const string text = "a|b\r\n<script>&\"'\\\t]]>💡\u0001\ufffe";
        var schema = StructureSchema.Define<string>("notes", b => b.Scalar("Note", x => x, _ => name));
        var style = new StructureStyle
        {
            Culture = CultureInfo.InvariantCulture,
            UICulture = CultureInfo.InvariantCulture,
            Labels = new() { Item = name, Before = "値", After = "値", EmptyString = "<empty>" }
        };
        var selected = schema.Select(schema.GetField<string>("Note"));
        string selection = selected.SaveSelection();
        var tree = selected.Read(text);
        var diff = schema.Compare("", text);
        var one = tree.ForDisplay(style);
        var two = diff.ForDisplay(style);
        using var json = JsonDocument.Parse(tree.RenderJson(style));
        var item = json.RootElement.GetProperty("blocks").EnumerateArray().Single();
        Require(item.GetProperty("type").GetString() == "item" && item.GetProperty("depth").GetInt32() == 0);
        Require(item.GetProperty("name").GetString() == name && item.GetProperty("value").GetString() == text);

        // XML 1.0 cannot express the two final characters, even with character references.
        // 末尾の 2 文字は XML 1.0 では文字参照でも表せない。
        const string valid = "a|b\r\n<script>&\"'\\\t]]>💡\ufffd\ufffd";
        var root = XElement.Parse(tree.RenderXml(style));
        var element = root.Elements().Single();
        Require(root.Name == "report" && element.Name == "item" && (int?)element.Attribute("depth") == 0);
        Require(element.Element("name")!.Value == name && element.Element("value")!.Value == valid);

        // The first write failure must survive. Closing a partial report could hide its cause.
        // 不完全な出力を閉じる際に、最初の書き込みエラーが失われないことを確かめる。
        using var broken = new BrokenWriter();
        try { one.WriteJson(broken); throw new InvalidOperationException("Writer failure lost."); }
        catch (IOException ex) when (ex.Message == "first") { }
        foreach (var whitespace in new[] { " ", "\t", "\r\n" })
        {
            var only = XElement.Parse(selected.Read(whitespace).RenderXml(style));
            Require(only.Element("item")!.Element("value")!.Value == whitespace);
        }

        using var comparison = JsonDocument.Parse(diff.RenderJson(style));
        var table = comparison.RootElement.GetProperty("blocks").EnumerateArray().Single();
        Require(Strings(table.GetProperty("columns")).SequenceEqual([name, "値", "値", "Change"]));
        Require(Strings(table.GetProperty("rows")[0]).SequenceEqual([name, "<empty>", text, "Modified"]));
        var xml = XElement.Parse(diff.RenderXml(style)).Element("table")!;
        Require(xml.Element("columns")!.Elements("column").Select(c => c.Value).SequenceEqual([name, "値", "値", "Change"]));
        Require(xml.Element("row")!.Elements("cell").Select(c => c.Value).SequenceEqual([name, "<empty>", valid, "Modified"]));

        CheckWriter(w => tree.WriteJson(w, style), one.RenderJson());
        CheckWriter(w => tree.WriteXml(w, style), one.RenderXml());
        CheckWriter(w => diff.WriteJson(w, style), two.RenderJson());
        CheckWriter(w => diff.WriteXml(w, style), two.RenderXml());
        CheckWriter(w => one.WriteJson(w), tree.RenderJson(style));
        CheckWriter(w => one.WriteXml(w), tree.RenderXml(style));
        CheckWriter(w => two.WriteJson(w), diff.RenderJson(style));
        CheckWriter(w => two.WriteXml(w), diff.RenderXml(style));

        var hidden = style with { HiddenPaths = [StructurePath.Root] };
        var empty = tree.ForDisplay(hidden);
        Require(tree.RenderJson(hidden) == empty.RenderJson() && tree.RenderXml(hidden) == empty.RenderXml());
        foreach (var display in new[] { empty, default(StructureDisplayTree) })
        {
            using var report = JsonDocument.Parse(display.RenderJson());
            Require(report.RootElement.GetProperty("blocks").GetArrayLength() == 0);
            Require(XElement.Parse(display.RenderXml()).IsEmpty);
        }
        var same = schema.Compare(text, text).ForDisplay(style);
        CheckTables(same);
        var filtered = diff.ForDisplay(hidden);
        CheckTables(filtered);
        Require(filtered.RenderXml().Contains("Hidden changes: 1") && !filtered.RenderXml().Contains("script"));
        Require(diff.Changes.Single().After!.Value is text);

        // A display report is independent of the saved selection.
        // 表示用レポートと保存した選択はそれぞれ独立している。
        Require(schema.RestoreSelection(selection).Read(text).RenderJson(style) == one.RenderJson());
        try
        {
            schema.RestoreSelection(one.RenderJson());
            throw new InvalidOperationException("Accepted a display report as a selection.");
        }
        catch (StructureSelectionRestoreException) { }
    }

    private sealed class BrokenWriter : StringWriter
    {
        private int writes;
        public override void Write(string? value)
        {
            if (++writes == 2) throw new IOException("first");
            if (writes > 2) throw new IOException("second");
            base.Write(value);
        }
    }

    private static void CheckWriter(Action<TextWriter> write, string expected)
    {
        try { write(null!); throw new InvalidOperationException("Expected ArgumentNullException."); }
        catch (ArgumentNullException ex) when (ex.ParamName == "writer") { }
        using var writer = new StringWriter { NewLine = "\r\n" };
        write(writer);
        writer.Write("続き");
        Require(writer.ToString() == expected + "続き");
    }

    // Match each ordered block, column and cell against the existing HTML report.
    // HTML で表示した順にブロック、列見出し、セルを一つずつ照合する。
    internal static void CheckTables(StructureDisplayComparison display, StructureLayout? layout = null)
    {
        var html = display.RenderHtml(layout).Replace("<br />", "\n");
        var expected = XElement.Parse("<section>" + html + "</section>", LoadOptions.PreserveWhitespace).Elements().ToArray();
        using var json = JsonDocument.Parse(display.RenderJson(layout));
        var blocks = json.RootElement.GetProperty("blocks");
        var root = XElement.Parse(display.RenderXml(layout), LoadOptions.PreserveWhitespace);
        var elements = root.Elements().ToArray();
        Require(root.Name == "report" && elements.Length == expected.Length && blocks.GetArrayLength() == expected.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            var block = blocks[i];
            var element = elements[i];
            string type = expected[i].Name.LocalName switch { "h3" => "heading", "p" => "note", _ => "table" };
            Require(element.Name == type && block.GetProperty("type").GetString() == type);
            if (type != "table")
            {
                Require(block.GetProperty("text").GetString() == expected[i].Value && element.Value == expected[i].Value);
                continue;
            }
            var columns = expected[i].Element("thead")!.Descendants("th").Select(c => c.Value).ToArray();
            Require(Strings(block.GetProperty("columns")).SequenceEqual(columns));
            Require(element.Element("columns")!.Elements("column").Select(c => c.Value).SequenceEqual(columns));
            var expectedRows = expected[i].Element("tbody")!.Elements("tr").ToArray();
            var rows = block.GetProperty("rows");
            var xmlRows = element.Elements("row").ToArray();
            Require(rows.GetArrayLength() == expectedRows.Length && xmlRows.Length == expectedRows.Length);
            for (int j = 0; j < expectedRows.Length; j++)
            {
                var cells = expectedRows[j].Elements().Select(c => c.Value).ToArray();
                Require(Strings(rows[j]).SequenceEqual(cells));
                Require(xmlRows[j].Elements("cell").Select(c => c.Value).SequenceEqual(cells));
            }
        }
    }

    private static IEnumerable<string?> Strings(JsonElement array) => array.EnumerateArray().Select(e => e.GetString());

    private static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? test = null)
    {
        if (!ok) throw new InvalidOperationException(test);
    }
}
