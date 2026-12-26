using System.Diagnostics;
using ConfigurationEditor;
using Rule = System.Func<int, int, int, bool>;

// Follow-up to #54. The application sources are read-only embedded fixtures.
// Both hypothetical changes are compiled in memory and never alter the examples.
internal static class Impact
{
    internal static string Resource(string name)
    {
        using var reader = new StreamReader(typeof(Impact).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    internal static string ReplaceOnce(string source, string before, string after)
    {
        int index = source.IndexOf(before, StringComparison.Ordinal);
        if (index < 0 || index != source.LastIndexOf(before, StringComparison.Ordinal))
            throw new InvalidOperationException($"Recheck the example before changing '{before}'.");
        return source.Replace(before, after, StringComparison.Ordinal);
    }

    internal static void Run()
    {
        var watch = Stopwatch.StartNew();
        long initial = GC.GetAllocatedBytesForCurrentThread();
        string business = Resource("Business.cs"), settings = Resource("Model.cs");
        const string policy = "reserved + quantity <= onHand";
        const string max = "Range(1, 100)";
        var stock = IntegerSource.Read(business, true);
        var strict = IntegerSource.Read(ReplaceOnce(business, policy, "reserved + quantity < onHand"), true);
        var relaxed = IntegerSource.Read(ReplaceOnce(business, max, "Range(1, int.MaxValue)"), true);
        var budget = IntegerSource.Read(settings, false);
        var capped = IntegerSource.Read(ReplaceOnce(settings, "Range(1, 64)] public int Capacity",
            "Range(1, 32)] public int Capacity"), false);

        var currentStock = stock.Compile();
        var strictStock = strict.Compile();
        var relaxedStock = relaxed.Compile();
        var cappedBudget = capped.Compile();
        static bool CurrentBudget(int m, int c, int a) => Budget.TryCreate(m, c, a, out _, out _);
        void Report(string stage)
        {
            long now = GC.GetAllocatedBytesForCurrentThread();
            Console.WriteLine($"{stage}: {watch.Elapsed.TotalMilliseconds:F2} ms, {now - initial} managed B");
            initial = GC.GetAllocatedBytesForCurrentThread();
            watch.Restart();
        }
        Report("Extract five contracts + generate four factories");

        using var solver = new Solver();
        solver.Run($"""
            (set-option :timeout 2000)
            (declare-const x Int) (declare-const y Int) (declare-const z Int)
            (define-fun int32 ((n Int)) Bool (<= (- 2147483648) n 2147483647))
            (assert (and (int32 x) (int32 y) (int32 z)))
            (define-fun add32 ((l Int) (r Int)) Int
                (- (mod (+ l r 2147483648) 4294967296) 2147483648))
            (define-fun stock ((OnHand Int) (Reserved Int) (Quantity Int)) Bool {stock.Formula})
            (define-fun strict ((OnHand Int) (Reserved Int) (Quantity Int)) Bool {strict.Formula})
            (define-fun relaxed ((OnHand Int) (Reserved Int) (Quantity Int)) Bool {relaxed.Formula})
            (define-fun budget ((Minimum Int) (Capacity Int) (Allocated Int)) Bool {budget.Formula})
            (define-fun capped ((Minimum Int) (Capacity Int) (Allocated Int)) Bool {capped.Formula})
            (define-fun oldStock () Bool (stock x y z))
            (define-fun newStock () Bool (strict x y z))
            (define-fun oldBudget () Bool (budget x y z))
            (define-fun newBudget () Bool (capped x y z))
            """);

        int sat = 0, unsat = 0;
        void Query(string label, string condition, Rule? check = null)
        {
            var witness = solver.Point(condition, "x", "y", "z");
            if (witness is { } p && check != null && check(p.First, p.Second, p.Third))
            {
                Console.WriteLine($"SAT {label} {p} (C# replayed)");
                sat++;
            }
            else if (witness is null && check == null)
            {
                Console.WriteLine($"UNSAT {label}");
                unsat++;
            }
            else throw new InvalidOperationException($"Unexpected outcome: {label} {witness}");
        }

        // x, y, z represent OnHand, Reserved (other orders), Quantity (sum for one SKU).
        Console.WriteLine("Allocation (OnHand, Reserved, Quantity) with <= changed to <");
        Query("stock vs mathematical availability", "(xor oldStock (and (<= x 100) (<= 0 y) (<= 1 z) (<= (+ y z) x)))");
        Query("stock lost iff fully allocated",
            "(xor (and oldStock (not newStock)) (and oldStock (= (+ y z) x)))");
        Query("stock gained", "(and newStock (not oldStock))");
        Query("stock minimum lost", "(and oldStock (not newStock) (= x 1))",
            (h, r, q) => (h, r, q) == (1, 0, 1) && currentStock(h, r, q) && !strictStock(h, r, q));
        Query("stock lost for item 1", "(and oldStock (not newStock) (= x 40) (= y 13))",
            (h, r, q) => (h, r, q) == (40, 13, 27) && currentStock(h, r, q) && !strictStock(h, r, q));
        Query("stock test case accepted by both", "(and oldStock newStock (= x 40) (= y 13) (= (+ y z 1) x))",
            (h, r, q) => (h, r, q) == (40, 13, 26) && currentStock(h, r, q) && strictStock(h, r, q));
        Query("stock contradiction: no available units", "(and oldStock (>= y x))");
        Query("stock redundant guard: reserved <= on hand", "(and oldStock (not (<= y x)))");
        Query("stock weakened bound allows overflow", "(and (relaxed x y z) (not oldStock) (= x 40) (= y 1))",
            (h, r, q) => (h, r, q) == (40, 1, int.MaxValue) && unchecked(r + q) == int.MinValue &&
                relaxedStock(h, r, q) && !currentStock(h, r, q));

        // x, y, z represent Minimum, Capacity, Allocated.
        Console.WriteLine("Budget (Minimum, Capacity, Allocated) with Capacity capped at 32");
        Query("budget lost iff capacity exceeds 32",
            "(xor (and oldBudget (not newBudget)) (and oldBudget (> y 32)))");
        Query("budget gained", "(and newBudget (not oldBudget))");
        Query("budget lost for 5 + 3 slots", "(and oldBudget (not newBudget) (= x 2) (= z 8))",
            (m, c, a) => m == 2 && c > 32 && a == 8 && CurrentBudget(m, c, a) && !cappedBudget(m, c, a)
                && Settings.Accept(new(new(m, c), [new(1, "A", 5), new(2, "B", 3)])) != null);
        Report($"Z3 + C# replay ({sat} SAT, {unsat} UNSAT)");

        // Return only values that can be used with the other fields fixed.
        // A partial result on UNKNOWN is never returned to the caller.
        int candidates = 0;
        void Choices(string name, string formula, int maxValue, Func<int, bool> replay, int from, int to)
        {
            var choices = new List<int>();
            for (int i = 0; i <= maxValue; i++)
            {
                bool valid = solver.Point(formula.Replace("?", i.ToString()), "x", "y", "z") != null;
                if (valid != replay(i) || valid != (i >= from && i <= to))
                    throw new Exception($"Candidate mismatch: {name} {i}");
                candidates++;
                if (valid) choices.Add(i);
            }
            Console.WriteLine($"FINITE {name}: {string.Join(',', choices)}");
        }
        Choices("stock quantity", "(and oldStock (= x 40) (= y 13) (= z ?))", 100,
            q => currentStock(40, 13, q), 1, 27);
        Choices("strict quantity", "(and newStock (= x 40) (= y 13) (= z ?))", 100,
            q => strictStock(40, 13, q), 1, 26);
        Choices("full stock", "(and oldStock (= x 40) (= y 40) (= z ?))", 100,
            q => currentStock(40, 40, q), 1, 0);
        Choices("strict full stock", "(and newStock (= x 40) (= y 40) (= z ?))", 100,
            q => strictStock(40, 40, q), 1, 0);
        // Editing a second line for the same item. A line may not be empty,
        // even though adding zero would satisfy the aggregate rule.
        Choices("second line", "(and oldStock (= x 40) (= y 13) (>= ? 1) (= z (add32 10 ?)))", 100,
            line => line >= 1 && currentStock(40, 13, 10 + line), 1, 17);
        Choices("strict second line", "(and newStock (= x 40) (= y 13) (>= ? 1) (= z (add32 10 ?)))", 100,
            line => line >= 1 && strictStock(40, 13, 10 + line), 1, 16);
        Choices("budget capacity", "(and oldBudget (= x 2) (= y ?) (= z 8))", 64,
            c => CurrentBudget(2, c, 8), 8, 64);
        Choices("capped capacity", "(and newBudget (= x 2) (= y ?) (= z 8))", 64,
            c => cappedBudget(2, c, 8), 8, 32);
        Report($"Z3 + C# replay of {candidates} candidates");

        // Independent decision tables over the complete small domains, adjacent
        // invalid values and both Int32 limits. Never use a model's own predicate as its oracle.
        Enumerate("stock", 100, currentStock, strictStock,
            (h, r, q) => h <= 100 && r >= 0 && q >= 1 && q <= (long)h - r,
            (h, r, q) => q == (long)h - r, 171700, 5050);
        Enumerate("budget", 64, CurrentBudget, cappedBudget,
            (m, c, a) => new Input(m, c, a).Expected, (_,c,_) => c > 32, 89440, 78000);
        Report("C# exhaustive small cubes + extremes");
        foreach (string replacement in new[] { "checked(reserved + quantity) <= onHand", "(long)reserved + quantity <= onHand",
            "(decimal)reserved + quantity <= onHand", "(double)reserved + quantity <= onHand",
            "reserved <= onHand || System.Math.Abs(quantity) <= onHand" })
            Reject(ReplaceOnce(business, policy, replacement), replacement);
        foreach (string replacement in new[] { "int?", "int[]" })
            Reject(ReplaceOnce(business, "public int Quantity", $"public {replacement} Quantity"), replacement);
        Reject(ReplaceOnce(business, "nameof(Quantity)", "nameof(Reserved)"), "duplicate rule input");
        Reject(ReplaceOnce(business, "Code = \"Stock\"", "Code = \" \""), "blank diagnostic code");
        Reject(ReplaceOnce(business, "GenerateInvariantFactory]", "GenerateInvariantFactory, Obsolete]"),
            "additional attribute");
        Reject(ReplaceOnce(business, max, "Range(1, 100, MaximumIsExclusive = true)"), "exclusive range");
        Reject(business + "\npublic sealed partial record Allocation;", "second declaration in fixture");

        // Negative control, not a production query. A resource limit must
        // interrupt a proof instead of being mapped to an empty set.
        string limited = solver.Run("(push) (assert oldStock) (set-option :rlimit 1) (check-sat)");
        try
        {
            solver.Satisfiable(limited);
            throw new Exception("Expected UNKNOWN from the resource-limited query.");
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("UNKNOWN ", StringComparison.Ordinal))
        {
            Console.WriteLine($"CONTROL {ex.Message}");
        }
        finally { solver.Run("(set-option :rlimit 0) (pop)"); }
        Console.WriteLine($"Peak RSS {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0:F2} MiB");
    }

    private static void Reject(string source, string description)
    {
        try { IntegerSource.Read(source, true); }
        catch (NotSupportedException) { Console.WriteLine($"UNSUPPORTED {description}"); return; }
        throw new Exception("Unexpected support: " + description);
    }

    private static void Enumerate(string name, int max, Rule current, Rule candidate,
        Rule expected, Rule removed, int accepted, int lost)
    {
        int[] values = [int.MinValue, .. Enumerable.Range(-1, max + 3), int.MaxValue];
        int total = 0, count = 0, losses = 0;
        foreach (int x in values)
        foreach (int y in values)
        foreach (int z in values)
        {
            bool valid = current(x, y, z), revised = candidate(x, y, z);
            total++;
            if (valid != expected(x, y, z) || revised != (valid && !removed(x, y, z)))
                throw new Exception($"Unexpected result {name} {(x, y, z)}");
            if (valid) count++;
            if (valid && !revised) losses++;
        }
        if (count != accepted || losses != lost) throw new Exception($"Unexpected counts {name}");
        Console.WriteLine($"FINITE {name} {total} inputs, {count} accepted, {losses} lost");
    }
}
