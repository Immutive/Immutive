using EditingDomain;
using Immutive.StructuralView.Editing;

// Measurement baseline only. The application should use the generated bindings.
// 記述量を比較するための手書き版。アプリでは生成した型を使う。
internal sealed class ManualShipment(EditScope<Shipment> scope) : IEditFields
{
    internal static EditSession<Shipment, ManualShipment> Begin(Shipment original)
    {
        var schema = Shipment.StructureSchema;
        var session = new EditSession<Shipment, ManualShipment>(schema, schema, original,
            root => new(root), root => new ManualShipment(root).Build());
        session.EnableValidation();
        return session;
    }

    internal EditField<decimal> Fee => scope.Field(0, nameof(Shipment.Fee), scope.Original.Fee);
    internal EditField<string?> Note => scope.Field(1, nameof(Shipment.Note), scope.Original.Note);
    internal EditRows<int, Parcel, Row> Parcels => scope.Rows<int, Parcel, Row>(
        2, nameof(Shipment.Parcels), scope.Original.Parcels, p => p.Id, row => new(row), row => new Row(row).Build(),
        (0, nameof(Parcel.Id)));
    internal Interval Window => new(scope.Group(3, nameof(Shipment.Window), scope.Original.Window));

    public void Visit(IEditVisitor visitor)
    {
        if (scope.Describe(0, nameof(Shipment.Fee)) is { } fee) visitor.Field(fee, Fee, false);
        if (scope.Describe(1, nameof(Shipment.Note)) is { } note) visitor.Field(note, Note, true);
        if (scope.Describe(2, nameof(Shipment.Parcels)) is { } rows) visitor.Table(rows, Parcels, true);
        if (scope.Describe(3, nameof(Shipment.Window)) is { } window) visitor.Group(window, Window);
    }

    private Shipment Build() => !scope.HasChanges ? scope.Original :
        new(Window.Build(), Parcels.HasChanges ? [.. Parcels.Build()] : scope.Original.Parcels,
            Fee.Value, Note.Value);

    internal sealed class Interval(EditScope<DeliveryWindow> group) : IEditFields
    {
        internal EditField<int> End => group.Field(0, nameof(DeliveryWindow.End), group.Original.End);
        internal EditField<int> Start => group.Field(1, nameof(DeliveryWindow.Start), group.Original.Start);

        public void Visit(IEditVisitor visitor)
        {
            if (group.Describe(0, nameof(DeliveryWindow.End)) is { } end) visitor.Field(end, End, false);
            if (group.Describe(1, nameof(DeliveryWindow.Start)) is { } start) visitor.Field(start, Start, false);
        }

        internal DeliveryWindow Build() => group.HasChanges ? new(Start.Value, End.Value) : group.Original;
    }

    internal sealed class Row(EditScope<Parcel> row) : IEditFields
    {
        internal EditField<decimal> Price => row.Field(1, nameof(Parcel.Price), row.Original.Price);
        internal EditField<int> Quantity => row.Field(2, nameof(Parcel.Quantity), row.Original.Quantity);

        public void Visit(IEditVisitor visitor)
        {
            if (row.Describe(0, nameof(Parcel.Id)) is { } id) visitor.Display(id, () => row.Original.Id);
            if (row.Describe(1, nameof(Parcel.Price)) is { } price) visitor.Field(price, Price, false);
            if (row.Describe(2, nameof(Parcel.Quantity)) is { } quantity) visitor.Field(quantity, Quantity, false);
            if (row.Describe(3, nameof(Parcel.Total)) is { } total) visitor.Display(total, () => Build().Total);
        }

        internal Parcel Build() => row.HasChanges ? new(row.Original.Id, Price.Value, Quantity.Value) : row.Original;
    }
}
