using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Immutive.Updates;
using static Shop.Program;

namespace Shop;

// Independent hand-written implementation. Missing numbers use null, and the
// note has a distinct presence flag because null itself is a valid new value.
internal readonly record struct Hand(int? Gross, int? Discount, int? Units,
    int? Available, bool HasNote, string? Note) : IUpdate<Order>
{
    public bool IsEmpty => Gross == null && Discount == null && Units == null && Available == null && !HasNote;

    public bool TryApply(Order source, [NotNullWhen(true)] out Order? result, out UpdateFailure? error)
    {
        ArgumentNullException.ThrowIfNull(source);
        error = null;
        if (IsEmpty) { result = source; return true; }
        result = null;
        var item = source.Item;
        var price = item.Pricing;
        var stock = source.Stock;
        if ((Gross.HasValue || Discount.HasValue) &&
            !Price.TryCreate(Gross ?? price.Gross, Discount ?? price.Discount, out price, out var prices))
        {
            error = new UpdateFailure("Item.Pricing", prices);
            return false;
        }
        if ((Gross.HasValue || Discount.HasValue || Units.HasValue) &&
            !Line.TryCreate(item.Sku, price, Units ?? item.Units, out item, out var lines))
        {
            error = new UpdateFailure("Item", lines);
            return false;
        }
        if (Available is int count && !Inventory.TryCreate(stock.Location, count, out stock, out var stocks))
        {
            error = new UpdateFailure("Stock", stocks);
            return false;
        }
        if (Order.TryCreate(source.Number, item, stock, HasNote ? Note : source.Note, out result, out var orders))
            return true;
        error = new UpdateFailure("", orders);
        return false;
    }

    public OrderChanges ToChanges()
    {
        OrderChanges changes = default;
        if (Gross is int p) changes.SetPrice(p);
        if (Discount is int d) changes.SetDiscount(d);
        if (Units is int u) changes.SetQuantity(u);
        if (Available is int a) changes.SetAvailable(a);
        if (HasNote) changes.SetMemo(Note);
        return changes;
    }
}

internal static class Comparison
{
    public static void Run(Order source)
    {
        int passed = 0, failed = 0;
        foreach (var gross in new int?[] { null, -1, 0, 10, 60, 101 })
        foreach (var discount in new int?[] { null, 0, 10, 101 })
        foreach (var units in new int?[] { null, 0, 1, 5, 21 })
        foreach (var available in new int?[] { null, -1, 0, 5 })
        foreach (var (hasNote, note) in new (bool, string?)[] { (false, null), (true, null), (true, "express") })
        {
            var manual = new Hand(gross, discount, units, available, hasNote, note);
            var generated = manual.ToChanges();
            bool accepted = manual.TryApply(source, out var expected, out var first);
            Check(accepted == generated.TryApply(source, out var actual, out var second));
            if (accepted)
            {
                passed++;
                Check(first == null && second == null && expected != null && actual != null);
                Check(OrderChanges.Read(expected) == OrderChanges.Read(actual));
                Check(actual.Number == source.Number && actual.Item.Sku == source.Item.Sku &&
                    actual.Stock.Location == source.Stock.Location);
            }
            else
            {
                failed++;
                Check(expected == null && actual == null && first is { } x && second is { } y &&
                    x.Path == y.Path && x.Violations.Count == y.Violations.Count &&
                    x.Violations.Zip(y.Violations).All(pair => pair.First.Code == pair.Second.Code &&
                        pair.First.Members.SequenceEqual(pair.Second.Members)));
            }
        }
        Console.WriteLine($"PASS  hand-written vs generated, {passed} accepted and {failed} rejected");
        Console.WriteLine("Prepared TryApply only, 7 alternating rounds, median ns/op and B/op");
        Compare("No changes", source, default);
        Compare("Clear note", source, new(null, null, null, null, true, null));
        Compare("Both branches", source, new(40, 5, 5, 5, true, "express"));
        Compare("Root rejected", source, new(40, 5, 5, 4, true, "express"));
    }

    private static void Compare(string name, Order source, Hand hand)
    {
        var generated = hand.ToChanges();
        var left = new (double Ns, double Bytes)[7];
        var right = new (double Ns, double Bytes)[7];
        _ = Measure(source, hand);
        _ = Measure(source, generated);
        for (int i = 0; i < left.Length; i++)
        {
            if ((i & 1) == 0) left[i] = Measure(source, hand);
            right[i] = Measure(source, generated);
            if ((i & 1) != 0) left[i] = Measure(source, hand);
        }
        static string Median((double Ns, double Bytes)[] samples) =>
            $"{samples.Select(x => x.Ns).Order().ElementAt(3),7:F1} ns  {samples.Select(x => x.Bytes).Order().ElementAt(3),6:F1} B";
        Console.WriteLine($"{name,-15}  hand {Median(left)}    generated {Median(right)}");
    }

    private static (double, double) Measure<T>(Order source, T update) where T : struct, IUpdate<Order>
    {
        const int n = 50_000;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < n; i++)
        {
            if (update.TryApply(source, out var order, out var error)) GC.KeepAlive(order);
            else GC.KeepAlive(error!.Value.Violations);
        }
        return (Stopwatch.GetElapsedTime(start).TotalNanoseconds / n,
            (GC.GetAllocatedBytesForCurrentThread() - bytes) / (double)n);
    }
}
