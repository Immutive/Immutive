using System.Runtime.CompilerServices;
using ConfigurationEditor;
using BusinessDataManagement;
using Factories;
using Single;
using Errors = System.Collections.Generic.IReadOnlyList<Immutive.Invariants.Violation>;

static class Program
{
    static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string expression = "")
    {
        if (!ok) throw new InvalidOperationException(expression);
    }

    // Ordinary application methods. Callers supply only the value they can change.
    static bool SetCapacity(Budget source, int value, out Budget? result, out Errors errors)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Budget.TryCreate(Minimum: source.Minimum, Capacity: value, Allocated: source.Allocated,
            out result, out errors);
    }

    static bool SetQuantity(Allocation source, int value, out Allocation? result, out Errors errors)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Allocation.TryCreate(OnHand: source.OnHand, Reserved: source.Reserved, Quantity: value,
            out result, out errors);
    }

    static Budget.Partial Draft(Budget b) =>
        new() { Minimum = b.Minimum, Capacity = b.Capacity, Allocated = b.Allocated };

    static Allocation.Partial Draft(Allocation a) =>
        new() { OnHand = a.OnHand, Reserved = a.Reserved, Quantity = a.Quantity };

    static string Diagnostics(Errors errors) => string.Join(" ", errors.Select(v =>
        $"{v.Code}({string.Join(",", v.Members)})" +
        (v.DeclaredRange is { } r ? $"[{r.Minimum}..{r.Maximum}]" : "")));

    static T Run<T>(T original, int request, string diagnostics, T? expected,
        params (string Method, bool Ok, T? Model, Errors Errors)[] results) where T : class
    {
        foreach (var (method, ok, model, errors) in results)
            if (ok != (expected is not null) || !Equals(model, expected) || Diagnostics(errors) != diagnostics)
                throw new Exception($"{method} {request}: {model}, {Diagnostics(errors)}");
        var next = results[0].Model ?? original;
        Console.WriteLine($"{typeof(T).Name} {request} => {next} | {(expected is null ? diagnostics : "OK")}");
        return next;
    }

    static void Updates()
    {
        var first = Budget.Create(5, 6, 3);
        var b = first;
        foreach (var (n, errors) in new[]
        {
            (7, ""), (0, "RangeAttribute(Capacity)[1..64] Order(Minimum,Capacity) Total(Allocated,Capacity)"),
            (4, "Order(Minimum,Capacity)"), (5, ""), (8, "")
        })
        {
            bool named = Budget.TryCreate(Minimum: b.Minimum, Capacity: n, Allocated: b.Allocated, out var x, out var e);
            bool limited = SetCapacity(b, n, out var y, out var f);
            var d = (Draft(b) with { Capacity = n }).Evaluate();
            bool generated = b.TryWith(new() { Capacity = n }, out var z, out var g);
            Check(d.Missing.Count == 0);
            var previous = b;
            b = Run(b, n, errors, errors.Length == 0 ? Budget.Create(5, n, 3) : null,
                ("limited", limited, y, f), ("named", named, x, e),
                ("draft", d.Model is not null, d.Model, d.Violations), ("generated", generated, z, g));
            if (errors.Length > 0) Check(ReferenceEquals(previous, b));
        }
        Check(first is { Minimum: 5, Capacity: 6, Allocated: 3 } && b.Capacity == 8);

        var original = Allocation.Create(8, 3, 2);
        var a = original;
        foreach (var (n, errors) in new[]
        {
            (4, ""), (101, "RangeAttribute(Quantity)[1..100] Stock(Reserved,Quantity,OnHand)"),
            (6, "Stock(Reserved,Quantity,OnHand)"), (5, ""), (0, "RangeAttribute(Quantity)[1..100]"), (3, "")
        })
        {
            bool named = Allocation.TryCreate(OnHand: a.OnHand, Reserved: a.Reserved, Quantity: n, out var x, out var e);
            bool limited = SetQuantity(a, n, out var y, out var f);
            var d = (Draft(a) with { Quantity = n }).Evaluate();
            bool generated = a.TryWith(new() { Quantity = n }, out var z, out var g);
            Check(d.Missing.Count == 0);
            var previous = a;
            a = Run(a, n, errors, errors.Length == 0 ? Allocation.Create(8, 3, n) : null,
                ("limited", limited, y, f), ("named", named, x, e),
                ("draft", d.Model is not null, d.Model, d.Violations), ("generated", generated, z, g));
            if (errors.Length > 0) Check(ReferenceEquals(previous, a));
        }
        Check(original is { OnHand: 8, Reserved: 3, Quantity: 2 } && a.Quantity == 3);
    }

    static void Counterexamples()
    {
        var b = Budget.Create(5, 6, 3);
        var a = Allocation.Create(8, 3, 2);
        Check(Budget.TryCreate(Minimum: b.Allocated, Capacity: 7, Allocated: b.Minimum, out var swapped, out _));
        Check(swapped is { Minimum: 3, Capacity: 7, Allocated: 5 });
        Check(Allocation.TryCreate(OnHand: a.OnHand, Reserved: a.Quantity, Quantity: 4, out var copied, out _));
        Check(copied is { OnHand: 8, Reserved: 2, Quantity: 4 });
        // Moving the same incorrect binding to a draft does not change its meaning.
        var wrong = new Allocation.Partial { OnHand = a.OnHand, Reserved = a.Quantity, Quantity = 4 };
        Check(wrong.Evaluate().Model == copied);
        Console.WriteLine($"Accepted transcription faults: {swapped} / {copied}");

        Check(b.TryWith(new() { Minimum = 4 }, out var wrongLimit, out _));
        Check(wrongLimit is { Minimum: 4, Capacity: 6 });
        Check(!SetCapacity(b, 4, out _, out _));
        Check(a.TryWith(new() { Reserved = 4 }, out var wrongStock, out _));
        Check(wrongStock is { Reserved: 4, Quantity: 2 });
        Check(SetQuantity(a, 4, out var right, out _) && right is { Reserved: 3, Quantity: 4 });
        Console.WriteLine($"Accepted wrong targets: {wrongLimit} / {wrongStock}");

        var current = Allocation.Create(8, 6, 2);
        var change = new AllocationChanges { Quantity = 4 };
        Check(a.TryWith(change, out _, out _) && !current.TryWith(change, out _, out _));
        Check(SetQuantity(a, 4, out _, out _) && !SetQuantity(current, 4, out _, out _));
        Check((Draft(a) with { Quantity = 4 }).Evaluate().Model is not null);
        Check((Draft(current) with { Quantity = 4 }).Evaluate().Model is null);
        Console.WriteLine("Old basis accepted 4; current basis rejected 4");

        var partial = new Allocation.Partial { Quantity = 4 }.Evaluate();
        Check(partial.Model is null && partial.Missing is ["OnHand", "Reserved"]);
        Check((Draft(a) with { Reserved = default }).Evaluate().Model is { Reserved: 0 });
        Check(a.TryWith(default, out var retained, out _) && retained == a);
        Check(a.TryWith(new() { Reserved = default }, out var cleared, out _) && cleared is { Reserved: 0 });

        var day = new DateOnly(2028, 2, 29);
        var express = Dispatch.Create(Service.Express, day);
        var draft = new Dispatch.Partial { Method = express.Method, ShipDate = express.ShipDate };
        Check((new Dispatch.Partial { Method = Service.Express }).Evaluate().Missing is ["ShipDate"]);
        Check(express.TryWith(default, out var kept, out _) && kept?.ShipDate == day);
        var removed = (draft with { ShipDate = null }).Evaluate();
        Check(removed is { Model: null, Missing.Count: 0 });
        Check(!express.TryWith(new() { ShipDate = null }, out var rejected, out var why) && rejected is null);
        Check(Diagnostics(why) == "CanShip(Method,ShipDate)" && Diagnostics(removed.Violations) == Diagnostics(why));
        var repaired = (draft with { Method = default, ShipDate = null }).Evaluate();
        Check(express.TryWith(new() { Method = default, ShipDate = null }, out var final, out _));
        Check(final is { Method: Service.Standard, ShipDate: null } && repaired.Model == final && express.ShipDate == day);

        foreach (Action action in new Action[] {
            () => SetCapacity(null!, 7, out _, out _),
            () => SetQuantity(null!, 4, out _, out _),
            () => ((Budget)null!).TryWith(new() { Minimum = 5, Capacity = 6, Allocated = 3 }, out _, out _)
        })
        {
            try { action(); }
            catch (ArgumentNullException error) when (error.ParamName == "source") { continue; }
            throw new Exception("Missing original accepted");
        }
        Console.WriteLine("PASS omitted, explicit zero, explicit null, joint correction, absent source");
    }

    static void Main()
    {
        Console.WriteLine($".NET {Environment.Version}");
        Updates();
        Counterexamples();
        Console.WriteLine("PASS 11 updates x 4 variants");
    }
}
