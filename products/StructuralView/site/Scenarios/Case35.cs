// Input: Batch number | ロット番号
// Try: Include this batch number and special characters in a note. Compare the string and writer outputs for each format. | ロット番号と記号を注記に入れ、各形式で文字列と書き込み先の内容が一致するか確認します。
using Immutive.StructuralView;

namespace Scenarios.Case35;

public static class Example
{
    public static string Run(int input)
    {
        var schema = StructureSchema.Define<string>("batch", b => b.Scalar("Note", note => note));
        var tree = schema.Read($"Batch {input} | A < B");
        var style = new StructureStyle { Layout = new StructureLayout.Flat() };

        using var markdown = new StringWriter { NewLine = "\n" };
        using var html = new StringWriter { NewLine = "\n" };
        using var json = new StringWriter { NewLine = "\n" };
        using var xml = new StringWriter { NewLine = "\n" };
        tree.WriteJson(json, style);
        tree.WriteXml(xml, style);
        tree.WriteMarkdown(markdown, style);
        tree.WriteHtml(html, style);
        if (markdown.ToString() != tree.RenderMarkdown(style) || html.ToString() != tree.RenderHtml(style) ||
            json.ToString() != tree.RenderJson(style) || xml.ToString() != tree.RenderXml(style))
            throw new InvalidOperationException("The writer and string results differ.");

        return $"JSON\n{json}\nXML\n{xml}\nMarkdown\n{markdown}\nHTML\n{html}";
    }
}
