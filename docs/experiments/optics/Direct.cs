using LegacyOrders;

namespace Optics;

internal static class Direct
{
    public static Focus<Station, int> Slots(Address target)
    {
        int Read(Station x)
        {
            foreach (int id in target.Keys)
                x = x.Children[Unique.Find(x.Children, id, s => s.Id)];
            return x.Slots;
        }
        Station Write(Station x, int value, int depth)
        {
            if (depth == target.Keys.Length) return x with { Slots = value };
            int i = Unique.Find(x.Children, target.Keys[depth], s => s.Id);
            return x with { Children = x.Children.SetItem(i, Write(x.Children[i], value, depth + 1)) };
        }
        return new Focus<Station, int>(Read, (x, n) => Write(x, n, 0)).Under(target.Owner, s => s.Id);
    }

    public static Focus<Folder, int> Quantity(Address target) =>
        Orders(target, order => order.Parcels[Unique.Find(order.Parcels, target.Keys[^1], l => l.Id)].Quantity,
            (order, q) =>
            {
                var rows = order.Parcels;
                int i = Unique.Find(rows, target.Keys[^1], l => l.Id);
                return order.Replace(rows.SetItem(i, new Line(rows[i].Id, rows[i].Price, q)));
            });

    // This wrapper is shared by the direct and the existing external Fields adapter.
    internal static Focus<Folder, int> Orders(Address target, Func<Order, int> get, Func<Order, int, Order> set)
    {
        int Read(Folder x)
        {
            for (int i = 0; i < target.Keys.Length - 1; ++i)
                x = x.Children[Unique.Find(x.Children, target.Keys[i], s => s.Id)];
            return get(x.OrderOf());
        }
        Folder Write(Folder x, int value, int depth)
        {
            if (depth == target.Keys.Length - 1) return x with { Order = set(x.OrderOf(), value) };
            int i = Unique.Find(x.Children, target.Keys[depth], s => s.Id);
            return x with { Children = x.Children.SetItem(i, Write(x.Children[i], value, depth + 1)) };
        }
        return new Focus<Folder, int>(Read, (x, n) => Write(x, n, 0)).Under(target.Owner, s => s.Id);
    }
}
