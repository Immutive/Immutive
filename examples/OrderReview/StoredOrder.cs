using Immutive.StructuralView;

namespace OrderExample;

[GenerateStructureSchema("orders")]
public sealed record StoredOrder(IReadOnlyList<StoredLine> Lines);

public sealed record StoredLine(
    [property: StructureSchemaKey] int Id,
    [property: StructureSchemaMemberId("price"), StructureDisplayName("単価")] decimal UnitPrice,
    [property: StructureSchemaIgnore] decimal InternalCost);
