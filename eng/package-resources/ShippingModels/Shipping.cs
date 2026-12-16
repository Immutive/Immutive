using Immutive.StructuralView;

[assembly: StructureDisplayResource(typeof(ShippingModels.Labels))]

namespace ShippingModels;

public static class Labels;
public sealed record Shipment(int Quantity, Service Method);
public enum Service { Standard, Express }
