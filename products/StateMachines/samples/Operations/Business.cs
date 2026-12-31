using Immutive.StateMachines;
using static Immutive.StateMachines.Decision;

namespace Operations;

internal static class Edit
{
    public readonly record struct Line(int Quantity, int UnitPrice);
    public readonly record struct Group(int Reserved, Line First, Line Second);
    public readonly record struct Order(int Revision, int Limit, Group Group);
    public readonly record struct Change(int Revision, int Row, int Quantity);
    public readonly record struct SaveOrder(int ExpectedRevision, Order Value);

    public static Decision<Order, SaveOrder> Decide(Order state, Change input)
    {
        if (input.Revision != state.Revision)
            return Reject("stale revision");
        if (input.Row < 0 || input.Row > 1 || input.Quantity < 0 || input.Quantity > 100)
            return Reject("invalid cell");

        var group = state.Group;
        group = input.Row == 0
            ? group with { First = group.First with { Quantity = input.Quantity } }
            : group with { Second = group.Second with { Quantity = input.Quantity } };
        long total = group.Reserved + (long)group.First.Quantity * group.First.UnitPrice
                                    + (long)group.Second.Quantity * group.Second.UnitPrice;
        if (total > state.Limit)
            return Reject("order limit");
        if (state.Revision == int.MaxValue)
            return Reject("revision exhausted");

        var next = state with { Group = group, Revision = state.Revision + 1 };
        return Accept(next, new SaveOrder(state.Revision, next));
    }
}

internal static class Device
{
    public readonly record struct Station(int Stock);
    public readonly record struct Release(int Units, bool GuardClosed);
    public readonly record struct Dispense(int Units);

    public static Decision<Station, Dispense> Decide(Station state, Release input)
    {
        // The device still needs a physical interlock at the time of motion.
        if (!input.GuardClosed)
            return Reject("open guard");
        if (input.Units <= 0 || input.Units > state.Stock)
            return Reject("invalid quantity");

        var next = state with { Stock = state.Stock - input.Units };
        return Accept(next, new Dispense(input.Units));
    }
}

internal static class Import
{
    public readonly record struct Totals(int Count, long Sum);
    public readonly record struct Batch(int Offset, int First, int Second, int Third);
    public readonly record struct Append(int Offset, long Delta);

    public static Decision<Totals, Append> Decide(Totals state, Batch input)
    {
        if (input.Offset != state.Count)
            return Reject("wrong offset");
        if (input.First < 0 || input.Second < 0 || input.Third < 0)
            return Reject("negative reading");

        long delta = (long)input.First + input.Second + input.Third;
        if (state.Count > int.MaxValue - 3 || state.Sum > long.MaxValue - delta)
            return Reject("aggregate overflow");

        var next = state with { Count = state.Count + 3, Sum = state.Sum + delta };
        return Accept(next, new Append(input.Offset, delta));
    }
}

internal static class Report
{
    public readonly record struct Catalog(int LastPublished);
    public readonly record struct Summary(int PopulationId, int Revision, int Population, int Count);
    public readonly record struct Inputs(Summary Paid, Summary Shipped);
    public readonly record struct Publish(int Revision, int PaidAndShipped);

    public static Decision<Catalog, Publish> Decide(Catalog state, Inputs input)
    {
        var a = input.Paid;
        var b = input.Shipped;
        if (a.Revision != b.Revision || a.Revision <= state.LastPublished)
            return Reject("wrong revision");
        if (a.PopulationId <= 0 || a.PopulationId != b.PopulationId)
            return Reject("different populations");
        if (a.Population != b.Population || a.Count < 0 || b.Count < 0
            || a.Count > a.Population || b.Count > b.Population)
            return Reject("invalid summaries");

        // For two subsets of the same population, publish only a forced intersection.
        int lower = Math.Max(0, a.Count - (a.Population - b.Count));
        int upper = Math.Min(a.Count, b.Count);
        if (lower != upper)
            return Reject("need source rows");

        var next = state with { LastPublished = a.Revision };
        return Accept(next, new Publish(a.Revision, lower));
    }
}
