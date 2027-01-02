using System.Collections.Immutable;
using Immutive.StructuralView;

namespace EditingDomain;

// <snippet blazorModel>
[GenerateStructureSchema("shipment"), GenerateStructureEdits]
public sealed record Shipment(DeliveryWindow Window, ImmutableArray<Parcel> Parcels,
    decimal Fee, string? Note);

[StructureDisplayResource(typeof(ShipmentText))]
public sealed record Parcel([property: StructureSchemaKey] int Id, decimal Price,
    [property: System.ComponentModel.DataAnnotations.Range(1, Parcel.MaximumQuantity)] int Quantity)
{
    public const int MaximumQuantity = 999;
    public decimal Total => Subtotal(Price, Quantity) ?? throw new ArgumentException("Parcel subtotal out of range.");

    public static decimal? Subtotal(decimal price, int quantity)
    {
        try { return price * quantity; }
        catch (OverflowException) { return null; }
    }
}
// </snippet>

// Share the ordering rule between the draft and the constructor.
// 編集途中とコンストラクタで同じ前後関係の制約を使う。
[StructureDisplayResource(typeof(ShipmentText))]
public sealed partial class DeliveryWindow
{
    public int Start { get; }
    public int End { get; }
    [StructureRule(nameof(Start), nameof(End), Code = "InvalidRange", ErrorMessage = "Start must precede end.")]
    private static bool Ordered(int start, int end) => start < end;
    public DeliveryWindow(int start) : this(start, checked(start + 1)) { }

    [StructureConstructor]
    public DeliveryWindow(int start, int end)
    {
        if (!Ordered(start, end)) throw new ArgumentOutOfRangeException(nameof(start));
        Start = start;
        End = end;
    }
}

[GenerateStructureSchema("label"), GenerateStructureEdits]
public sealed class Label
{
    private readonly string depot;
    public string Text { get; }
    public Label(string depot, string text) => (this.depot, Text) = (depot, text);
    public string Print() => depot + "/" + Text;

    // Preserve state that the schema intentionally does not expose.
    // スキーマに含めない状態も引き継ぐ。
    [StructureFactory]
    public static Label Replace(Label original, string text) => new(original.depot, text);
}

[GenerateStructureSchema("dispatch"), GenerateStructureEdits]
public sealed record Dispatch(ImmutableArray<Depot> Depots, bool Express = false, string? Carrier = null);

public sealed record Depot([property: StructureSchemaKey] int Id, ImmutableArray<Product> Products);

public sealed record Product([property: StructureSchemaKey] int Id, string Name, decimal Price, int Fee);

public enum Service { Economy, Priority }
[Flags] public enum Handling { None = 0, Fragile = 1, Upright = 2 }

[GenerateStructureSchema("delivery-options"), GenerateStructureEdits]
public sealed record DeliveryOptions(bool Insured, Service Service, DateOnly ShipDate, int? Days,
    Handling Handling);

[GenerateStructureSchema("deliveries"), GenerateStructureEdits]
public sealed record Deliveries(ImmutableArray<Delivery> Orders);

public sealed record Delivery([property: StructureSchemaKey] int Id, int Quantity, Destination ShipTo, decimal Price);
[StructureDisplayResource(typeof(ShipmentText))]
public sealed record Destination(string City, string Site,
    [property: System.ComponentModel.DataAnnotations.Range(1, 99, ErrorMessage = "Choose a floor from 1 to 99.")] int Floor);

public sealed class ShipmentText;

[GenerateStructureSchema("scores"), GenerateStructureEdits]
public sealed record Scores(ImmutableArray<int> Values)
{
    [StructureRule(nameof(Values), ErrorMessage = "Scores must be non-negative.")]
    private static bool NonNegative(ImmutableArray<int> values) => values.All(x => x >= 0);
}

// The UI and headless tests share the same definition. Each row keeps integer milliseconds.
[GenerateStructureSchema("timing"), GenerateStructureEdits]
public sealed record TimingLog(ImmutableArray<SampleTime> Samples, string Note)
{
    public static Immutive.StructuralView.Editing.EditConversions Seconds(
        Immutive.StructuralView.Editing.EditField<int> example) =>
        new Immutive.StructuralView.Editing.EditConversions().Add(example, "s",
            ms => ms / 1000m, seconds => checked((int)(seconds * 1000m)),
            (seconds, culture) => seconds.ToString("0.###", culture));
}

public sealed record SampleTime([property: StructureSchemaKey] int Id, int Milliseconds);
