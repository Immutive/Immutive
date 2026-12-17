using System.Globalization;
using Immutive.StructuralView;

namespace OrderExample;

internal static class OrderLayouts
{
    internal static void Write(string folder)
    {
        var all = Order.StructureFields.Lines.All();
        var schema = Order.StructureSchema.Select(all.UnitPrice, all.Quantity, all.Subtotal);
        var result = schema.Compare(OrderCase.Before(), OrderCase.After());

        var ja = CultureInfo.GetCultureInfo("ja-JP");
        var style = new StructureStyle { UICulture = ja, Culture = ja, PathSeparator = "・", DifferencesOnly = false }
            .WithMember<Line>("UnitPrice", new() { Order = 1 })
            .WithMember<Line>("Quantity", new() { Order = 2, Label = _ => "数量" })
            .WithMember<Line>("Subtotal", new() { Order = 3 });

        var tree = style with { Layout = new StructureLayout.Tree() };
        var flat = style with { Layout = new StructureLayout.Flat() };
        var grouped = style with { Layout = new StructureLayout.Grouped() };
        var wide = style with { Layout = new StructureLayout.Flat(StructureTableShape.Wide) };
        var byLine = style with { Layout = new StructureLayout.Grouped(StructureTableShape.Wide) { Depth = 2 } };
        var vertical = style with { Layout = new StructureLayout.Flat(StructureTableShape.Long) };
        var changes = vertical with { DifferencesOnly = true };

        // Reuse the trees on both sides of the comparison and vary only the layout.
        // 比較結果の左右はどちらも StructureTree。同じ結果に設定だけを替えて渡します。
        var items = new (string Title, string Call, string Markdown, string Html)[]
        {
            ("親子関係をたどる", "result.After.RenderHtml(tree)",
                result.After.RenderMarkdown(tree), result.After.RenderHtml(tree)),
            ("項目の場所を一つの表で見る", "result.After.RenderHtml(flat)",
                result.After.RenderMarkdown(flat), result.After.RenderHtml(flat)),
            ("グループを見出しにする", "result.After.RenderHtml(grouped)",
                result.After.RenderMarkdown(grouped), result.After.RenderHtml(grouped)),
            ("明細ごとに金額を横に並べる", "result.After.RenderHtml(wide)",
                result.After.RenderMarkdown(wide), result.After.RenderHtml(wide)),
            ("明細ごとに表を分ける", "result.After.RenderHtml(byLine)",
                result.After.RenderMarkdown(byLine), result.After.RenderHtml(byLine)),
            ("変更前の値も同じ欄で見る", "result.RenderHtml(wide)",
                result.RenderMarkdown(wide), result.RenderHtml(wide)),
            ("項目を一つずつ縦に並べる", "result.After.RenderHtml(vertical)",
                result.After.RenderMarkdown(vertical), result.After.RenderHtml(vertical)),
            ("変更した4項目だけを確認する", "result.RenderHtml(changes)",
                result.RenderMarkdown(changes), result.RenderHtml(changes))
        };
        const string title = "同じ注文をツリーと表で見る";
        const string summary = "明細 7 は単価が半分に、数量が倍になり、小計は 100 のままです。明細 8 は単価と小計が変わりました。";
        File.WriteAllText(Path.Combine(folder, "tables.md"),
            $"# {title}\n\n{summary}\n\n[表示設定と実行例](OrderLayouts.cs)　｜　[用途から選ぶ](../../docs/display.ja.md#見せ方を切り替える)\n\n" +
            string.Join("\n", items.Select(x => $"## {x.Title}\n\n`{x.Call.Replace("Html", "Markdown")}`\n\n{x.Markdown}")));

        // The application styles the page. The library renders the tables and lists.
        // ページの装飾はアプリ側で行います。表とリストはライブラリが出力した HTML です。
        File.WriteAllText(Path.Combine(folder, "tables.html"), $$"""
            <!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{title}}</title>
            <style>
            body{font:16px/1.75 system-ui,sans-serif;margin:2rem auto;padding:0 1rem;max-width:60rem;color:#193044;background:#f7fafb}
            h1{font-size:1.65rem}h2{font-size:1.1rem;color:#00655b;margin:0}h3{font-size:1rem}
            section{padding:1.35rem;background:white;border:1px solid #d4e1e8;border-radius:12px;margin:1.2rem 0;overflow-x:auto}
            code{display:block;font-size:.92rem;color:#415568;margin:.3rem 0 1.1rem}
            table{border-collapse:collapse;width:100%;white-space:nowrap}th,td{padding:.38rem .8rem;border-bottom:1px solid #dfe8ef;text-align:right}
            th:first-child{text-align:left}thead{background:#e4f4f1}em{font-style:normal;color:#58656f}
            </style><body><h1>{{title}}</h1><p>{{summary}}</p>
            """ + string.Concat(items.Select(x => $"<section><h2>{x.Title}</h2><code>{x.Call}</code>{x.Html}</section>")) +
            "</body></html>\n");
    }
}
