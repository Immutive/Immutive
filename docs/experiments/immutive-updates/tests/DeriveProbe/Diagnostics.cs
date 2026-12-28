// Positive control: renamed members, reversed rule order and the global namespace.
internal readonly record struct Parcel(int Mass, int Arrival);
internal readonly record struct Load(int Capacity, Shared<Parcel> Items, Shared<Parcel> Spare);
internal readonly record struct Route(int Deadline, Shared<Load> Loads, Shared<Load> Extra);

[Derive]
internal static partial class Allowed
{
    public static bool InTime(Route r) => r.Loads.All(l => l.Items.All(p => p.Arrival <= r.Deadline));
    public static bool Fits(Route r) => r.Loads.All(l => l.Items.Sum(p => (long)p.Mass) <= l.Capacity);
}

internal static class Consumer
{
    public static void Main()
    {
        var items = Shared<Parcel>.Create(2, j => new Parcel(j + 1, j + 1));
        var empty = Shared<Parcel>.Create(0, j => default);
        var loads = Shared<Load>.Create(1, i => new Load(3, items, empty));
        var route = new Route(2, loads, Shared<Load>.Create(0, i => default));
        var first = Allowed.Capture(route);
        var compact = Allowed.CaptureCompact(route);
        var heavy = route with { Loads = loads.SetItem(0, loads[0] with { Capacity = 2 }) };
        if (!first.Valid || first.Update(route with { Deadline = 1 }).Valid || first.Update(heavy).Valid)
            throw new InvalidOperationException("Renamed input or swapped rule order was not bound.");
        if (!compact.Valid || compact.Update(route with { Deadline = 1 }).Valid || compact.Update(heavy).Valid)
            throw new InvalidOperationException("Compact delivery rules were not bound.");
        Console.WriteLine("PASS  delivery rules with different type/field names and swapped declaration order");
    }
}

#if CHECK_DIAGNOSTICS
[Derive]
internal static partial class StrictBoundary
{
    public static bool Fits(Route r) => r.Loads.All(l => l.Items.Sum(p => (long)p.Mass) <= l.Capacity);
    public static bool InTime(Route r) => r.Loads.All(l => l.Items.All(p => p.Arrival < r.Deadline)); // DEP001
}

[Derive]
internal static partial class NarrowSum
{
    public static bool Fits(Route r) => r.Loads.All(l => l.Items.Sum(p => p.Mass) <= l.Capacity); // DEP001
    public static bool InTime(Route r) => r.Loads.All(l => l.Items.All(p => p.Arrival <= r.Deadline));
}

[Derive]
internal static partial class ImpureSelector
{
    public static bool Fits(Route r) => r.Loads.All(l => l.Items.Sum(p => (long)Environment.TickCount) <= l.Capacity); // DEP001
    public static bool InTime(Route r) => r.Loads.All(l => l.Items.All(p => p.Arrival <= r.Deadline));
}

[Derive]
internal static partial class IgnoredParcel
{
    public static bool Fits(Route r) => r.Loads.All(l => l.Items.Sum(p => (long)l.Capacity) <= l.Capacity); // DEP001
    public static bool InTime(Route r) => r.Loads.All(l => l.Items.All(p => p.Arrival <= r.Deadline));
}

[Derive]
internal static partial class WrongBound
{
    public static bool Fits(Route r) => r.Loads.All(l => l.Items.Sum(p => (long)p.Mass) <= l.Capacity);
    public static bool InTime(Route r) => r.Loads.All(l => l.Items.All(p => p.Arrival <= l.Capacity)); // DEP001
}

[Derive] internal static partial class DifferentLoads // DEP001
{
    public static bool Fits(Route r) => r.Loads.All(l => l.Items.Sum(p => (long)p.Mass) <= l.Capacity);
    public static bool InTime(Route r) => r.Extra.All(l => l.Items.All(p => p.Arrival <= r.Deadline));
}

[Derive] internal static partial class DifferentParcels // DEP001
{
    public static bool Fits(Route r) => r.Loads.All(l => l.Items.Sum(p => (long)p.Mass) <= l.Capacity);
    public static bool InTime(Route r) => r.Loads.All(l => l.Spare.All(p => p.Arrival <= r.Deadline));
}

internal readonly record struct ClockRoute(Shared<Load> Loads)
{
    public int Deadline => Environment.TickCount;
}

[Derive]
internal static partial class CustomGetter
{
    public static bool InTime(ClockRoute r) => r.Loads.All(l => l.Items.All(p => p.Arrival <= r.Deadline)); // DEP001
    public static bool Fits(ClockRoute r) => r.Loads.All(l => l.Items.Sum(p => (long)p.Mass) <= l.Capacity);
}

internal readonly record struct OptionalRoute(int Deadline, Shared<Load>? Loads);

[Derive]
internal static partial class SuppressedNull
{
    public static bool Fits(OptionalRoute r) => r.Loads!.All(l => l.Items.Sum(p => (long)p.Mass) <= l.Capacity); // DEP001
    public static bool InTime(OptionalRoute r) => r.Loads!.All(l => l.Items.All(p => p.Arrival <= r.Deadline));
}

internal static class Lookalike
{
    internal static long Sum(Shared<Parcel> parcels, Func<Parcel, long> select) => 0;
}

[Derive]
internal static partial class WrongLinq
{
    public static bool Fits(Route r) => r.Loads.All(l => Lookalike.Sum(l.Items, p => (long)p.Mass) <= l.Capacity); // DEP001
    public static bool InTime(Route r) => r.Loads.All(l => l.Items.All(p => p.Arrival <= r.Deadline));
}
#endif
