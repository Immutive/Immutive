using Immutive.StructuralView;

[GenerateStructureSchema("trial")]
public sealed record Order(Line[] Lines);
public sealed record Line([property: StructureSchemaKey] int Id, decimal? UnitPrice);

public static class Review
{
    public static string Save(int id) =>
        Order.StructureSchema.Select(Order.StructureFields.Lines.ByKey(id).UnitPrice).SaveSelection();

    public static (int Count, decimal? Price, StructureValueStatus Status) Read(string saved, Order before, Order after)
    {
        var comparison = Order.StructureSchema.RestoreSelection(saved).Compare(before, after);
        var price = comparison.After.Values.Single();
        return (comparison.Changes.Count(), (decimal?)price.Value, price.Status);
    }
}
