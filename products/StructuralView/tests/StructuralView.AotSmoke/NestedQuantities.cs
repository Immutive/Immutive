using Immutive.StructuralView;

[GenerateStructureSchema("stock")]
internal sealed record NestedQuantities(int[][] Amounts, Quantity[] Fees)
{
    internal static void Check()
    {
        var fields = NestedQuantities.StructureFields;
        var source = NestedQuantities.StructureSchema;
        var selected = source.Select(fields.Amounts.ByIndex(0).ByIndex(0), fields.Fees.All().Amount);
        var restored = source.RestoreSelection(selected.SaveSelection());
        var result = restored.Compare(new([[1]], [new(FeeType.Additional, 1)]), new([[2]], [new(FeeType.Additional, 2)]));
        if (result.Changes.Count() != 2 || !result.RenderMarkdown().Contains("追加料金", StringComparison.Ordinal))
            throw new InvalidOperationException("入れ子の数量と表示にだけ使うキーの名前を確認してください。");
    }
}

internal enum FeeType { [StructureDisplayName("追加料金")] Additional }
internal sealed record Quantity([property: StructureSchemaKey, StructureSchemaIgnore] FeeType Kind, int Amount);
