using Immutive.StructuralView.Editing;
using LegacyOrders;
using ReflectionEditing;

namespace Optics;

internal static class Fields
{
    public static readonly OrderEditor Adapter = new((order, rows) => order.Replace(rows));

    public static Focus<Station, int> Slots(Address target)
    {
        EditField<int> Select(StationEditSession edit)
        {
            var row = edit.Fields;
            foreach (int key in target.Keys) row = row.Children.ByKey(key);
            return row.Slots;
        }
        Station Write(Station x, int value)
        {
            var edit = Station.StructureSchema.BeginEdit(x, validation: false);
            Select(edit).Set(value);
            return edit.TryBuild(out var result, out _) ? result : throw new InvalidOperationException();
        }
        return new Focus<Station, int>(x =>
            Select(Station.StructureSchema.BeginEdit(x, validation: false)).Value, Write)
            .Under(target.Owner, s => s.Id);
    }

    public static Focus<Folder, int> Quantity(Address target)
    {
        Order Write(Order original, int value)
        {
            var edit = Adapter.Begin(original);
            edit.Fields.ByKey(target.Keys[^1]).Quantity.Set(value);
            if (edit.TryBuild(out var result, out var error, ex => ex is ArgumentOutOfRangeException))
                return result;
            throw error ?? new InvalidOperationException();
        }
        return Direct.Orders(target,
            o => Adapter.Begin(o).Fields.ByKey(target.Keys[^1]).Quantity.Value, Write);
    }
}
