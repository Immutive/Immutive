using Factories;
using BusinessDataManagement;
using ConfigurationEditor;
using FactorySimulator;
using Immutive.Invariants;

namespace Single;

[GenerateInvariantFactory]
internal sealed partial record Names
{
    public int With { get; }
    public int TryWith { get; }

    [Invariant(nameof(With), nameof(TryWith))]
    private static bool Ordered(int low, int high) => low <= high;
}

internal static class Checks
{
    private static int comparisons;

    private static string Key(Violation v) => $"{v.Code}({string.Join(",", v.Members)})";

    // Compare all fields and the complete ordered diagnostics. The expected keys are
    // derived separately: two implementations can agree even when both are wrong.
    private static void Match<T>(string input, bool ok, T? value, IReadOnlyList<Violation> issues,
        bool direct, T? reference, IReadOnlyList<Violation> expected, params string?[] keys) where T : class
    {
        if (ok != direct || ok != (value is not null) || ok != keys.All(k => k is null) ||
            !Equals(value, reference) || !issues.Select(Key).SequenceEqual(expected.Select(Key)) ||
            !issues.Select(Key).SequenceEqual(keys.OfType<string>()))
            throw new InvalidOperationException($"{input}: {value}, {string.Join(" ", issues.Select(Key))}");
        comparisons++;
    }

    private static void Settings()
    {
        var pool = Budget.Create(5, 6, 3);
        for (int capacity = -1; capacity <= 65; capacity++)
        {
            bool ok = pool.TryWith(new() { Capacity = capacity }, out var value, out var issues);
            bool direct = Budget.TryCreate(Minimum: 5, Capacity: capacity, Allocated: 3, out var other, out var errors);
            Match($"Capacity {capacity}", ok, value, issues, direct, other, errors,
                capacity is < 1 or > 64 ? "RangeAttribute(Capacity)" : null,
                capacity < 5 ? "Order(Minimum,Capacity)" : null,
                capacity < 3 ? "Total(Allocated,Capacity)" : null);
        }
        // Transposing two int arguments still passes validation. Check the retained values.
        if (!pool.TryWith(new() { Capacity = 7 }, out var changed, out _) ||
            changed is not { Minimum: 5, Capacity: 7, Allocated: 3 } ||
            !Budget.TryCreate(3, 7, 5, out var swapped, out _) || changed == swapped ||
            pool is not { Minimum: 5, Capacity: 6, Allocated: 3 })
            throw new InvalidOperationException("Unchanged budget fields");
    }

    private static void Orders()
    {
        var stock = Allocation.Create(8, 3, 2);
        if (!stock.TryWith(new() { Reserved = default }, out var reset, out _) ||
            reset is not { OnHand: 8, Reserved: 0, Quantity: 2 } ||
            stock.TryWith(new() { Quantity = default }, out var invalid, out _) || invalid != null ||
            !stock.TryWith(default, out var same, out _) || stock != same)
            throw new InvalidOperationException("Reserved = default must reset to 0, omission must retain 3");

        var reserve = new AllocationChanges { Reserved = 1 };
        if (!stock.TryWith(reserve, out var first, out _) || first is not { OnHand: 8, Reserved: 1, Quantity: 2 } ||
            !Allocation.Create(10, 2, 4).TryWith(reserve, out var second, out _) ||
            second is not { OnHand: 10, Reserved: 1, Quantity: 4 })
            throw new InvalidOperationException("Omitted values must come from the current source");

        for (int r = -1; r <= 101; r++)
        for (int q = -1; q <= 101; q++)
        {
            bool ok = stock.TryWith(new() { Reserved = r, Quantity = q }, out var value, out var issues);
            bool direct = Allocation.TryCreate(8, r, q, out var other, out var errors);
            Match($"Allocation {r}/{q}", ok, value, issues, direct, other, errors,
                r is < 0 or > 100 ? "RangeAttribute(Reserved)" : null,
                q is < 1 or > 100 ? "RangeAttribute(Quantity)" : null,
                r + q > 8 ? "Stock(Reserved,Quantity,OnHand)" : null);
        }
        if (stock is not { OnHand: 8, Reserved: 3, Quantity: 2 })
            throw new InvalidOperationException("Original allocation");
    }

    private static void Shifts()
    {
        var shift = OperatingWindow.Create(480, 1020, 60);
        for (int end = -1; end <= 1441; end++)
        {
            bool ok = shift.TryWith(new() { End = end }, out var value, out var issues);
            bool direct = OperatingWindow.TryCreate(480, end, 60, out var other, out var errors);
            Match($"End {end}", ok, value, issues, direct, other, errors,
                end is < 0 or > 1440 ? "RangeAttribute(End)" : null,
                end <= 480 ? "ShiftOrder(Start,End)" : null,
                end < 540 ? "BreakTotal(Start,End,BreakMinutes)" : null);
        }
        if (shift.TryWith(new() { Start = 1080 }, out _, out _) ||
            !shift.TryWith(new() { Start = 1080, End = 1200 }, out var moved, out _) ||
            moved is not { Start: 1080, End: 1200, BreakMinutes: 60 })
            throw new InvalidOperationException("Validate the final state, not the intermediate shift");
        var sample = Factory.Sample();
        if (Factory.Validate(sample).Count != 0 ||
            !shift.TryWith(new() { End = 750 }, out var shorter, out _) ||
            shift is not { Start: 480, End: 1020, BreakMinutes: 60 })
            throw new InvalidOperationException("Shortened work period");
        // The 60-minute break fits in total, but 720..780 goes past the new end.
        var draft = sample with { Shifts = [sample.Shifts.Single() with { End = shorter.End }] };
        if (Factory.Validate(draft) is not [{ Table: "Breaks", Id: 1, Field: "End" },
                                            { Table: "Shifts", Id: 1, Field: "End" }])
            throw new InvalidOperationException("Both row errors must remain visible");
    }

    private static void Shipping()
    {
        var date = new DateOnly(2028, 2, 29);
        var express = Dispatch.Create(Service.Express, date);
        if (!express.TryWith(new() { Method = default }, out var usual, out _) ||
            usual.Method != Service.Standard || usual.ShipDate != date ||
            express.TryWith(new() { ShipDate = null }, out var invalid, out var issues) ||
            invalid != null || issues is not [{ Code: "CanShip", Members: ["Method", "ShipDate"] }] ||
            !express.TryWith(new() { ShipDate = null, Method = Service.Standard }, out var clear, out _) ||
            clear is not { ShipDate: null, Method: Service.Standard } ||
            express.Method != Service.Express || express.ShipDate != date)
            throw new InvalidOperationException("Omitted, cleared, or changed together");
    }

    private static void MissingSource()
    {
        Budget missing = null!;
        BudgetChanges[] updates = [new() { Minimum = 5, Capacity = 6, Allocated = 3 }, new() { Capacity = 6 }];
        foreach (var update in updates)
        {
            try { missing.TryWith(update, out _, out _); }
            catch (ArgumentNullException error) when (error.ParamName == "source") { continue; }
            throw new InvalidOperationException("An update requires an original even when all values are supplied");
        }
    }

    public static void Main()
    {
        Orders();
        Settings();
        Shifts();
        Shipping();
        MissingSource();
        var names = Names.Create(1, 2);
        if (!names.TryWith(new() { With = 3, TryWith = 4 }, out var renamed, out _) ||
            renamed is not { With: 3, TryWith: 4 } || names is not { With: 1, TryWith: 2 })
            throw new InvalidOperationException("With and TryWith properties");
        if (comparisons != 67 + 103 * 103 + 1443) throw new InvalidOperationException("Incomplete comparison");
        Console.WriteLine($"{comparisons} factory comparisons passed, including all violation keys and targets.");
        Console.WriteLine("Default, null, omission, original, names and parent checks passed.");
    }
}
