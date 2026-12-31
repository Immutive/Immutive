using Immutive.StructuralView.Editing;
using LegacyOrders;
using static Optics.Inputs;

namespace Optics;

internal static class Checks
{
    private static int count;

    private static void Must(bool ok)
    {
        ++count;
        if (!ok) throw new Exception($"Failed assertion {count}");
    }

    private static void Throws<E>(Action action) where E : Exception
    {
        try { action(); }
        catch (E) { count++; return; }
        throw new Exception($"Expected {typeof(E).Name}");
    }

    private enum Failure { None, Owner, Missing, Duplicate, Range, Limit }

    // Test harness only. A failed request publishes the exact unmodified root.
    // The product's exception text is not part of a proposed public contract.
    private static (Failure Error, T Root) Apply<T>(Focus<T, int> path, T original, int value, Func<T, bool> accept)
    {
        try
        {
            var candidate = path.Set(original, value);
            return accept(candidate) ? (Failure.None, candidate) : (Failure.Limit, original);
        }
        catch (WrongOwner) { return (Failure.Owner, original); }
        catch (KeyNotFoundException) { return (Failure.Missing, original); }
        catch (AmbiguousRow) { return (Failure.Duplicate, original); }
        catch (InvalidOperationException e) when (e.Message == "Duplicate row key")
        { return (Failure.Duplicate, original); }
        catch (ArgumentOutOfRangeException e) when (e.ParamName == "quantity")
        { return (Failure.Range, original); }
    }

    private static void Deny<T>(Focus<T, int> path, T input, int value, Failure reason, Func<T, bool> accept)
        where T : class
    {
        var (error, output) = Apply(path, input, value, accept);
        Must(error == reason && ReferenceEquals(input, output));
    }

    // This oracle uses the known position in a controlled permutation. It never
    // looks up an ID and does not call the path being checked to inspect the result.
    internal static void Check(Station old, Station next, int depth, int pos, int value)
    {
        for (int i = 0; i < depth; ++i)
        {
            Must(old.Id == next.Id && old.Slots == next.Slots && old.Name == next.Name);
            Must(next.Children.Length == 2 && ReferenceEquals(old.Children[1 - pos], next.Children[1 - pos]));
            old = old.Children[pos];
            next = next.Children[pos];
        }
        Must(old.Id == Leaf && next.Id == Leaf && old.Slots == 3 && next.Slots == value &&
            old.Name == next.Name && next.Children.IsEmpty);
    }

    internal static void Check(Folder old, Folder next, int depth, int pos, int value)
    {
        for (int i = 1; i < depth; ++i)
        {
            Must(old.Id == next.Id && old.Name == next.Name && next.Order == null);
            Must(next.Children.Length == 2 && ReferenceEquals(old.Children[1 - pos], next.Children[1 - pos]));
            old = old.Children[pos];
            next = next.Children[pos];
        }
        var a = old.OrderOf();
        var b = next.OrderOf();
        Must(old.Id == next.Id && old.Name == next.Name && a.ShippingLabel() == "depot C" &&
            b.ShippingLabel() == a.ShippingLabel() && b.Parcels.Length == 2);
        Must(ReferenceEquals(a.Parcels[1-pos], b.Parcels[1-pos]) && a.Parcels[pos].Quantity == 3);
        Must(b.Parcels[pos].Id == Leaf && b.Parcels[pos].Quantity == value && b.Parcels[pos].Price == 12.5m);
    }

    public static void Run()
    {
        Must(!typeof(Order).Assembly.GetReferencedAssemblies().Any(x => x.Name!.StartsWith("Immutive.")));
        foreach (int depth in new[] { 1, 3, 10 })
        {
            var target = Target(depth);
            foreach (var method in Program.Stations)
            {
                var path = method.Build(target);
                foreach (int pos in new[] { 0, 1 })
                {
                    var root = Stations(depth, pos == 1);
                    Must(path.Get(root) == 3);
                    Deny(path, root with { Id = Root + 1 }, 4, Failure.Owner, Accept);
                    Deny(path, root, 5, Failure.Limit, Accept);
                    Deny(path, root, 0, Failure.Limit, Accept);
                    var (status, next) = Apply(path, root, 4, Accept);
                    Must(status == Failure.None && path.Get(next) == 4);
                    Check(root, next, depth, pos, 4);
                }
                var source = Stations(depth, false);
                var deleted = source with { Children = [source.Children[1]] };
                Throws<KeyNotFoundException>(() => path.Get(deleted));
                Deny(path, deleted, 4, Failure.Missing, Accept);
                Deny(path, source with { Children = [source.Children[0], source.Children[0]] }, 4, Failure.Duplicate, Accept);
                var retry = method.Build(target with { Keys = target.Keys.SetItem(0, Other) });
                Must(Apply(retry, deleted, 4, Accept).Error == Failure.None && deleted.Children.Length == 1);
            }
            foreach (var method in Program.Orders)
            {
                var path = method.Build(target);
                foreach (int pos in new[] { 0, 1 })
                {
                    var root = Orders(depth, pos == 1);
                    Must(path.Get(root) == 3);
                    Deny(path, root with { Id = Root + 1 }, 4, Failure.Owner, Accept);
                    Deny(path, root, 5, Failure.Limit, Accept);
                    Deny(path, root, 0, Failure.Range, Accept);
                    var (status, next) = Apply(path, root, 4, Accept);
                    Must(status == Failure.None && path.Get(next) == 4);
                    Check(root, next, depth, pos, 4);
                }
                var source = Orders(depth, false);
                var deleted = depth == 1 ? source with { Order = source.OrderOf().Replace([source.OrderOf().Parcels[1]]) }
                    : source with { Children = [source.Children[1]] };
                var duplicate = depth == 1 ? source with { Order = source.OrderOf().Replace([source.OrderOf().Parcels[0], source.OrderOf().Parcels[0]]) }
                    : source with { Children = [source.Children[0], source.Children[0]] };
                Throws<KeyNotFoundException>(() => path.Get(deleted));
                Deny(path, deleted, 4, Failure.Missing, Accept);
                Deny(path, duplicate, 4, Failure.Duplicate, Accept);
                var retry = method.Build(target with { Keys = target.Keys.SetItem(0, Other) });
                Must(Apply(retry, deleted, 4, Accept).Error == Failure.None);
            }
        }
        Counterexamples();
        Console.Error.WriteLine($"checks={count} owner/reorder/delete/reselect/duplicate/constructor/limit/sharing=pass");
    }

    private static void Counterexamples()
    {
        var root = Stations(3, true);
        Must(root.Children[0].Id != Parent && root.Children[0].Name == root.Children[1].Name);
        var branch = root.Children[0].Children[0];
        var unbound = Station.StructureSchema.BeginEdit(branch);
        unbound.Fields.Children.ByKey(Leaf).Slots.Set(4);
        Must(unbound.TryBuild(out var wrong, out _) && wrong.Id == Other && wrong.Children[1].Slots == 4);

        var folders = Orders(3, true);
        var other = folders.Children[0].Children[0];
        var unboundOrder = Fields.Adapter.Begin(other.OrderOf());
        unboundOrder.Fields.ByKey(Leaf).Quantity.Set(4);
        Must(other.Id == Other && unboundOrder.TryBuild(out var unexpected, out _) &&
            unexpected.Parcels[1].Quantity == 4);
        Must(folders.Children[0].Name == folders.Children[1].Name &&
            folders.Children[1].Id == Parent && folders.Children[0].Id == Other);

        // Delete the leaf, keeping both ancestor IDs. The other branch still has the target ID.
        var parent = root.Children[1];
        var row = parent.Children[1];
        var shortRow = row with { Children = [row.Children[0]] };
        var altered = parent with { Children = parent.Children.SetItem(1, shortRow) };
        var changed = root with { Children = root.Children.SetItem(1, altered) };
        var target = Target(3);
        var redirect = target with { Keys = target.Keys.SetItem(2, Other) };
        foreach (var method in Program.Stations)
        {
            Deny(method.Build(target), changed, 4, Failure.Missing, Accept);
            var (status, result) = Apply(method.Build(redirect), changed, 4, Accept);
            Must(status == Failure.None && result.Children[1].Children[1].Children[0].Slots == 4 &&
                shortRow.Children[0].Slots == 2 && ReferenceEquals(changed.Children[0], result.Children[0]));
        }
        var outer = folders.Children[1];
        var inner = outer.Children[1];
        var single = inner.OrderOf().Replace([inner.OrderOf().Parcels[0]]);
        var trimmed = outer with { Children = outer.Children.SetItem(1, inner with { Order = single }) };
        var updated = folders with { Children = folders.Children.SetItem(1, trimmed) };
        foreach (var method in Program.Orders)
        {
            Deny(method.Build(target), updated, 4, Failure.Missing, Accept);
            var (status, result) = Apply(method.Build(redirect), updated, 4, Accept);
            Must(status == Failure.None && result.Children[1].Children[1].OrderOf().Parcels[0].Quantity == 4 &&
                single.Parcels[0].Quantity == 2 && ReferenceEquals(updated.Children[0], result.Children[0]));
        }

        var edit = Station.StructureSchema.BeginEdit(root);
        var parents = edit.Fields.Children;
        var stale = parents.ByKey(Parent).Children.ByKey(Parent).Children.ByKey(Leaf).Slots;
        parents.Remove(Parent);
        Throws<InvalidOperationException>(() => stale.Set(4));
        parents.Revert(Parent);
        parents.ByKey(Parent).Children.ByKey(Parent).Children.ByKey(Leaf).Slots.Set(4);
        Must(edit.TryBuild(out var fixedRoot, out _));
        Check(root, fixedRoot, 3, 1, 4);

        var one = Orders(1, false).OrderOf();
        var active = Fields.Adapter.Begin(one);
        var cell = active.Fields.ByKey(Leaf).Quantity;
        active.Fields.Remove(Leaf);
        Throws<InvalidOperationException>(() => cell.Set(4));
        active.Fields.Revert(Leaf);
        active.Fields.ByKey(Leaf).Quantity.Set(4);
        Must(active.TryBuild(out var fixedOrder, out _) && fixedOrder.Parcels[0].Quantity == 4);
        Must(one.Parcels[0].Quantity == 3 && fixedOrder.ShippingLabel() == "depot C");

        // A deleted ID reused for a different entity is invisible to a key path.
        var replacement = Stations(1, false);
        var reused = replacement with { Children = [replacement.Children[0] with { Name = "different" }] };
        foreach (var method in Program.Stations)
            Must(method.Build(Target(1)).Set(reused, 4).Children[0].Slots == 4);
        var shipment = Orders(1, false) with { Order = new Order("other depot", [new Line(Leaf, 42m, 1)]) };
        foreach (var method in Program.Orders)
            Must(method.Build(Target(1)).Set(shipment, 4).OrderOf().Parcels[0].Quantity == 4);
        Console.Error.WriteLine("position-error/wrong-parent-with-child-only/reused-ID=reproduced stale-fields/revert=pass");
    }
}
