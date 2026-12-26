using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Immutive.Immutability;
using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.ValueCollections;

namespace BusinessDataManagement;

// Reserved excludes the order being replaced. Quantity is the sum for one product.
[Immutable, GenerateInvariantFactory]
public sealed partial record Allocation
{
    [Range(0, 100)] public int OnHand { get; }
    [Range(0, 100)] public int Reserved { get; }
    [Range(1, 100)] public int Quantity { get; }

    [Invariant(nameof(Reserved), nameof(Quantity), nameof(OnHand), Code = "Stock")]
    private static bool Fits(int reserved, int quantity, int onHand) => reserved + quantity <= onHand;
}

[Immutable]
public sealed record Line([property: StructureSchemaKey] int Id, int Product, int Quantity);

[Immutable, GenerateStructureSchema("order"), GenerateStructureEdits]
public sealed record Draft(string Customer, ImmutableArray<Line> Lines);

[Immutable]
internal sealed record Order(long Id, string Customer, ValueArray<Line> Lines)
{
    internal Draft Edit() => new(Customer, [.. Lines]);
}
