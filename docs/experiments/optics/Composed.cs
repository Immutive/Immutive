using LegacyOrders;

namespace Optics;

internal static class Composed
{
    public static Focus<Station, int> Slots(Address target)
    {
        var path = new Focus<Station, int>(s => s.Slots, (s, x) => s with { Slots = x });
        for (int i = target.Keys.Length - 1; i >= 0; --i)
            path = path.ByKey<Station>(target.Keys[i], s => s.Children, c => c.Id,
                (s, rows) => s with { Children = rows });
        return path.Under(target.Owner, s => s.Id);
    }

    public static Focus<Folder, int> Quantity(Address target)
    {
        var line = new Focus<Line, int>(x => x.Quantity, (x, q) => new Line(x.Id, x.Price, q));
        var order = line.ByKey<Order>(target.Keys[^1], o => o.Parcels, x => x.Id, (o, rows) => o.Replace(rows));
        var path = order.Inside<Folder>(x => x.OrderOf(), (x, value) => x with { Order = value });
        for (int i = target.Keys.Length - 2; i >= 0; --i)
            path = path.ByKey<Folder>(target.Keys[i], f => f.Children, c => c.Id,
                (f, rows) => f with { Children = rows });
        return path.Under(target.Owner, f => f.Id);
    }
}
