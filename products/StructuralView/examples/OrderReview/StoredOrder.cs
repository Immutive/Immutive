using Immutive.StructuralView;

namespace OrderExample;

[GenerateStructureSchema("orders")]
public sealed record StoredOrder(IReadOnlyList<StoredLine> Lines);

// Keep the ID "price" stable across changes to the label or C# property name.
// price は保存用の ID。単価という表示名や C# の名前を変えても維持する。
public sealed record StoredLine(
    [property: StructureSchemaKey] int Id,
    [property: StructureSchemaMemberId("price"), StructureDisplayName("単価")] decimal UnitPrice,
    [property: StructureSchemaIgnore] decimal InternalCost);
