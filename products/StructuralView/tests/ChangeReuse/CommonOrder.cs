using Immutive.StructuralView;

internal static class CommonOrder
{
    private sealed record ImportedLine(string Code, int PriceInCents);
    private sealed record QuoteLine(string Item, decimal Price);
    private sealed record Amount(string Id, decimal Price);
    private sealed record Invoice(Amount[] Items);

    internal static void Check()
    {
        // 取り込みデータの整数はセント。見積りは同じ通貨の小数表記。
        // The import uses whole cents. The quote expresses the same currency in decimal units.
        ImportedLine[] imported = [new("A", 1250), new("B", 400), new("C", 600)];
        QuoteLine[] quoted = [new("a", 12.50m), new("b", 4.75m), new("d", 6m)];

        var before = new Invoice(imported.Select(x => new Amount(x.Code, x.PriceInCents / 100m)).ToArray());
        var after = new Invoice(quoted.Select(x => new Amount(x.Item, x.Price)).ToArray());
        var amounts = StructureSchema.Define<Amount>("amount", b => b.Scalar("Price", x => x.Price));
        var invoice = StructureSchema.Define<Invoice>("invoice", b =>
            b.Repeat("Items", x => x.Items, x => x.Id, amounts,
                StringComparer.OrdinalIgnoreCase, policyId: "item-code-ignore-case"));

        var original = invoice.Read(before);
        var revised = invoice.Read(after);
        var differences = invoice.CompareTrees(original, revised).Changes.ToArray();
        var price = differences.Single(c => c.Kind == StructureChangeKind.Modified);
        var added = differences.Single(c => c.Kind == StructureChangeKind.Added);
        var removed = differences.Single(c => c.Kind == StructureChangeKind.Removed);
        if (differences.Length != 3 || price.Before!.Path[1].Key is not "B" || price.After!.Path[1].Key is not "b"
            || price.Before.Value is not 4m || price.After.Value is not 4.75m
            || added.After!.Path[1].Key is not "d" || added.AfterIndex != 2
            || removed.Before!.Path[1].Key is not "C" || removed.BeforeIndex != 2)
            throw new InvalidOperationException("共通の単位と照合規則で比較できません。");
    }
}
