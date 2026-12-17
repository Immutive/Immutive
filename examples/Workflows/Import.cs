using System.Collections.Immutable;
using Immutive.StructuralView;

namespace Workflows;

internal static class Import
{
    // The supplier's existing model treats an offer as one value, keyed by SKU.
    // 仕入先の既存モデルは商品コードをキーに、販売条件を一つの値として扱う。
    [StructureSchemaScalar]
    private sealed record Offer(
        [property: StructureSchemaKey] string Sku,
        string Market,
        [property: StructureSchemaMemberId("unit-price")] Price UnitPrice);

    private readonly record struct Price(decimal Amount, string Currency);

    private sealed record Feed(
        [property: StructureSchemaIgnore] int Revision,
        string SourceFile,
        ImmutableArray<Offer> Catalogue,
        ImmutableArray<Offer> Regional,
        ImmutableArray<Offer> Carousel);

    private static readonly StructureSchema<Feed> Audit = StructureSchema.From<Feed>("storefront", rules =>
    {
        // Compare published amounts to the cent, keeping the currency and the unrounded input.
        // 通貨と元の値を保持し、掲載額はセント単位で比較する。
        static Price Published(Price price) =>
            price with { Amount = Math.Round(price.Amount, 2, MidpointRounding.AwayFromZero) };
        rules.For<Price>().AsScalar().Equality(EqualityComparer<Price>.Create(
            (a, b) => Published(a) == Published(b), p => Published(p).GetHashCode()), "cent/v1");

        // A carousel slot tracks the product at that position. Price edits belong to the catalogue.
        // カルーセルは掲載位置ごとに商品を照合する。価格の変更は商品一覧で確認する。
        var sku = StringComparer.OrdinalIgnoreCase;
        var offer = rules.For<Offer>();
        offer.Positional().Equality(EqualityComparer<Offer>.Create(
            (a, b) => sku.Equals(a?.Sku, b?.Sku), item => sku.GetHashCode(item.Sku)), "slot-sku/v1");
        var feed = rules.For<Feed>();
        feed.Member(x => x.Revision).Include();
        feed.Member(x => x.SourceFile).Ignore();

        // Infer the element type from each immutable array. Expand only these two lists.
        // 配列の宣言から要素型を推論する。商品の内訳は次の二つの一覧で調べる。
        static StructureElementRules<Feed, T> Details<T>(StructureMemberRules<Feed, ImmutableArray<T>> list) =>
            list.Elements<T>().AsStructure();

        // Match products first. Then ignore case-only edits to the SKU field on matched products.
        // 先に商品を照合する。対応した商品では、コードの大文字・小文字だけの違いを変更に含めない。
        Details(feed.Member(x => x.Catalogue)).KeyMember(x => x.Sku, sku, "sku/v1");
        Details(feed.Member(x => x.Regional)).KeyBy(x => (x.Sku.ToUpperInvariant(), x.Market), policyId: "sku-market/v1");
        offer.Member(x => x.Sku).Equality(sku, "sku/v1");
    });

    public static string Run(int input)
    {
        var a = new Offer("a", "US", new(100m, "USD"));
        var b = new Offer("B", "US", new(12.001m, "USD"));
        var canada = new Offer("A", "CA", new(120m, "CAD"));
        var before = new Feed(7, "original.csv", [a, b], [a, canada], [a, b]);
        var sale = a with { Sku = "A", UnitPrice = new(input, "USD") };
        var after = new Feed(8, "import.csv",
            [sale, b with { UnitPrice = new(12.002m, "USD") }], [sale, canada], [sale, sale]);

        // The same product can occupy two slots. Only the second slot changed product.
        // 同じ商品を 2 枠に掲載できる。商品が入れ替わったのは 2 枠目だけ。
        var changes = Audit.Compare(before, after).Changes.ToArray();
        var revision = changes.Single(c => c.Path[0].MemberId == nameof(Feed.Revision));
        var price = changes.Single(c => c.Path[0].MemberId == nameof(Feed.Catalogue));
        var regional = changes.Single(c => c.Path[0].MemberId == nameof(Feed.Regional));
        var slot = changes.Single(c => c.Path[0].MemberId == nameof(Feed.Carousel));
        if (changes.Length != 4 || revision.After?.Value is not int version || version != after.Revision ||
            price.Path[1].Key is not string code || !StringComparer.OrdinalIgnoreCase.Equals(code, sale.Sku) ||
            regional.Path[1].Key is not ("A", "US") ||
            price.Path.LastSegment?.MemberId != "unit-price" || price.After?.Value is not Price current ||
            current != sale.UnitPrice || regional.After?.Value is not Price local || local != current ||
            slot.Path[1].Index != 1 || slot.Before?.Value is not Offer old || slot.After?.Value is not Offer next ||
            old.Sku != "B" || next.Sku != "A")
            throw new InvalidOperationException("Expected the revision, two prices and one carousel substitution.");

        return $"Revision {version}, {sale.Market} price {current.Amount} {current.Currency}, slot 2 {old.Sku} → {next.Sku}";
    }
}
