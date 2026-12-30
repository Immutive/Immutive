using Microsoft.CodeAnalysis;
using static Immutive.Invariants.InvariantQuery;

// The solver is an optional check over these fixtures. It never authorizes an order.
internal static class Conflicts
{
    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Unexpected decision.");
    }

    public static void Run(string mode)
    {
        if (mode is not ("local" or "z3")) throw new ArgumentException(nameof(mode));
        using var solver = mode == "z3" ? new Solver() : null;
        solver?.Run("""
            (set-option :timeout 2000)
            (define-fun add32 ((l Int) (r Int)) Int
                (- (mod (+ l r 2147483648) 4294967296) 2147483648))
            (declare-const Minimum Int) (declare-const Capacity Int) (declare-const Allocated Int)
            (declare-const OnHand Int) (declare-const Reserved Int) (declare-const Quantity Int)
            """);
        const string minimum = "[Invariant(nameof(Minimum))] static bool Min(int m) => m >= 8;";
        const string ceiling = "[Invariant(nameof(Capacity))] static bool Cap(int c) => c <= 7;";
        const string lot = "[Invariant(nameof(Quantity), Code = \"Limit\")] static bool Lot(int q) => q >= 41;";
        const string quota = "[Invariant(nameof(Quantity), Code = \"Limit\")] static bool Quota(int q) => q <= 40;";
        const string stock = "[Invariant(nameof(OnHand))] static bool Supply(int s) => s <= 40;";
        const string held = "[Invariant(nameof(Reserved))] static bool Held(int r) => r >= 10;";
        const string request = "[Invariant(nameof(Quantity))] static bool Request(int q) => q >= 31;";
        Test("queue", false, true, false);
        Test("queue conflict", false, false, true, minimum, ceiling);
        Test("queue fixed", false, true, false, minimum, ceiling.Replace("7;", "8;"));
        Test("order", true, true, false);
        Test("order conflict", true, false, true, lot, quota);
        Test("order fixed", true, true, false, lot, quota.Replace("40;", "41;"));
        Test("sum conflict", true, false, false, stock, held, request);
        Test("sum fixed", true, true, false, stock, held, request.Replace("31;", "30;"));

        void Test(string title, bool order, bool feasible, bool conflict, params string[] rules)
        {
            var original = Impact.Resource(order ? "Business.cs" : "Model.cs");
            var marker = order ? "reserved + quantity <= onHand;" : "allocated <= capacity;";
            string modified = Impact.ReplaceOnce(original, marker, marker + "\n" + string.Join("\n", rules));
            var contract = IntegerSource.Read(modified, order, rules.Length);
            List<Diagnostic> diagnostics = [];
            var check = contract.CompileCheck(diagnostics);
            bool Accept((int x, int y, int z) item) => check(item.x, item.y, item.z, out _);
            int count = 0, tested = 0;
            IEnumerable<(int, int, int)> Domain()
            {
                int first = order ? 0 : 1, last = order ? 100 : 64;
                for (int i = first; i <= last; i++)
                for (int j = first; j <= last; j++)
                for (int k = 1; k <= last; k++)
                    yield return (i, j, k);
            }
            foreach (var item in Domain()) { tested++; if (Accept(item)) count++; }
            Require((count > 0) == feasible && tested == (order ? 1020100 : 262144));
            var bounded = Scan(Domain(), t => Accept(t) ? "valid" : null, 100, 1);
            bool? external = null;
            if (solver != null)
            {
                var point = solver.Values(contract.Formula, contract.Axes);
                external = point != null;
                Require(external == feasible);
                if (point != null) Require(Accept((point[0], point[1], point[2])));
            }
            Console.WriteLine($"{title}: {count}/{tested}, Scan(100)={bounded.IsFeasible?.ToString() ?? "?"}, solver={external?.ToString() ?? "off"}, {string.Join(" ", diagnostics)}");
            Require(!diagnostics.Any(x => x.Id == "INV004"));
            Require(diagnostics.Count(x => x.Id == "INV005") == (conflict ? 1 : 0));
        }

        // A failed extraction or an unknown answer must not become a proof.
        try
        {
            IntegerSource.Read(Impact.ReplaceOnce(Impact.Resource("Model.cs"), "allocated <= capacity;",
                "allocated % 2 <= capacity;"), false);
            throw new Exception("Remainder translation unexpectedly enabled");
        }
        catch (NotSupportedException) { }
        if (solver != null)
        {
            try { solver.Satisfiable("unknown"); throw new Exception("Missing unknown"); }
            catch (InvalidOperationException e) when (e.Message.StartsWith("UNKNOWN", StringComparison.Ordinal)) { }
        }
    }
}
