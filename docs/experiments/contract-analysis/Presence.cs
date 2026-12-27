using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using ConfigurationEditor;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class Presence
{
    private enum Result { Accepted, Rejected, NullReference, JsonException }
    internal delegate string? Add(long id, bool missing, string? customer, int?[]? units,
        string? json = null, int? expectedLength = null, bool occupied = false);

    // Compile the application's Book.Add and Catalog without a database. Keep
    // the generated allocation checks, omitting editor and analyzer attributes.
    internal static T CompileOrder<T>(string ledger, string replay, Action<Compilation>? inspect = null)
        where T : Delegate
    {
        string Record(string file, string name)
        {
            var root = CSharpSyntaxTree.ParseText(file == "Ledger.cs" ? ledger : Impact.Resource(file)).GetRoot();
            var record = root.DescendantNodes().OfType<RecordDeclarationSyntax>()
                .Single(r => r.Identifier.ValueText == name);
            // Never silently remove a new serialization attribute or pick one side of an #if.
            if (root.ContainsDirectives || record.AttributeLists.Any(list => list.Target != null ||
                list.Attributes.Any(a => a.ToString() is not ("Immutable" or "GenerateStructureEdits"
                    or "GenerateStructureSchema(\"order\")"))))
                throw new NotSupportedException($"Review the replay of {name} before removing its attributes.");
            return record.WithAttributeLists(default).ToFullString();
        }

        var allocation = IntegerSource.Read(Impact.Resource("Business.cs"), stock: true);
        string code = $$"""
            using System;
            using System.Collections.Immutable;
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;
            using System.Linq;
            using System.IO;
            using System.Text.Json;
            using Immutive.Invariants;
            using Immutive.StructuralView;
            using Immutive.StructuralView.Editing;
            using Immutive.ValueCollections;
            {{Impact.Resource("Catalog.cs")}}
            [GenerateInvariantFactory]
            public sealed partial record Allocation { {{allocation.Members}} }
            {{Record("Business.cs", "Line")}}
            {{Record("Business.cs", "Draft")}}
            {{Record("Business.cs", "Order")}}
            {{Record("Ledger.cs", "Book")}}

            {{replay}}
            """;
        return IntegerSource.CompileReplay<T>(code, "BusinessDataManagement.Replay",
            ["System.Collections.Immutable.dll", "System.Linq.dll", "System.Text.Json.dll", "System.Memory.dll",
             "Immutive.StructuralView.dll", "Immutive.StructuralView.Editing.dll", "Immutive.ValueCollections.dll"], inspect);
    }

    internal static Add Order(string ledger, Action<Compilation>? inspect = null) =>
        CompileOrder<Add>(ledger, """
            public static class Replay
            {
                private static readonly Catalog Products = new([.. Enumerable.Range(1, Catalog.Size)
                    .Select(i => new Product(i, "File", 0, 1, 100))]);
                public static string? Accept(long id, bool missing, string? customer, int?[]? units,
                    string? json, int? expectedLength, bool occupied)
                {
                    Draft? draft;
                    if (json != null)
                    {
                        draft = JsonSerializer.Deserialize<Draft>(json);
                        int? n = draft == null ? null : draft.Lines.IsDefault ? -1 : draft.Lines.Length;
                        if (n != expectedLength) throw new Exception("Unexpected decoded order shape.");
                        if (draft == null) return "Missing JSON draft.";
                    }
                    // Each row gets a distinct SKU so stock cannot mask a missing count limit.
                    else draft = missing ? null : new Draft(customer!, units == null ? default :
                        [.. units.Select((q, i) => q == null ? null! : new Line(i + 1, i + 1, q.Value))]);
                    var before = Book.Empty;
                    if (occupied && Book.Empty.Add(Products, id, new("B", [new(1, 1, 1)]), out before) != null)
                        throw new Exception("Failed to reserve the order number.");
                    var error = before.Add(Products, id, draft!, out var after);
                    if (error != null && !ReferenceEquals(after, before)) throw new Exception("Partial publication.");
                    return error;
                }
            }
            """, inspect);

    private static Result Observe(Func<bool> operation)
    {
        try { return operation() ? Result.Accepted : Result.Rejected; }
        catch (NullReferenceException) { return Result.NullReference; }
        catch (JsonException) { return Result.JsonException; }
    }

    // Only the prefix through the array guard. next short-circuits reject (0),
    // exception (2) and opaque (3). Continue (1) never implies a valid draft.
    private static void Prefix(bool order, int limit)
    {
        var (guard, swapped) = ArrayGuard.Check(order);
        static string Checks(ArrayGuard g) => g.LengthFirst ? "lengthCheck initialized" : "initialized lengthCheck";
        using var solver = new Solver();
        solver.Run($"""
            (set-option :timeout 2000)
            (declare-const idOK Bool)
            (declare-const missing Bool)
            (declare-const poolMissing Bool)
            (declare-const meta Int)
            (declare-const n Int)
            (assert (or (= meta 0) (= meta 1) (= meta 3)))
            (assert (and (<= (- 1) n) (<= n 2147483647)))
            (define-fun next ((x Int) (y Int)) Int (ite (= x 1) y x))
            (define-fun outer () Int {(order ? "(ite idOK (ite missing 2 meta) 0)" : "(ite missing 0 (ite poolMissing 0 1))")})
            (define-fun initialized () Int (ite (> n 0) 1 0))
            (define-fun lengthCheck () Int (ite (= n (- 1)) 2 (ite (> n {guard.Limit}) 0 1)))
            (define-fun current () Int (next outer (next {Checks(guard)})))
            (define-fun swapped () Int (next outer (next {Checks(swapped)})))
            (define-fun reached () Bool (and {(order ? "idOK" : "true")} (not missing)))
            (define-fun start () Bool (and reached {(order ? "(= meta 1)" : "(not poolMissing)")}))
            """);

        // Independent decision table. For each status, any deviation is a counterexample.
        string mismatch = $"""
            (or (distinct (= current 1) (and start (<= 1 n {limit})))
                (distinct (= current 2) {(order ? "(and idOK missing)" : "false")})
                (distinct (= current 3) {(order ? "(and reached (= meta 3))" : "false")})
                (distinct swapped (ite (and start (= n (- 1))) 2 current)))
            """;
        if (solver.Satisfiable(solver.Run($"(push) (assert {mismatch}) (check-sat)")))
            throw new Exception("Unsound guard abstraction.");
        solver.Run("(pop)");
        if (!solver.Satisfiable(solver.Run("(assert (and (= current 0) (= swapped 2))) (check-sat)")))
            throw new Exception("Missing guard-order counterexample.");
        ImmutableArray<int> rows = default;
        if (Observe(() => !(rows.IsDefaultOrEmpty || rows.Length > limit)) != Result.Rejected ||
            Observe(() => !(rows.Length > limit || rows.IsDefaultOrEmpty)) != Result.NullReference)
            throw new Exception("Guard-order replay mismatch.");
        Console.WriteLine($"limit {limit}: prefix mismatch UNSAT; swapped guard SAT, default throws in C#");
    }

    internal static void Run()
    {
        Prefix(false, 32);
        Prefix(true, 100);
        Cases();
    }

    internal static void Cases()
    {
        var replay = Order(Impact.Resource("Ledger.cs"));
        bool add(long id, bool missing, string? customer, int?[]? units,
            string? json = null, int? expectedLength = null, bool occupied = false) =>
            replay(id, missing, customer, units, json, expectedLength, occupied) == null;
        int total = 0, accepted = 0, rejected = 0;
        void Check(Result expected, Func<bool> operation)
        {
            total++;
            var actual = Observe(operation);
            if (actual == Result.Accepted) accepted++;
            if (actual == Result.Rejected) rejected++;
            if (expected != actual) throw new Exception($"Presence case {total}: expected {expected}, got {actual}.");
        }

        static bool Configure(string? name, int?[]? units) =>
            Settings.Accept(new(new(1, 64), units == null ? default :
                [.. units.Select((q, i) => q == null ? null! : new QueueRule(i + 1, name!, q.Value))])) != null;
        const Result yes = Result.Accepted, no = Result.Rejected;
        Check(no, () => Settings.Accept(null) != null);
        Check(no, () => Settings.Accept(new(null!, default)) != null);
        Check(no, () => Settings.Accept(new(null!, [new(1, "A", 1)])) != null);
        Check(no, () => add(-1, true, null, null));
        Check(no, () => add(0, true, null, null));
        Check(no, () => add(1, true, null, null, occupied: true));
        Check(Result.NullReference, () => add(1, true, null, null));

        (int?[]? rows, Result config, Result order)[] inputs = [
            (null, no, no), ([], no, no), ([null], no, no), ([1, null], no, no),
            ([0], no, no), ([1], yes, yes), ([1, 1], yes, yes),
            (Ones(32), yes, yes), (Ones(33), no, yes), (Ones(100), no, yes), (Ones(101), no, no)
        ];
        static int?[] Ones(int count) => [.. Enumerable.Repeat<int?>(1, count)];
        foreach (var (rows, config, order) in inputs)
        {
            Check(config, () => Configure("A", rows));
            Check(order, () => add(1, false, "A", rows));
        }
        (string? value, Result config, Result order)[] names = [
            (null, no, no), ("", no, no), (" ", no, no), (" A", no, no), ("A\0", no, no),
            ("\ud800", no, no), ("\udc00", no, no), ("\U0001f600", yes, yes),
            (new('a', 40), yes, yes), (new('a', 41), no, yes), (new('a', 60), no, yes), (new('a', 61), no, no)
        ];
        foreach (var (value, config, order) in names)
        {
            Check(config, () => Configure(value, [1]));
            Check(order, () => add(1, false, value, [1]));
        }

        const string pool = """{"version":2,"pool":{"minimum":1,"capacity":64}}""";
        const string customer = """{"Customer":"A"}""";
        const string queue = """{"id":1,"name":"A","slots":1}""";
        const string line = """{"Id":1,"Product":1,"Quantity":1}""";
        Check(no, () => Import("null"));
        Check(no, () => Load("null", null));
        Check(no, () => Import($$"""{"version":2,"queues":[{{queue}}]}"""));
        Check(no, () => Import($$"""{"version":2,"pool":null,"queues":[{{queue}}]}"""));
        Check(no, () => Load($$"""{"Lines":[{{line}}]}""", 1));
        Check(no, () => Load($$"""{"Customer":null,"Lines":[{{line}}]}""", 1));
        (string? array, int? length, Result config, Result order)[] fields = [
            (null, -1, no, no), ("null", null, no, Result.JsonException), ("[]", 0, no, no),
            ("[null]", 1, no, no), ("[ROW,null]", 2, no, no), ("[ROW]", 1, yes, yes)
        ];
        foreach (var (array, length, config, order) in fields)
        {
            Check(config, () => Import(WithArray(pool, "queues", queue)));
            Check(order, () => Load(WithArray(customer, "Lines", line), length));
            string WithArray(string root, string key, string row) =>
                array == null ? root : root[..^1] + $",\"{key}\":{array.Replace("ROW", row)}" + "}";
        }
        static bool Import(string json) => Documents.Import(Encoding.UTF8.GetBytes(json)) != null;
        bool Load(string json, int? length) => add(1, false, null, null, json, length);
        Console.WriteLine($"{total} C# cases matched: {accepted} accepted, {rejected} rejected, {total - accepted - rejected} exceptions.");
    }
}
