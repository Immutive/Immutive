using System.Diagnostics;
using ConfigurationEditor;

internal readonly record struct Input(int Minimum, int Capacity, int Allocated)
{
    // Independent oracle from the user guide. Minimum may exceed Allocated.
    internal bool Expected => Minimum >= 1 && Allocated >= 1 &&
        Math.Max(Minimum, Allocated) <= Capacity && Capacity <= 64;

    internal bool Accepts => Budget.TryCreate(Minimum, Capacity, Allocated, out _, out _);

    internal void Replay()
    {
        var settings = Settings.Accept(new(new(Minimum, Capacity), [new(1, "jobs", Allocated)]));
        if (Accepts != Expected || (settings != null) != Expected)
            throw new Exception($"Budget or single-queue replay mismatch: {this}");
    }
}

internal static class Experiment
{
    private static void Main(string[] args)
    {
        if (args is ["--impact"]) { Impact.Run(); return; }
        if (args is ["--aggregate"]) { Aggregate.Run(); return; }
        if (args is ["--presence"]) { Presence.Run(); return; }
        if (args is ["--orders"]) { Presence.Cases(); OrderChecks.Run(); OrderChecks.Automatic(); return; }
        if (args is ["--rows"]) { RowChecks.Run(); return; }
        if (args is ["--auto"]) { CounterexampleChecks.Run(); OrderChecks.Automatic(); RowChecks.Run(); return; }
        if (args.Length != 0) throw new ArgumentException("Expected no arguments, --impact, --aggregate, --presence, --orders, --rows or --auto.");
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        void Report(string phase)
        {
            watch.Stop();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Console.WriteLine($"{phase}: {watch.Elapsed.TotalMilliseconds:F2} ms, {bytes} managed B");
        }

        using var stream = typeof(Experiment).Assembly.GetManifestResourceStream("Model.cs")!;
        string source = new StreamReader(stream).ReadToEnd();
        string Variant(string replacement)
        {
            const string before = "allocated <= capacity";
            if (!source.Contains(before)) throw new Exception("Example changed. Recheck variants.");
            return IntegerSource.BudgetRules(source.Replace(before, replacement));
        }
        var contract = IntegerSource.BudgetRules(source);
        var strict = Variant("allocated < capacity");
        var reversed = Variant("capacity >= allocated && (allocated <= capacity || capacity < allocated)");
        var remapped = IntegerSource.BudgetRules(source
            .Replace("nameof(Allocated), nameof(Capacity)", "nameof(Capacity), nameof(Allocated)")
            .Replace("allocated <= capacity", "capacity <= allocated"));
        Report("Roslyn extraction (four models)");
        Console.WriteLine(contract);
        allocated = GC.GetAllocatedBytesForCurrentThread();
        watch.Restart();
        using var solver = new Solver();
        solver.Run($"""
            (set-option :timeout 2000)
            (declare-const m Int) (declare-const c Int) (declare-const a Int)
            (define-fun int32 ((x Int)) Bool (<= (- 2147483648) x 2147483647))
            (assert (and (int32 m) (int32 c) (int32 a)))
            (define-fun budget ((Minimum Int) (Capacity Int) (Allocated Int)) Bool {contract})
            (define-fun strict ((Minimum Int) (Capacity Int) (Allocated Int)) Bool {strict})
            (define-fun reversed ((Minimum Int) (Capacity Int) (Allocated Int)) Bool {reversed})
            (define-fun remapped ((Minimum Int) (Capacity Int) (Allocated Int)) Bool {remapped})
            (define-fun valid () Bool (budget m c a))
            (define-fun expected () Bool (and (<= 1 m) (<= 1 a) (<= (ite (> m a) m a) c) (<= c 64)))
            """);
        int sat = 0, unsat = 0;
        void Query(string name, string condition, Func<Input, bool>? replay = null)
        {
            var input = solver.Witness(condition);
            if (input is Input witness && replay != null)
            {
                witness.Replay();
                if (!replay(witness)) throw new Exception($"Bad witness: {name}");
                Console.WriteLine($"SAT {name} {witness}");
                sat++;
            }
            else if (input == null && replay == null)
            {
                Console.WriteLine($"UNSAT {name}");
                unsat++;
            }
            else throw new Exception($"Unexpected result: {name} {input}");
        }

        Query("nonempty", "valid", p => p.Accepts);
        Query("guide mismatch", "(xor valid expected)");
        Query("contradiction", "(and valid (>= m 8) (<= c 7))");
        Query("redundant upper bound", "(and (<= 1 m c 64) (<= 1 a c) (not valid))");
        Query("independent order rule", "(and (<= 1 m 64) (<= 1 a c 64) (not valid))",
            p => p.Minimum is >= 1 and <= 64 && p.Allocated >= 1 && p.Allocated <= p.Capacity &&
                p.Capacity <= 64 && !p.Accepts && p.Minimum > p.Capacity);
        Query("equivalence", "(xor valid (reversed m c a))");
        Query("attribute parameter order", "(xor valid (remapped m c a))");
        Query("old only", "(and valid (not (strict m c a)))",
            p => p.Accepts && !(p.Allocated < p.Capacity));
        Query("strict only", "(and (strict m c a) (not valid))");
        // c - 1 is safe for every valid input. No unchecked arithmetic is inferred from arbitrary code.
        Query("guarded decrease", "(and valid (< m c) (< a c) (not (budget m (- c 1) a)))");
        Query("missing guard", "(and valid (< m c) (not (budget m (- c 1) a)))",
            p => p.Accepts && p.Minimum < p.Capacity && !(p with { Capacity = checked(p.Capacity - 1) }).Accepts);
        Report($"Z3 + replay ({sat} SAT, {unsat} UNSAT)");

        // Convert a projection back to discrete choices. Never fill holes with min/max.
        bool Project(int c, bool exclude13)
        {
            var constraint = exclude13 ? "(not (= c 13))" : "true";
            var result = solver.Witness($"(and valid (= m 2) (= c {c}) (= a 8) {constraint})");
            if (result is Input p && p != new Input(2, c, 8)) throw new Exception("Projection witness");
            return result != null;
        }
        static bool TryApp(int c, bool exclude13)
        {
            var app = Settings.Accept(new(new(2, c), [new(1, "A", 5), new(2, "B", 3)]));
            return app != null && !(exclude13 && c == 13);
        }
        void Choices(string method, Func<int, bool, bool> allows)
        {
            allocated = GC.GetAllocatedBytesForCurrentThread();
            watch.Restart();
            foreach (bool exclude13 in new[] { false, true })
            for (int c = 1; c <= 64; c++)
                if (allows(c, exclude13) != (c >= 8 && !(exclude13 && c == 13)))
                    throw new Exception($"Projection mismatch: {method}, {c}, {exclude13}");
            Report($"128 choices via {method}");
        }
        Project(8, false);
        TryApp(8, false);
        Choices("Settings.Accept", TryApp);
        Choices("Z3", Project);

        foreach (var unsupported in new[] { "checked(allocated + 1) <= capacity",
            "unchecked(allocated + 1) <= capacity", "(double)allocated <= capacity",
            "System.Math.Abs(allocated) <= capacity",
            "allocated <= capacity || System.Math.Abs(allocated) <= capacity" })
        {
            try { Variant(unsupported); throw new Exception("Unexpected support: " + unsupported); }
            catch (NotSupportedException) { Console.WriteLine($"UNSUPPORTED {unsupported}"); }
        }

        // Compare generated C# with the independent oracle on the whole small cube and extreme values.
        int[] values = [int.MinValue, .. Enumerable.Range(0, 66), int.MaxValue];
        int tested = 0, accepted = 0, lost = 0;
        allocated = GC.GetAllocatedBytesForCurrentThread();
        watch.Restart();
        foreach (int m in values)
        foreach (int c in values)
        foreach (int a in values)
        {
            var p = new Input(m, c, a);
            if (p.Accepts != p.Expected) throw new Exception($"Generated code mismatch: {p}");
            tested++;
            if (!p.Expected) continue;
            accepted++;
            if (a == c) lost++;
        }
        if (accepted != 89440 || lost != 2080) throw new Exception("Unexpected model counts");
        Report($"C# {tested} checks, {accepted} accepted, {lost} lost");
        Console.WriteLine($"Peak RSS {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0:F2} MiB");
    }
}
