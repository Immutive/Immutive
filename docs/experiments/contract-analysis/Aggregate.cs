using System.Diagnostics;
using ConfigurationEditor;

// Positive Int32 rows, one sum per SKU or one pool. The loop model is manual.
// Missing source fragments signal drift. Even when present they do not prove control flow.
internal static class Aggregate
{
    private const long Modulus = 1L << 32;

    internal static void Run()
    {
        var watch = Stopwatch.StartNew();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        string ledger = Impact.Resource("Ledger.cs"), settings = Impact.Resource("Model.cs");
        if (!ledger.Contains("internal const int Limit = 100;") ||
            !ledger.Contains("draft.Lines.Length > Limit") || !ledger.Contains("line.Quantity is < 1 or > 100") ||
            !ledger.Contains("totals[line.Product] = totals.GetValueOrDefault(line.Product) + line.Quantity;") ||
            Settings.MaxRows != 32 || !settings.Contains("draft.Queues.Length > MaxRows") ||
            !settings.Contains("row.Slots is < 1 or > 64") || !settings.Contains("sum += row.Slots;"))
            throw new NotSupportedException("Review the row guards and sum operations before replaying.");

        var stock = IntegerSource.Read(Impact.Resource("Business.cs"), true);
        var accept = stock.Compile();
        var budget = IntegerSource.Read(settings, false);
        using var solver = new Solver();
        solver.Run($"""
            (set-option :timeout 2000)
            (declare-const k Int) (declare-const s Int) (declare-const v Int) (declare-const last Int)
            (define-fun wrap ((t Int)) Int (- (mod (+ t 2147483648) 4294967296) 2147483648))
            (define-fun add32 ((l Int) (r Int)) Int (wrap (+ l r)))
            (define-fun stock ((OnHand Int) (Reserved Int) (Quantity Int)) Bool {stock.Formula})
            (define-fun budget ((Minimum Int) (Capacity Int) (Allocated Int)) Bool {budget.Formula})
            """);

        Verify(solver, "stock", 100, 100, "(stock 100 37 (wrap s))", q => accept(100, 37, q));
        Verify(solver, "budget", Settings.MaxRows, 64, "(budget 1 64 (wrap s))",
            q => Budget.TryCreate(1, 64, q, out _, out _));

        // The remaining 63 units apply per SKU. For distinct SKUs assume
        // independent but identical stock and reservations.
        int cases = 0;
        for (int a = 1; a <= 100; a++)
        for (int b = 1; b <= 100; b++)
        {
            if (accept(100, 37, a + b) != (b <= 63 - a) ||
                (accept(100, 37, a) && accept(100, 37, b)) != (Math.Max(a, b) <= 63))
                throw new Exception($"Stock mismatch for {a}, {b}");
            cases += 2;
        }

        // Actual settings commit including the length guard and last-row correction.
        for (int count = 1; count <= 33; count++)
        for (int last = 0; last <= 65; last++)
        {
            var draft = new Draft(new(1, 64),
                [.. Enumerable.Range(1, count).Select(i => new QueueRule(i, "Job", i == count ? last : 2))]);
            bool expected = count <= 32 && last >= 1 && last <= 64 - 2 * (count - 1);
            if ((Settings.Accept(draft) != null) != expected) throw new Exception($"Settings mismatch {count}, {last}");
            cases++;
        }
        // 32 vs 33 isolates the length guard. Also check the empty input.
        foreach (int count in new[] { 0, 32, 33 })
        {
            var draft = new Draft(new(1, 64), [.. Enumerable.Range(1, count).Select(i => new QueueRule(i, "Job", 1))]);
            if ((Settings.Accept(draft) != null) != (count == 32)) throw new Exception($"Length mismatch {count}");
            cases++;
        }
        Console.WriteLine($"FINITE {cases} C# decisions");
        Console.WriteLine($"Aggregate: {watch.Elapsed.TotalMilliseconds:F2} ms, " +
            $"{GC.GetAllocatedBytesForCurrentThread() - allocated} managed B");
    }

    private static void Verify(Solver solver, string name, int rows, int limit, string accepts, Func<int, bool> replay)
    {
        int safe = int.MaxValue / rows;
        int alias = checked((int)(Modulus / rows + 1));
        Console.WriteLine($"{name}: max sum {(long)rows * limit}, safe per row {safe}, first alias limit {alias}");

        void Prove(string label, string formula)
        {
            string answer = solver.Run($"(push) (assert {formula}) (check-sat)");
            try
            {
                if (solver.Satisfiable(answer)) throw new Exception($"Counterexample to {name} {label}");
            }
            finally { solver.Run("(pop)"); }
            Console.WriteLine($"UNSAT {label}");
        }

        // Base k = s = 0. After k rows the mathematical sum lies in [k, k * cap].
        // Check the induction step and bound each prefix before relying on Int32.
        foreach (int cap in new[] { limit, safe })
            Prove($"prefix step for {rows} x {cap}", $"""
                (and (<= 0 k) (< k {rows}) (<= k s (* k {cap})) (<= 1 v {cap})
                     (not (<= (+ k 1) (+ s v) (* (+ k 1) {cap}) 2147483647)))
                """);

        // The first overflow need not cause a false acceptance. Exclude all
        // wrapped totals under the preceding cap, even with nonuniform rows.
        Prove("accepted overflow below alias limit",
            $"(and (<= 2147483648 s (* {rows} {alias - 1})) {accepts})");

        Witness(rows, safe + 1, int.MaxValue + 1L, false);
        Witness(rows + 1, safe, int.MaxValue + 1L, false);
        Witness(rows, alias, Modulus + 1, true);

        void Witness(int count, int cap, long target, bool accepted)
        {
            // Largest allowed rows followed by one residual value.
            string expected = accepted ? accepts : $"(not {accepts})";
            var point = solver.Point($"""
                (and (= k {count - 1}) (= v {cap}) (<= 1 last v)
                     (= s (+ (* k v) last)) (= s {target}) {expected})
                """, "k", "v", "last") ?? throw new Exception($"No witness for {name} {target}");
            var input = Enumerable.Repeat(point.Second, point.First).Append(point.Third).ToArray();
            long exact = input.Sum(x => (long)x);
            int wrapped = input.Aggregate(0, (sum, x) => unchecked(sum + x));
            if (exact != target || wrapped != unchecked((int)target) || replay(wrapped) != accepted)
                throw new Exception($"Replay mismatch for {name} {point}");
            try
            {
                input.Aggregate(0, (sum, x) => checked(sum + x));
                throw new Exception("Missing checked overflow.");
            }
            catch (OverflowException) { }
            Console.WriteLine($"SAT {point.First} x {point.Second} + {point.Third} = {exact}, " +
                $"unchecked {wrapped}, factory {accepted}");
        }
    }
}
