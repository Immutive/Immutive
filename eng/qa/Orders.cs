namespace Immutive.StructuralView.Checks;

[GenerateStructureSchema("order")]
public sealed record Order(Line[] Lines)
{
    internal static Order Create(IEnumerable<int> keys, int offset = 0)
        => new(keys.Select(k => new Line(k, k + offset)).ToArray());

    internal static IEnumerable<StructureSchema<Order>> Schemas()
    {
        yield return Order.StructureSchema;
        yield return Immutive.StructuralView.StructureSchema.From<Order>("order");
        var item = Immutive.StructuralView.StructureSchema.Define<Line>("line", x =>
        {
            x.Scalar("Id", l => l.Id);
            x.Scalar("Price", l => l.Price);
        });
        yield return Immutive.StructuralView.StructureSchema.Define<Order>("order",
            x => x.Repeat("Lines", o => o.Lines, l => l.Id, item));
    }

    internal static StructureStyle Visible(int total, int mask)
        => new()
        {
            HiddenPaths = Enumerable.Range(0, total).Where(k => (mask & 1 << k) == 0)
                .Select(k => StructurePath.Root.AppendMember("Lines").AppendKey(k)).ToArray()
        };
}

public sealed record Line([property: StructureSchemaKey] int Id, int Price);
