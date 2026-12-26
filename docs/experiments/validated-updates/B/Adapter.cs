using Factories;
using TypedUpdates;

namespace P4a;

// Only these optional bindings call Invariants. The compiler binds TryCreate after both generators run.
internal static partial class WindowChange
{
    [Generate]
    private static DeliveryWindow? Build(DeliveryWindow original, int Start, int End, out string? error)
    {
        error = DeliveryWindow.TryCreate(Start, End, out var window, out var failures)
            ? null : "Window." + failures[0].Code;
        return window;
    }
}

internal static partial class ShipmentChange
{
    [Generate]
    private static Dispatch? Build(Dispatch original, Service Method, DateOnly? ShipDate, out string? error)
    {
        error = Dispatch.TryCreate(Method, ShipDate, out var shipment, out var failures)
            ? null : "Shipment." + failures[0].Code;
        return shipment;
    }
}

internal static partial class PlanChange
{
    [Generate]
    private static DeliveryPlan? Build(DeliveryPlan original, Dispatch Shipment, DeliveryWindow Window,
        int Deadline, out string? error)
    {
        error = DeliveryPlan.TryCreate(Shipment, Window, Deadline, out var plan, out var failures)
            ? null : failures[0].Code;
        return plan;
    }
}

internal static class OptionB
{
    internal static DeliveryPlan? Move(DeliveryPlan original, int start, int end, int deadline, out string? error)
    {
        var window = WindowChange.From(original.Window).SetStart(start).SetEnd(end).Commit(out error);
        return window is null ? null
            : PlanChange.From(original).SetWindow(window).SetDeadline(deadline).Commit(out error);
    }

    internal static void Verify()
    {
        var express = Dispatch.Create(Service.Express, new DateOnly(2028, 2, 29));
        var plan = DeliveryPlan.Create(express, DeliveryWindow.Create(10, 20), 20);

        if (Move(plan, 30, 20, 40, out var error) is not null || error != "Window.Order" ||
            Move(plan, -1, 20, 40, out error) is not null || error != "Window.RangeAttribute" ||
            Move(plan, 30, 40, 39, out error) is not null || error != "WithinDeadline" ||
            Move(plan, 30, 40, 40, out error) is not { Window: { Start: 30, End: 40 }, Deadline: 40 } moved ||
            error is not null || !ReferenceEquals(moved.Shipment, express))
            throw new InvalidOperationException("Child or ancestor factory");

        var update = ShipmentChange.From(express);
        var deleted = update.SetShipDate(null);
        if (deleted.Commit(out error) is not null || error != "Shipment.CanShip" ||
            update.SetMethod(default).Commit(out error)?.ShipDate != express.ShipDate || error is not null ||
            deleted.SetMethod(default).Commit(out error) is not { Method: Service.Standard, ShipDate: null } basic ||
            error is not null)
            throw new InvalidOperationException("Explicit null, default and omission");

        var parent = PlanChange.From(plan);
        if (parent.SetDeadline(default).Commit(out error) is not null || error != "WithinDeadline" ||
            parent.SetShipment(null!).Commit(out error) is not null || error != "RequiredAttribute" ||
            parent.SetShipment(basic).SetDeadline(0).SetDeadline(20).Commit(out error) is not { } result ||
            error is not null || !ReferenceEquals(plan.Window, result.Window) ||
            !ReferenceEquals(basic, result.Shipment) ||
            plan is not { Window: { Start: 10, End: 20 }, Deadline: 20, Shipment: { Method: Service.Express, ShipDate: not null } })
            throw new InvalidOperationException("Retry, required child, last write or sharing");
    }
}
