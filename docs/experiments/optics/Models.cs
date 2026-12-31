using System.Collections.Immutable;
using Immutive.StructuralView;
using LegacyOrders;

namespace Optics;

[GenerateStructureSchema("capacity"), GenerateStructureEdits]
internal sealed record Station([property: StructureSchemaKey] int Id, string Name,
    int Slots, ImmutableArray<Station> Children);

// The application owns the stable identities of folders and orders.
// Order itself deliberately has no public depot field or StructuralView reference.
internal sealed record Folder(int Id, string Name, ImmutableArray<Folder> Children, Order? Order);

internal readonly record struct Address(int Owner, ImmutableArray<int> Keys);

internal static class Required
{
    public static Order OrderOf(this Folder x) => x.Order ?? throw new KeyNotFoundException();
}
