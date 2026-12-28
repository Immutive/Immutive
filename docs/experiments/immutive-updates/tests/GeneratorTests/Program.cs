using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Immutive.Updates;

namespace Shop;

internal static class Program
{
    internal static void Check([DoesNotReturnIf(false)] bool ok,
        [CallerArgumentExpression(nameof(ok))] string? condition = null)
    {
        if (!ok) throw new InvalidOperationException(condition);
    }

    private static void Main()
    {
        var order = Order.Create("N1", Line.Create("A", Price.Create(30, 10), 4),
            Inventory.Create("North", 4), "priority");
        CheckEdits(order);
        CheckReplacement(order);
        CheckFailures(order);
        Wide.CheckWordBoundary();
        Console.WriteLine("PASS  defaults, aliases, sibling updates, failures, clearing, 65 columns");
        Comparison.Run(order);
    }

    private static void CheckEdits(Order order)
    {
        OrderChanges change = default;
        Check(change.IsEmpty && !change.HasPrice && !change.HasMemo);
        Check(change.TryApply(order, out var original, out var issue));
        Check(ReferenceEquals(order, original) && issue == null);

        change.SetMemo(null);
        Check(change.HasMemo && change.GetMemo(order) == null);
        Check(change.TryApply(order, out var noMemo, out _));
        Check(noMemo.Note == null && order.Note == "priority");
        Check(ReferenceEquals(noMemo.Item, order.Item) && ReferenceEquals(noMemo.Stock, order.Stock));
        change.ClearMemo();
        Check(change.IsEmpty && change.GetMemo(order) == order.Note);

        change.SetDiscount(8);
        change.SetDiscount(default);
        Check(change.HasDiscount && change.GetDiscount(order) == 0);
        Check(change.TryApply(order, out var fullPrice, out _));
        Check(fullPrice.Item.Pricing.Discount == 0 && ReferenceEquals(fullPrice.Stock, order.Stock));

        // Shrinking either the unit price or the available stock alone can fail.
        // Supply the matching discount and the new quantity before applying once.
        change.SetPrice(5);
        change.SetAvailable(2);
        change.SetQuantity(2);
        Check(change.TryApply(order, out var edited, out _));
        Check(OrderChanges.Read(edited) == (5, 0, 2, 2, "priority"));
        Check(edited.Number == "N1" && edited.Item.Sku == "A" && edited.Stock.Location == "North");
        Check(OrderChanges.Read(order) == (30, 10, 4, 4, "priority"));
        var copy = change;
        change.ClearQuantity();
        change.ClearAvailable();
        change.ClearPrice();
        change.ClearDiscount();
        Check(change.IsEmpty && copy.HasQuantity && copy.HasAvailable && copy.HasPrice && copy.HasDiscount);

        // Reusing a sparse edit must read omitted values from the new source.
        change.SetQuantity(1);
        Check(change.TryApply(edited, out var less, out _));
        Check(OrderChanges.Read(less) == (5, 0, 1, 2, "priority"));
        Check(ReferenceEquals(less.Item.Pricing, edited.Item.Pricing));
    }

    private static void CheckReplacement(Order order)
    {
        ReplacePricing update = default;
        var price = Price.Create(10, 1);
        update.SetTariff(price);
        Check(update.TryApply(order, out var updated, out _));
        Check(ReferenceEquals(updated.Item.Pricing, price));
        Check(ReferenceEquals(updated.Stock, order.Stock));
        update.SetTariff(Price.Create(90, 0));
        Check(!update.TryApply(order, out var result, out var failure));
        Check(result == null && failure is { Path: "Item", Violations: [{ Code: "OverBudget" }] });
        update.ClearTariff();
        Check(update.IsEmpty && ReferenceEquals(update.GetTariff(order), order.Item.Pricing));
    }

    private static void CheckFailures(Order order)
    {
        OrderChanges change = default;
        change.SetPrice(-1);
        change.SetDiscount(101);
        change.SetAvailable(-1);
        change.SetMemo(null);
        Check(!change.TryApply(order, out var result, out var failure));
        Check(result == null && failure is { Path: "Item.Pricing" } &&
            failure.Value.Violations.Count(v => v.Code == "RangeAttribute") == 2 &&
            failure.Value.Violations.Any(v => v.Code == "DiscountTooLarge"));
        change.SetPrice(50);
        change.SetDiscount(0);
        Check(!change.TryApply(order, out result, out failure));
        Check(result == null && failure is { Path: "Stock" });
        change.SetAvailable(3);
        Check(!change.TryApply(order, out result, out failure));
        Check(result == null && failure is { Path: "", Violations: [{ Code: "OutOfStock", Members: ["Item", "Stock"] }] });
        Check(OrderChanges.Read(order) == (30, 10, 4, 4, "priority"));
        change.SetQuantity(3);
        Check(change.TryApply(order, out var corrected, out failure));
        Check(failure == null && OrderChanges.Read(corrected) == (50, 0, 3, 3, (string?)null));
    }
}
