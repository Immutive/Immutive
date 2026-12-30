#if !INVARIANTS_1_0
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
using static Immutive.Invariants.InvariantQuery;

namespace InvariantsContracts;

[GenerateInvariantFactory]
internal sealed partial record Order
{
    [Range(1, 100)] public int Quantity { get; }
    public int Stock { get; }
    public int Price { get; }
    public int Available { get; }
    public int Pack { get; }

    [Invariant(nameof(Quantity), nameof(Stock))]
    private static bool InStock(int quantity, int stock) => quantity <= stock;

    [Invariant(nameof(Quantity), nameof(Price), nameof(Available))]
    private static bool WithinBudget(int quantity, int price, int available) => (long)quantity * price <= available;

    [Invariant(nameof(Quantity), nameof(Pack))]
    private static bool WholePacks(int quantity, int pack) => pack > 0 && quantity % pack == 0;
}

internal static class QueryContracts
{
    internal static void Run()
    {
        ChangeOrder();
        CompleteReservation();
        DeliveryWindows();
        IntegerOrder();
        EvaluationLimits();
        MatchOwnership();
        ExceptionsAndCancellation();
        Console.WriteLine("Invariant query contracts passed");
    }

    private static void ChangeOrder()
    {
        var original = Order.Create(6, 40, 395, 15_548, 3);
        Order? Change(int quantity) => Order.TryCreate(quantity, original.Stock, original.Price,
            original.Available, original.Pack, out var model, out _) ? model : null;

        var choices = Scan(Integers(1, 100), Change, maxChecks: 100);
        if (choices is not { IsComplete: true, IsFeasible: true, CheckedCount: 100 } ||
            !choices.Matches.Select(m => m.Input).SequenceEqual(Enumerable.Range(1, 13).Select(i => 3 * i)) ||
            choices.Matches.Any(m => m.Model.Quantity != m.Input))
            throw new Exception("Only complete packs through 39 units fit the stock and budget.");
        // Distinguish the two upper limits even though both permit 39 units on the original order.
        if (Order.TryCreate(42, 40, 395, 20_000, 3, out _, out var stock) || stock is not [{ Code: "InStock" }] ||
            Order.TryCreate(42, 45, 395, 15_548, 3, out _, out var budget) || budget is not [{ Code: "WithinBudget" }])
            throw new Exception("Stock and budget must each constrain the quantity independently.");

        var repair = Scan(Integers(1, 100, nearestTo: 41), Change, maxChecks: 100, maxMatches: 1);
        if (repair is not { IsComplete: false, IsFeasible: true, CheckedCount: 4 } ||
            repair.Matches is not [{ Input: 39, Model: { Quantity: 39, Stock: 40, Price: 395, Available: 15_548, Pack: 3 } }] ||
            original.Quantity != 6)
            throw new Exception("Check 41, 40, 42, 39 and return a replacement without changing the order.");
    }

    private static void CompleteReservation()
    {
        // The customer needs five units. The amount already reserved is still unknown.
        static Reservation? Complete(int reserved) =>
            Reservation.TryCreate(8, reserved, 5, out var model, out _) ? model : null;
        var possible = Scan(Integers(2, 6, nearestTo: 6), Complete, maxChecks: 4);
        var unknown = Scan(Integers(2, 6, nearestTo: 6), Complete, maxChecks: 3);
        var impossible = Scan(Integers(4, 6), Complete, maxChecks: 3);
        if (possible is not { IsComplete: false, IsFeasible: true, Matches: [{ Input: 3, Model.Reserved: 3 }] } ||
            unknown is not { IsComplete: false, IsFeasible: null, CheckedCount: 3, Matches: [] } ||
            impossible is not { IsComplete: true, IsFeasible: false, CheckedCount: 3, Matches: [] })
            throw new Exception("Exhausting the check budget cannot prove there is no reservation.");
    }

    private static void DeliveryWindows()
    {
        var slots = from start in Integers(1, 2)
                    from end in Integers(1, 3)
                    select (Start: start, End: end);
        Checks.Order = Checks.Sign = 0;
        var windows = Scan(slots, slot => DeliveryWindow.TryCreate(slot.Start, slot.End, out var model, out _)
            ? model : null, maxChecks: 6);
        if (!windows.IsComplete || windows.CheckedCount != 6 || Checks.Order != 6 || Checks.Sign != 6 ||
            !windows.Matches.Select(m => m.Input).SequenceEqual([(1, 2), (1, 3), (2, 3)]) ||
            windows.Matches.Any(m => m.Input != (m.Model.Start, m.Model.End)))
            throw new Exception("Keep each feasible pair and its validated window in input order.");
    }

    private static void IntegerOrder()
    {
        const int lo = int.MinValue, hi = int.MaxValue;
        if (!Integers(-2, 2).SequenceEqual([-2, -1, 0, 1, 2]) ||
            !Integers(-2, 2, 0).SequenceEqual([0, -1, 1, -2, 2]) ||
            !Integers(lo, lo + 2, hi).SequenceEqual([lo + 2, lo + 1, lo]) ||
            !Integers(hi - 2, hi, lo).SequenceEqual([hi - 2, hi - 1, hi]) ||
            !Integers(hi - 1, hi).SequenceEqual([hi - 1, hi]) ||
            !Integers(lo, lo, lo).SequenceEqual([lo]) ||
            !Integers(lo, hi, hi).Take(3).SequenceEqual([hi, hi - 1, hi - 2]))
            throw new Exception("Keep both endpoints and prefer smaller values on a tie without overflowing.");
        Throws<ArgumentOutOfRangeException>(() => Integers(1, 0));
    }

    private static void EvaluationLimits()
    {
        int moves = 0;
        bool disposed = false;
        IEnumerable<int> Inputs()
        {
            try
            {
                foreach (int input in new[] { 0, 1, 1, 2, 3 })
                {
                    moves++;
                    yield return input;
                }
            }
            finally { disposed = true; }
        }
        var calls = new List<int>();
        var models = new List<Reservation>();
        Reservation? Try(int input)
        {
            calls.Add(input);
            if (!Reservation.TryCreate(8, 2, input, out var model, out _)) return null;
            models.Add(model);
            return model;
        }
        InvariantQueryResult<int, Reservation> result = Scan(Inputs(), Try, maxChecks: 5, maxMatches: 2);
        if (result is not { IsComplete: false, CheckedCount: 3, Matches.Count: 2 } ||
            !disposed || moves > 4 || !calls.SequenceEqual([0, 1, 1]) ||
            !ReferenceEquals(result.Matches[0].Model, models[0]) || !ReferenceEquals(result.Matches[1].Model, models[1]))
            throw new Exception("Evaluate duplicates once per occurrence, retain each model and dispose the input.");
        if (result.Matches is IList<(int, Reservation)> list)
            Throws<NotSupportedException>(() => list[0] = default);

        calls.Clear();
        if (Scan(Array.Empty<int>(), Try, 0) is not { IsComplete: true, IsFeasible: false, CheckedCount: 0 } ||
            Scan(Integers(1, 1), Try, 0) is not { IsComplete: false, IsFeasible: null, CheckedCount: 0 } ||
            calls.Count != 0 ||
            Scan(Integers(1, 1), Try, 1, 1) is not { IsComplete: true, IsFeasible: true, CheckedCount: 1 } ||
            !calls.SequenceEqual([1]))
            throw new Exception("Distinguish a zero budget from an empty input and detect exact exhaustion.");
    }

    private static void MatchOwnership()
    {
        object input = new(), model = new();
        object?[] inputs = [null, input, null];
        var none = Scan<object?, object>(inputs, _ => null, 3);
        var one = Scan(inputs, _ => model, 3, maxMatches: 1);
        var all = Scan(inputs, _ => model, 3);
        inputs[0] = input;
        inputs[1] = null;
        if (none.Matches.Count != 0 || one.Matches is not [{ Input: null }] ||
            all.Matches is not [{ Input: null }, _, { Input: null }] || !ReferenceEquals(all.Matches[1].Input, input))
            throw new Exception("Keep each scan's accepted inputs, including null, independently of the source.");
        foreach (var matches in new[] { one.Matches, all.Matches })
        {
            if (matches.Any(m => !ReferenceEquals(m.Model, model)) ||
                matches is System.Collections.ICollection { SyncRoot: System.Collections.IList { IsReadOnly: false } })
                throw new Exception("Retain the factory's models without exposing mutable match storage.");
            if (matches is IList<(object?, object)> list)
                Throws<NotSupportedException>(() => list[0] = default);
        }
    }

    private static void ExceptionsAndCancellation()
    {
        int[] inputs = [1, 2];
        static string? Reject(int _) => null;
        Throws<ArgumentNullException>(() => Scan<int, string>(null!, Reject, 1));
        Throws<ArgumentNullException>(() => Scan<int, string>(inputs, null!, 1));
        Throws<ArgumentOutOfRangeException>(() => Scan(inputs, Reject, -1));
        Throws<ArgumentOutOfRangeException>(() => Scan(inputs, Reject, 1, 0));
        Throws<FormatException>(() => Scan(new[] { "invalid" }.Select(int.Parse), Reject, 1));

        static IEnumerable<int> BrokenTail()
        {
            yield return 1;
            throw new FormatException();
        }
        Throws<FormatException>(() => Scan(BrokenTail(), _ => "accepted", 2, maxMatches: 1));
        Throws<InvalidOperationException>(() => Scan<int, string>(BrokenTail(), _ => throw new InvalidOperationException(), 1));

        using var tail = new CancellationTokenSource();
        IEnumerable<int> CancelAtEnd()
        {
            yield return 1;
            tail.Cancel();
        }
        Throws<OperationCanceledException>(() => Scan(CancelAtEnd(), _ => "accepted", 2, 1, tail.Token));

        using var stop = new CancellationTokenSource();
        int calls = 0;
        string? Cancel(int _)
        {
            calls++;
            stop.Cancel();
            return "accepted";
        }
        Throws<OperationCanceledException>(() => Scan(inputs, Cancel, 1, 1, stop.Token));
        Throws<OperationCanceledException>(() => Scan(inputs, Cancel, 1, cancellationToken: stop.Token));
        if (calls != 1) throw new Exception("Cancellation must stop evaluation before the next callback.");
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }
}
#endif
