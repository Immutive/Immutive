using Factories;

[assembly: System.Reflection.AssemblyMetadata("P4a.Update", "Factories.DeliveryPlan")]

namespace P4a;

internal static class OptionA
{
    internal static DeliveryPlan? Move(DeliveryPlan original, int start, int end, int deadline, out string? error)
    {
        var update = new DeliveryPlanUpdate()
            .ChangeWindow(new DeliveryWindowUpdate().WithStart(start).WithEnd(end))
            .WithDeadline(deadline);
        return update.TryApply(original, out error, out _);
    }

    internal static void Verify()
    {
        var express = Dispatch.Create(Service.Express, new DateOnly(2028, 2, 29));
        var plan = DeliveryPlan.Create(express, DeliveryWindow.Create(10, 20), 20);
        var moved = Move(plan, 30, 40, 40, out var error);
        if (moved is not { Window: { Start: 30, End: 40 }, Deadline: 40 } || error != null ||
            !ReferenceEquals(express, moved.Shipment) ||
            Move(plan, 30, 20, 40, out error) != null || error != "Window.Order" ||
            Move(plan, -1, 20, 40, out error) != null || error != "Window.RangeAttribute" ||
            Move(plan, 30, 40, 39, out error) != null || error != "WithinDeadline")
            throw new InvalidOperationException("Delivery plan validation");

        var empty = default(DeliveryPlanUpdate);
        var clear = empty.ChangeShipment(new DispatchUpdate().WithShipDate(null));
        var standard = clear.ChangeShipment(new DispatchUpdate().WithMethod(default));
        if (!ReferenceEquals(plan, empty.TryApply(plan, out error, out _)) || error != null ||
            clear.TryApply(plan, out error, out var errors) != null || error != "Shipment.CanShip" ||
            errors is not [{ Code: "CanShip", Members: ["Method", "ShipDate"] }] ||
            standard.TryApply(plan, out error, out _) is not { Shipment: { Method: Service.Standard, ShipDate: null } } ||
            error != null || empty.WithDeadline(default).TryApply(plan, out error, out _) != null ||
            error != "WithinDeadline" || empty.WithShipment(null!).TryApply(plan, out error, out _) != null ||
            error != "RequiredAttribute")
            throw new InvalidOperationException("Omission, default or null");

        var first = empty.ChangeWindow(new DeliveryWindowUpdate().WithStart(50));
        var last = first.ChangeWindow(new DeliveryWindowUpdate().WithStart(30).WithEnd(40)).WithDeadline(40);
        if (first.TryApply(plan, out error, out _) != null || error != "Window.Order" ||
            last.TryApply(plan, out _, out _) is not { Window: { Start: 30, End: 40 } } ||
            first.WithWindow(plan.Window).TryApply(plan, out _, out _) is not { Window.Start: 10 } ||
            plan is not { Window: { Start: 10, End: 20 }, Deadline: 20, Shipment: { Method: Service.Express, ShipDate: not null } })
            throw new InvalidOperationException("Retry and ordering");
    }
}
