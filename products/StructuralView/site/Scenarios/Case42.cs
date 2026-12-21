// Input: New price for A | A の新価格
// Try: Match codes a and A as the same key. Compare the price in both directions and check the result using the same input trees. | a と A を同じキーとして照合します。前後を入れ替えて価格を比べ、読み取り済みのツリーでも確かめます。
using Immutive.StructuralView;

namespace Scenarios.Case42;

[GenerateStructureSchema("catalog")]
internal sealed record Catalog(Product[] Products);
internal sealed record Product(string Code, int Price);

public static class Example
{
    public static string Run(int input)
    {
        var products = Catalog.StructureFields.Products;
        var schema = Catalog.StructureSchema.WithKey(products.Source, products.Code, StringComparer.OrdinalIgnoreCase);
        var price = schema.GetRepeat(products.Source).ByKey("A").Get(products.Price);
        var selected = schema.Select(price);
        var before = new Catalog([new("a", 100)]);
        var after = new Catalog([new("A", input)]);

        var forward = selected.Compare(before, after).Changes.Single();
        var reverse = selected.Compare(after, before).Changes.Single();
        var again = selected.CompareTrees(selected.Read(before), selected.Read(after)).Changes.Single();
        if (!forward.Path.Equals(reverse.Path) || !forward.Path.Equals(again.Path))
            throw new InvalidOperationException("Expected the same logical price field.");

        // Returning false stops the visitor at the first price change.
        // 最初の価格変更で false を返すと通知が止まります。
        foreach (bool proceed in new[] { false, true })
        {
            var visitor = new PriceVisitor(proceed);
            bool completed = selected.VisitChanges(before, after, visitor);
            if (completed != proceed || !forward.Path.Equals(visitor.Path))
                throw new InvalidOperationException("Unexpected price notification.");
        }

        static string Show(StructureChange change) =>
            $"{change.Path}   {change.Kind}   {change.Before!.Value} → {change.After!.Value}";
        return $"Forward   {Show(forward)}\nReverse   {Show(reverse)}\nTrees     {Show(again)}";
    }

    private sealed class PriceVisitor(bool proceed) : IStructureChangeVisitor
    {
        public StructurePath? Path { get; private set; }

        public bool Modified<T>(in StructureVisitPath path, T before, T after)
        {
            Path = path.ToPath();
            return proceed;
        }

        public bool Structural(StructureChange change) => throw new InvalidOperationException("The keys should match.");
    }
}
