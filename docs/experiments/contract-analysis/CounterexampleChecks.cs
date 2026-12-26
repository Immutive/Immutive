using Point = Counterexamples.Point;

// Oracles live outside the search. Check the property of each returned point,
// since a different solver version may choose another valid witness.
internal static class CounterexampleChecks
{
    internal static void Run()
    {
        string settings = Impact.Resource("Model.cs"), business = Impact.Resource("Business.cs");
        var budget = IntegerSource.Read(settings, false);
        var stock = IntegerSource.Read(business, true);
        using var budgets = new Counterexamples(budget);
        using var allocations = new Counterexamples(stock);

        static void Verify(IntegerSource source, Dictionary<string, Point?> results,
            Func<int, int, int, Dictionary<string, bool>> rules, params string[] implied)
        {
            Console.WriteLine($"{source.Name} ({string.Join(", ", source.Axes)})");
            if (!results.Keys.ToHashSet().SetEquals(rules(0, 0, 0).Keys) ||
                !results.Where(pair => pair.Value == null).Select(pair => pair.Key).ToHashSet().SetEquals(implied))
                throw new Exception("Unexpected independent bounds or invariants.");
            foreach (var (label, point) in results)
            {
                if (point is not { } p) { Console.WriteLine($"UNSAT isolate {label}"); continue; }
                var failed = rules(p.X, p.Y, p.Z).Where(r => !r.Value).Select(r => r.Key);
                if (!failed.SequenceEqual([label])) throw new Exception($"Wrong violation: {label} {p}");
                Console.WriteLine($"SAT isolate {label} {p} (C# replayed)");
            }
        }

        Verify(budget, budgets.Isolate(), (m, c, a) => new()
        {
            ["Minimum.min"] = m >= 1, ["Minimum.max"] = m <= 64,
            ["Capacity.min"] = c >= 1, ["Capacity.max"] = c <= 64,
            ["Allocated.min"] = a >= 1, ["Allocated.max"] = a <= 64,
            ["Ordered"] = m <= c, ["Fits"] = a <= c
        }, "Minimum.max", "Capacity.min", "Allocated.max");

        var inventory = allocations.Isolate();
        Verify(stock, inventory, (h, r, q) => new()
        {
            ["OnHand.min"] = h >= 0, ["OnHand.max"] = h <= 100,
            ["Reserved.min"] = r >= 0, ["Reserved.max"] = r <= 100,
            ["Quantity.min"] = q >= 1, ["Quantity.max"] = q <= 100,
            ["Fits"] = unchecked(r + q) <= h
        }, "OnHand.min");
        foreach (var key in new[] { "Reserved.max", "Quantity.max" })
            if (inventory[key] is not { } p || (long)p.Y + p.Z <= int.MaxValue)
                throw new Exception($"Overflow witness missing for {key}.");

        var capped = IntegerSource.Read(Impact.ReplaceOnce(settings, "Range(1, 64)] public int Capacity",
            "Range(1, 32)] public int Capacity"), false);
        var strict = IntegerSource.Read(Impact.ReplaceOnce(business,
            "reserved + quantity <= onHand", "reserved + quantity < onHand"), true);
        var equivalent = IntegerSource.Read(Impact.ReplaceOnce(settings,
            "allocated <= capacity", "capacity >= allocated"), false);
        var wider = IntegerSource.Read(Impact.ReplaceOnce(business, "Range(1, 100)", "Range(1, int.MaxValue)"), true);
        var limit = budgets.Compare(capped);
        var order = allocations.Compare(strict);
        var change = allocations.Compare(wider);
        if (limit is not ({ Y: > 32 }, null) || order is not ({ } full, null) || full.X != full.Y + full.Z ||
            change is not (null, { } extra) || extra.Z <= 100 || (long)extra.Y + extra.Z <= int.MaxValue ||
            budgets.Compare(equivalent) != (null, null))
            throw new Exception("Unexpected acceptance difference.");
        Console.WriteLine($"Budget cap lost {limit.Lost}, Allocation strict lost {order.Lost}, wider gained {change.Gained}");
        Console.WriteLine("UNSAT opposite directions and both directions for an equivalent rewrite.");

        using var limited = new Counterexamples(capped);
        var both = limited.Compare(IntegerSource.Read(Impact.ReplaceOnce(settings,
            "allocated <= capacity", "allocated < capacity"), false));
        if (both is not ({ Y: <= 32 } lost, { Y: > 32 } gained) || lost.Z != lost.Y || gained.Z >= gained.Y)
            throw new Exception("Expected both directions for a mixed change.");
        Console.WriteLine($"Budget mixed change lost {lost}, gained {gained} (C# replayed).");

        try { budgets.Compare(stock); throw new Exception("Mismatched axes accepted."); }
        catch (NotSupportedException) { }
        try
        {
            using var impossible = new Counterexamples(IntegerSource.Read(Impact.ReplaceOnce(settings,
                "allocated <= capacity", "allocated < capacity && capacity < allocated"), false));
            throw new Exception("Empty contract went undetected.");
        }
        catch (InvalidOperationException e) when (e.Message == "Empty contract: Budget") { }
        Console.WriteLine("Mismatched models and an empty contract excluded.");
    }
}
