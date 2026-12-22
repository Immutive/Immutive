using Immutive.StructuralView;

namespace OrderExample;

internal static class ParcelLabels;

[StructureDisplayResource(typeof(ParcelLabels), KeyPattern = "{Type}_{Id}")]
internal class Shipment
{
    [StructureSchemaMemberId("n")]
    public int Id { get; init; }
}

[StructureDisplayResource(typeof(ParcelLabels))]
internal sealed record ParcelBox<T>(T Item);

[Flags, StructureDisplayResource(typeof(ParcelLabels))]
internal enum DeliveryMode { Express = 1, Insured = 2 }

[GenerateStructureSchema("parcel"), StructureDisplayResource(typeof(ParcelLabels))]
internal sealed class Parcel : Shipment
{
    public ParcelBox<int> Quantity { get; init; } = new(1);
    public ParcelBox<string> Product { get; init; } = new("Tea");
    public decimal Total { get; init; }
    public decimal Charge;
    public DeliveryMode Options { get; init; }
}
