using System.Globalization;
using Immutive.StructuralView;

namespace Workflows;

internal static class Restock
{
    private const int CaseSize = 6;
    private sealed record Scan(string Sku, int Count);
    private sealed record Bin(int Units);
    private sealed record Product(Bin Shelf);
    private sealed record Stock(Dictionary<string, Product> Products, HashSet<string> Ready);

    public static string Run(int input)
    {
        var bin = StructureSchema.Define<Bin>("bin", b =>
            b.Scalar("Units", x => x.Units, _ => "On hand"));
        var product = StructureSchema.Define<Product>("product", b =>
            b.Group("Shelf", x => x.Shelf, bin, _ => "Picking shelf"));

        // Prepare the report heading before any shelf has been scanned.
        // 棚の読み取り前に、数量を表示する見出しを定義から取得する。
        var ui = CultureInfo.GetCultureInfo("en-US");
        var units = product.GetField<int>("Shelf", "Units").Info;
        var shelf = product.GetParent(units);
        if (shelf is not { Kind: StructureFieldKind.Group })
            throw new InvalidOperationException("The quantity needs a shelf.");
        string heading = shelf.GetDisplayName(ui);

        // Match scans by SKU. A product can ship by the case once six units are available.
        // 読み取り順が変わっても商品コードで照合する。6 個そろった商品は箱で出荷できる。
        var stock = StructureSchema.Define<Stock>("stock", b =>
        {
            b.Dictionary<Dictionary<string, Product>, string, Product>("Products", x => x.Products, product);
            b.SetValues<HashSet<string>, string>("Ready", x => x.Ready);
        });
        var scans = stock.MapSource<Scan[]>(rows => new Stock(
            rows.ToDictionary(x => x.Sku, x => new Product(new Bin(x.Count))),
            rows.Where(x => x.Count >= CaseSize).Select(x => x.Sku).ToHashSet()));

        Scan[] opening = [new("Coffee", 2), new("Tea", 0)];
        Scan[] noon = [new("Coffee", 8), new("Tea", 0)];
        Scan[] closing = [new("Tea", input), new("Coffee", 8)];

        // Sum the day's receipts in one pass. Keep the afternoon comparison for the detailed report.
        // 一日分の入庫は一度の走査で集計し、午後の入庫は比較結果から詳細をたどる。
        var day = new Receipts();
        if (!scans.VisitChanges(opening, closing, ref day) || day.Units != 6 + input)
            throw new InvalidOperationException("The daily receipts do not balance.");

        var afternoon = scans.Compare(noon, closing);
        var products = afternoon.After.Root.Children.Single(n => n.Path[^1].MemberId == "Products");
        var tea = products.Children.Single(n => n.Path[^1].Key is "Tea");
        var count = tea.EnumerateScalars().Single(n => n.Path[^1].MemberId == units.MemberId);
        if (tea.Kind != StructureNodeKind.Group || !Equals(count.Value, input))
            throw new InvalidOperationException("Check the tea shelf.");

        var report = afternoon.ForDisplay(new StructureStyle { Culture = ui, UICulture = ui });
        var previous = report.Before.Values.Single(n => n.ChangeKind == StructureChangeKind.Modified);
        var added = report.After.Values.SingleOrDefault(n => n.ChangeKind == StructureChangeKind.Added);
        string label = count.GetDisplayName(ui);
        var markdown = report.RenderMarkdown(new StructureLayout.Tree());
        if (!previous.GetSourcePath().Equals(count.Path) || added?.Text != (input >= CaseSize ? "Tea" : null) ||
            day.NewProductsReady != (added is null ? 1 : 2) ||
            !markdown.Contains(heading) || !markdown.Contains(label))
            throw new InvalidOperationException("Check the shelf report and full cases.");

        string status = added is null ? $"need {CaseSize - input} more" : "case ready";
        return $"{heading} · Tea · {label} {previous.Text} → {count.Value}, {status} " +
            $"| Today +{day.Units} units, SKUs ready {day.NewProductsReady}";
    }

    private struct Receipts : IStructureChangeVisitor
    {
        public int Units;
        public int NewProductsReady;

        public bool Modified<T>(in StructureVisitPath path, T before, T after)
        {
            if (before is not int oldCount || after is not int newCount || oldCount > newCount) return false;
            Units += newCount - oldCount;
            return true;
        }

        public bool Structural(StructureChange change)
        {
            if (change.Kind != StructureChangeKind.Added || change.Path[0].MemberId != "Ready") return false;
            NewProductsReady++;
            return true;
        }
    }
}
