using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

namespace InvariantsContracts;

// A factory sees scalar inputs. The caller groups the lines and replaces the
// snapshot only after every affected SKU has passed.
[GenerateInvariantFactory]
internal sealed partial record Reservation
{
    [Range(0, 100)] public int OnHand { get; }
    [Range(0, 100)] public int Reserved { get; }
    [Range(1, 100)] public int Quantity { get; }

    [Invariant(nameof(Reserved), nameof(Quantity), nameof(OnHand), Code = "Stock")]
    private static bool Fits(int reserved, int quantity, int onHand) => (long)reserved + quantity <= onHand;
}

[GenerateInvariantFactory]
internal sealed partial record QueueBudget
{
    [Range(1, 64)] public int Minimum { get; }
    [Range(1, 64)] public int Capacity { get; }
    [Range(1, 64)] public int Allocated { get; }

    [Invariant(nameof(Minimum), nameof(Capacity), Code = "Order")]
    private static bool Ordered(int minimum, int capacity) => minimum <= capacity;

    [Invariant(nameof(Allocated), nameof(Capacity), Code = "Total")]
    private static bool Fits(int allocated, int capacity) => allocated <= capacity;
}

internal static class ApplicationUpdates
{
    internal static void Check()
    {
        var original = QueueBudget.Create(2, 8, 8);
        if (QueueBudget.TryCreate(original.Minimum, 7, original.Allocated, out var invalid, out var errors) ||
            invalid != null || errors is not [{ Code: "Total", Members: ["Allocated", "Capacity"] }] ||
            QueueBudget.TryCreate(original.Minimum, default, original.Allocated, out _, out var multiple) ||
            multiple is not [{ Code: "RangeAttribute" }, { Code: "Order" }, { Code: "Total" }] ||
            !QueueBudget.TryCreate(original.Minimum, 7, 7, out var repaired, out _) ||
            repaired is not { Capacity: 7, Allocated: 7 } || original is not { Capacity: 8, Allocated: 8 })
            throw new Exception("A new parent limit must include all allocations.");

        // The two range failures share a code. Fixing one must leave the other attached to its own member.
        if (QueueBudget.TryCreate(original.Minimum, 65, 65, out invalid, out errors) || invalid != null ||
            errors is not [{ Code: "RangeAttribute", Members: ["Capacity"] },
                           { Code: "RangeAttribute", Members: ["Allocated"] }] ||
            QueueBudget.TryCreate(original.Minimum, 65, 64, out invalid, out errors) || invalid != null ||
            errors is not [{ Code: "RangeAttribute", Members: ["Capacity"] }] ||
            QueueBudget.TryCreate(original.Minimum, 64, 65, out invalid, out errors) || invalid != null ||
            errors is not [{ Code: "RangeAttribute", Members: ["Allocated"] },
                           { Code: "Total", Members: ["Allocated", "Capacity"] }] ||
            !QueueBudget.TryCreate(original.Minimum, 64, 64, out repaired, out errors) || errors.Count != 0 ||
            repaired is not { Capacity: 64, Allocated: 64 })
            throw new Exception("Capacity and allocation errors must clear independently.");

        var before = new Dictionary<int, Reservation>
        {
            [1] = Reservation.Create(8, 2, 1),
            [2] = Reservation.Create(10, 3, 1)
        };
        // Both lines for SKU 2 fit separately. Only the aggregate exceeds the stock.
        if (Replace([(1, 6), (2, 3), (2, 5)], out var rejected) is not
                [{ Code: "Stock", Members: ["Reserved", "Quantity", "OnHand"] }] ||
            !ReferenceEquals(rejected, before) ||
            Replace([(1, 6), (2, 3), (2, 4)], out var accepted).Count != 0 ||
            accepted[1].Quantity != 6 || accepted[2].Quantity != 7 ||
            before[1].Quantity != 1 || before[2].Quantity != 1)
            throw new Exception("Group by SKU before committing the replacement.");

        IReadOnlyList<Violation> Replace((int Sku, int Quantity)[] lines, out Dictionary<int, Reservation> next)
        {
            next = before;
            var candidate = new Dictionary<int, Reservation>(before);
            foreach (var group in lines.GroupBy(line => line.Sku))
            {
                var old = before[group.Key];
                if (!Reservation.TryCreate(old.OnHand, old.Reserved, group.Sum(line => line.Quantity),
                        out var updated, out var failures)) return failures;
                candidate[group.Key] = updated;
            }
            next = candidate;
            return [];
        }
    }
}
