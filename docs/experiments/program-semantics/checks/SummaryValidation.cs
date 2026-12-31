using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// A second consumer of the public relation. It does not call Evaluate, Compare,
// Verify, the DBM operations or the test subject. The specification is independent.
internal sealed class SummaryValidation
{
    private const string Library = """
        public static class Counter
        {
            public static int Step(ref int a, ref int b) { a = checked(a + 1); return b; }
            public static int Wrap(ref int a, ref int b) { a = unchecked(a + 1); return b; }
        }
        """;
    private const string Caller = """
        public static class Client
        {
            public static int Step(ref int a, ref int b) => Counter.Step(ref a, ref b);
            public static int Wrap(ref int a, ref int b) => Counter.Wrap(ref a, ref b);
            public static int F(int x) => Counter.Step(ref x, ref x);
            public static int Before(ref int a, ref int b) { a = 7; return Counter.Step(ref b, ref a); }
        }
        """;

    private readonly StringBuilder script = new("""
        ; summary validation
        (set-logic QF_LIA)
        (declare-const x Int)
        (declare-const y Int)
        (declare-const z Int)
        (define-fun i32 ((v Int)) Bool (and (<= (- 2147483648) v) (<= v 2147483647)))
        (assert (and (i32 x) (i32 y) (i32 z)))

        """);

    public static string Generate(string? spectre)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var validator = new SummaryValidation();
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            CSharpCompilation Compile(string name, string text, params MetadataReference[] references) =>
                CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(text, path: "subject.cs")],
                    [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. references],
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level));
            var all = Compile("All", Library + "\n" + Caller);
            var image = Emit(Compile("Lib", Library));
            var client = Compile("Use", Caller, MetadataReference.CreateFromImage(image));
            validator.Validate(new(all), $"{level} source", EvidenceKind.Source);
            validator.Validate(new(implementation: Emit(all)), $"{level} IL", EvidenceKind.IL);
            validator.Validate(new(client, image), $"{level} mixed", EvidenceKind.Source, EvidenceKind.IL);
        }
        if (spectre != null)
        {
            var bytes = File.ReadAllBytes(spectre);
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) !=
                "0c384d8433a6b40dfdbcae46e5977089765202287aff2c1022e614e7bc7239c9")
                throw new ArgumentException("Expected the SDK 10.0.405 Linux x64 dotnet-watch Spectre.Console.dll");
            var clamp = new AnalysisSession(implementation: bytes).Analyze("Spectre.Console.Int32Extensions.Clamp");
            validator.ValidateOne(clamp, "Spectre", "Clamp", [EvidenceKind.IL]);
        }
        validator.script.AppendLine(spectre == null ? "; complete" : "; complete with Spectre");
        return validator.script.ToString();
    }

    private static byte[] Emit(CSharpCompilation compilation)
    {
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        if (!result.Success) throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
        return output.ToArray();
    }

    private void Validate(AnalysisSession session, string path, params EvidenceKind[] evidence)
    {
        foreach (string name in new[] { "Step", "Wrap", "F", "Before" })
            ValidateOne(session.Analyze("Client." + name), path, name, evidence);
    }

    private static string Integer(long value)
    {
        string number = value.ToString(CultureInfo.InvariantCulture);
        return value < 0 ? $"(- {number[1..]})" : number;
    }

    // Mathematical integers throughout. Truncating an exported term to 32 bits
    // here would mask an erroneous offset differing by a multiple of 2^32.
    private static string Variable(int i, int arity) =>
        i == -1 ? "0" : (uint)i < arity ? "xyz"[i].ToString() : throw new InvalidOperationException("Bad slot");

    private sealed record Row(string Guard, string? Return, string[] After, string Accesses)
    {
        public static Row Export(Exit exit, int arity)
        {
            string V(int index) => Variable(index, arity);
            string Value(Term t) => $"(+ {V(t.Parameter)} {Integer(t.Offset)})";
            string guard = string.Join(" ", exit.Guard.Select(b =>
                $"(<= (- {V(b.Left)} {V(b.Right)}) {Integer(b.Maximum)})"));
            if (exit.After.Length != arity || exit.Overflow != (exit.ReturnValue == null) ||
                exit.Accesses.Any(a => (uint)a.Parameter >= arity || exit.Cells[a.Parameter] != a.Parameter))
                throw new InvalidOperationException("Invalid frame or noncanonical access");
            string events = string.Join(" ", exit.Accesses.Select(a => (a.Write ? "W" : "R") + a.Parameter));
            return new($"(and true {guard})", exit.ReturnValue is { } r ? Value(r) : null,
                [.. exit.After.Select(Value)], events);
        }
    }

    private void ValidateOne(Summary summary, string path, string name, EvidenceKind[] evidence)
    {
        bool[] signature = name switch { "F" => [false], "Clamp" => [false, false, false], _ => [true, true] };
        int[][] partitions = name switch { "F" => [[-1]], "Clamp" => [[-1, -1, -1]], _ => [[0, 0], [0, 1]] };
        string key = name == "Clamp" ? "Spectre.Console.Int32Extensions.Clamp" : "Client." + name;
        if (!summary.Complete || summary.Method != key || !summary.ByRef.SequenceEqual(signature) ||
            !summary.Dependencies.Select(d => d.Kind).ToHashSet().SetEquals(evidence) ||
            summary.Exits.Any(e => !partitions.Any(p => e.Cells.SequenceEqual(p))))
            throw new InvalidOperationException(summary.Reason ?? $"Bad signature, partition or evidence: {name}");

        foreach (var cells in partitions)
        {
            bool alias = cells is [0, 0];
            var rows = summary.Exits.Where(e => e.Cells.SequenceEqual(cells))
                .Select(e => Row.Export(e, cells.Length)).ToArray();
            string label = $"{path} {name} [{string.Join(",", cells)}]";
            script.AppendLine($"; exits {rows.Length} {label}");
            script.AppendLine("(push 1)");
            if (alias)
            {
                // Check the exported guard itself before restricting to legal tuples.
                Query($"(and (distinct x y) (not {Missing(rows)}))", false, label + " consistent alias guard");
                script.AppendLine("(assert (= x y))");
            }
            // Check equal-valued disjoint cells as well as the signed endpoints.
            Query("(and (= x (- 2147483648)) (= y x) (= z 2147483647))", true, label + " feasible inputs");
            Query(Missing(rows), false, label + " coverage");
            Query(Overlap(rows), false, label + " exclusivity");
            foreach (var (row, index) in rows.Select((r, i) => (r, i)))
            {
                Query(row.Guard, true, $"{label} reachable {index}");
                Query(Violation(name, alias, row), false, $"{label} postcondition {index}");
            }
            if (path == "Release source") Mutants(name, alias, rows);
            if (name == "Clamp")
            {
                var returns = rows.Where(r => r.Return != null).Select(r => $"(and {r.Guard} (distinct {r.Return} z))");
                Query($"(and (= x y) (> y z) (or false {string.Join(" ", returns)}))",
                    true, "Clamp reversed bounds control");
            }
            script.AppendLine("(pop 1)");
        }
    }

    private static string Missing(Row[] rows) => $"(not (or false {string.Join(" ", rows.Select(r => r.Guard))}))";
    private static string Overlap(Row[] rows) =>
        $"(> (+ 0 0 {string.Join(" ", rows.Select(r => $"(ite {r.Guard} 1 0)"))}) 1)";

    private static string Violation(string name, bool alias, Row row)
    {
        // Each branch describes the relation from the caller's initial state,
        // including writes already completed when a later instruction overflows.
        string Match(string? result, string events, params string[] after)
        {
            if ((result == null) != (row.Return == null) || events != row.Accesses) return "false";
            if (after.Length != row.After.Length) throw new InvalidOperationException("Bad spec arity");
            var tests = after.Select((value, i) => $"(= {row.After[i]} {value})");
            string valueTest = result == null ? "true" : $"(= {row.Return} {result})";
            return $"(and {valueTest} {string.Join(" ", tests)})";
        }
        string Success(string increment) => alias
            ? Match(increment, "R0 W0 R0", increment, increment)
            : Match("y", "R0 W0 R1", increment, "y");
        string expected = name switch
        {
            "Step" => $"(ite (= x 2147483647) {Match(null, "R0", "x", "y")} {Success("(+ x 1)")})",
            "Wrap" => Success("(- (mod (+ x 2147483649) 4294967296) 2147483648)"),
            "F" => $"(ite (= x 2147483647) {Match(null, "", "x")} {Match("(+ x 1)", "", "x")})",
            "Before" when alias => Match("8", "W0 R0 W0 R0", "8", "8"),
            "Before" => $"(ite (= y 2147483647) {Match(null, "W0 R1", "7", "y")} " +
                $"{Match("7", "W0 R1 W1 R0", "7", "(+ y 1)")})",
            "Clamp" => Match("(ite (<= x y) y (ite (>= x z) z x))", "", "x", "y", "z"),
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
        return $"(and {row.Guard} (not {expected}))";
    }

    // Corrupt the exported relation, leaving the specification unchanged.
    private void Mutants(string name, bool alias, Row[] rows)
    {
        if (name == "F")
        {
            var normal = rows.First(r => r.Return != null);
            Query(Missing([.. rows.Where(r => r.Return != null)]), true, "mutant lost failure");
            Query(Overlap([.. rows, normal]), true, "mutant duplicate exit");
            Query(Violation(name, alias, normal with { Return = $"(+ {normal.Return} 4294967296)" }),
                true, "mutant extra wrap");
        }
        if (name == "Before" && !alias)
        {
            var normal = rows.First(r => r.Return != null);
            var failure = rows.First(r => r.Return == null);
            Query(Violation(name, alias, normal with { Accesses = "R1 W0 W1 R0" }), true, "mutant moved write");
            Query(Violation(name, alias, failure with { After = ["x", "y"] }), true, "mutant rollback");
        }
        if (name == "Step" && alias)
            Query(Violation(name, alias, rows.First(r => r.Return != null) with { Return = "y" }),
                true, "mutant saved old aliased value");
    }

    private void Query(string test, bool sat, string label)
    {
        script.AppendLine("(push 1)").AppendLine($"(assert {test})")
            .AppendLine($"(check-sat) ; expected {(sat ? "sat" : "unsat")} {label}").AppendLine("(pop 1)");
    }
}
