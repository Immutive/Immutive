using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

// #626, issuecomment-8274728759. Bind and emit only. The concrete observations
// below come from the existing interpreter, never from running the targets.
internal static class HeapEffectChecks
{
    private static readonly string Library = $$"""
        public class Node
        {
            public Node Left, Right;
            public int Value;
            public Node() { }
            public Node(Node left, Node right) { Left = left; Right = right; }
            public virtual int Read() => Value;
        }
        public static class Started
        {
            static Started() { }
            public static int Get() => 1;
        }
        public static class Ops
        {
            static Node root;
            public static Node New() => new Node();
            public static Node Left(Node n) => n.Left;
            public static void Set(ref int slot) { slot = 7; }
            public static int Length(int[] a) => a.Length;
            static int Bump(ref int slot) { slot = slot + 1; return slot; }
            public static int Update(Node n) => Bump(ref n.Value);
            public static void Publish(Node n) { root = n; }
            public static Node Load() => root;
            public static int Borrow(Node n) => Update(new Node(n, new Node()).Left);
            public static int ByField(Node n) => Update(new Node(n, new Node()).Right);
            public static int BySite(Node n)
            {
                var a = new Node();
                var b = new Node();
                a.Left = n;
                b.Left = new Node();
                return Update(b.Left);
            }
            static void Ignore(Node n) { }
            public static Node Many(Node n)
            {
                {{string.Concat(Enumerable.Repeat("Ignore(new Node());", 63))}}
                var a = new Node(n, null);
                var b = new Node(null, null);
                a.Left.Value = 7;
                return b;
            }
            static int counter;
            public static int Alias(Node n)
            {
                ref int value = ref n.Value;
                ref int slot = ref counter;
                slot = slot + 1;
                return Bump(ref value);
            }
            public static Node Select(Node n, int x)
            {
                var p = x > 0 ? n : new Node();
                p.Value = 1;
                return p;
            }
            public static int Maybe(Node n, int x) => (x > 0 ? n : null).Value;
            public static int Pick(Node n, int x) => Bump(ref (x > 0 ? ref n.Value : ref x));
            public static int Prefix(Node n, int x)
            {
                n.Left = new Node(new Node(), null);
                int y = checked(x + 1);
                n.Left = null;
                return y;
            }
            public static int Walk(Node n)
            {
                if (n == null) return 0;
                return Walk(n.Left);
            }
            public static int Step(Node first, Node next, int x)
            {
                if (x == 0) return Update(first);
                return Step(next, next, x - 1);
            }
        }
        """;

    private const string Client = """
        public static class Use
        {
            public static int Alias(Node n) => Ops.Alias(n);
            public static int Either(Node n, int x)
            {
                if (x > 0) return Ops.Update(n);
                else return Ops.Update(Ops.New());
            }
            public static int Fresh() => Ops.Update(Ops.New());
            public static int Entry(Node n) => Ops.Update(n);
            public static int Local(int n) { int x = n; Ops.Set(ref x); Ops.Set(ref n); return x + n; }
            public static void Element(int[] a) { Ops.Set(ref a[0]); }
            public static int Buffer() { int[] a = new int[1]; Ops.Set(ref a[0]); return a[0]; }
            public static int Length(int[] a) => Ops.Length(a);
            public static int Borrow(Node n) => Ops.Borrow(n);
            public static int ByField(Node n) => Ops.ByField(n);
            public static int BySite(Node n) => Ops.BySite(n);
            public static Node Many(Node n) => Ops.Many(n);
            public static Node Return() => Ops.New();
            public static void Publish() { Ops.Publish(Ops.New()); }
            public static Node Load() => Ops.Load();
            public static int Prefix(Node n, int x) => Ops.Prefix(n, x);
            public static int Walk(Node n) => Ops.Walk(n);
            public static int Step(Node n, int x) => Ops.Step(Ops.New(), n, x);
            public static void Impossible(int x)
            {
                if (x > 0) { if (x < 0) Ops.Publish(Ops.New()); }
            }
            public static int Choose(Node n, int x)
            {
                var p = Ops.New();
                if (x > 0) p = Ops.Left(n);
                return Ops.Update(p);
            }
            public static void Loop(Node n, int x)
            {
                var p = Ops.New();
                while (x > 0) { Ops.Update(p); p = n; x = x - 1; }
            }
            public static int Init() => Started.Get();
            public static int Dispatch(Node n) => n.Read();
        }
        """;

    internal static void Run()
    {
        static CSharpCompilation Compile(string code, params MetadataReference[] extra) =>
            CSharpCompilation.Create(extra.Length == 0 ? "Library" : "Client", [CSharpSyntaxTree.ParseText(code)],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. extra],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var source = Compile(Library + Client);
        Check(new AnalysisSession(source), HeapModel.CSharp);
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            byte[] Emit(CSharpCompilation compilation)
            {
                using var stream = new MemoryStream();
                var result = compilation.WithOptions(compilation.Options.WithOptimizationLevel(level)).Emit(stream);
                Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
                return stream.ToArray();
            }
            Check(new AnalysisSession(implementation: Emit(source)), HeapModel.ImplementationIL);
            var image = Emit(Compile(Library));
            var client = Compile(Client, MetadataReference.CreateFromImage(image));
            Check(new AnalysisSession(client, image), HeapModel.Mixed);
            Incomplete(new AnalysisSession(client).AnalyzeHeap("Use.Fresh").AnalyzeEffects(), "missing library");
        }
        Console.WriteLine("Passed heap effects on unknown inputs, concrete witnesses and incomplete queries.");
    }

    private const int Read = 1, Write = 2, Escape = 4;

    private static void Check(AnalysisSession session, HeapModel model)
    {
        if (model == HeapModel.ImplementationIL)
        {
            var select = session.AnalyzeHeap("Ops.Select");
            var maybe = session.AnalyzeHeap("Ops.Maybe");
            var pick = session.AnalyzeHeap("Ops.Pick");
            Require(select.AnalyzeEffects() is { Complete: true, NoExternalWrite: Verdict.Unknown,
                NoEscape: Verdict.Unknown }, "stack join lost entry or fresh object");
            Require(maybe.AnalyzeEffects() is { Complete: true, NoExternalRead: Verdict.Unknown,
                NoExternalWrite: Verdict.Proved, NoEscape: Verdict.Proved }, "stack join with null");
            Require(pick.AnalyzeEffects() is { Complete: true, NoExternalRead: Verdict.Unknown,
                NoExternalWrite: Verdict.Unknown, NoEscape: Verdict.Proved }, "stack join with private byref");
            var box = new HeapState().Object(1, "Node").Field(1, "Value", Int(0));
            Require(select.Evaluate(box, Ref(1), Int(0)).Escaped.Length == 1 &&
                select.Evaluate(box, Ref(1), Int(1)).After.Int32Field(1, "Value") == 1 &&
                maybe.Evaluate(box, Ref(1), Int(0)).Exception == nameof(NullReferenceException) &&
                pick.Evaluate(box, Ref(1), Int(1)).After.Int32Field(1, "Value") == 1 &&
                pick.Evaluate(box, Ref(1), Int(0)).After.Int32Field(1, "Value") == 0, "stack witnesses");
        }
        if (model != HeapModel.Mixed)
            Require(session.AnalyzeHeap("Ops.Set(ref int)").AnalyzeEffects() is
                { NoExternalRead: Verdict.Proved, NoExternalWrite: Verdict.Unknown, NoEscape: Verdict.Proved,
                    PossibleExternalWrites: [{ Method: "Ops.Set(ref int)" }] }, "root byref");
        // Specify the possible effects before choosing any graph or argument values.
        var expected = new Dictionary<string, int>
        {
            ["Alias"] = Read | Write, ["Either"] = Read | Write,
            ["Fresh"] = 0, ["Entry"] = Read | Write, ["Local"] = 0,
            ["Element"] = Write, ["Buffer"] = 0, ["Length"] = Read,
            ["Borrow"] = Read | Write, ["ByField"] = 0, ["BySite"] = 0,
            ["Return"] = Escape, ["Publish"] = Write | Escape, ["Load"] = Read, ["Many"] = Write | Escape,
            ["Prefix"] = Write | Escape, ["Walk"] = Read, ["Step"] = Read | Write,
            ["Choose"] = Read | Write, ["Loop"] = Read | Write
        };
        var methods = expected.Keys.ToDictionary(name => name, name => session.AnalyzeHeap("Use." + name));
        foreach (var (name, method) in methods)
        {
            Require(method.Complete && method.Model == model, $"{model} {name} {method.Reason}");
            var result = method.AnalyzeEffects();
            ISemanticSummary evidence = result;
            Require(evidence.Method == method.Method && evidence.ExecutionAssumptions == method.ExecutionAssumptions &&
                evidence.Dependencies.SequenceEqual(method.Dependencies) && result.Model == method.Model, "lost evidence");
            Verdict Absence(int flag) => (expected[name] & flag) == 0 ? Verdict.Proved : Verdict.Unknown;
            Require(result.Subject == method && result.Complete && result.Reason == null && result.Work > 0 &&
                result.Iterations > 0 &&
                result.NoExternalRead == Absence(Read) && result.NoExternalWrite == Absence(Write) &&
                result.NoEscape == Absence(Escape), $"{model} {name} {result.Reason} " +
                $"read {result.NoExternalRead}, write {result.NoExternalWrite}, escape {result.NoEscape}");
            if (name == "Entry")
                Require(result.PossibleExternalReads is [{ Method: "Ops.Bump(ref int)", Site.Length: > 0 }, ..] &&
                    result.PossibleExternalWrites is [{ Method: "Ops.Bump(ref int)", Site.Length: > 0 }],
                    "private helper sites");
            if (name == "Many")
                Require(result.PossibleExternalWrites is [{ Method: "Ops.Many(Node)" }] &&
                    result.PossiblePublications is [{ Method: "Use.Many(Node)" }], "late write and outer return");
        }
        foreach (string name in new[] { "Init", "Dispatch" })
            Incomplete(session.AnalyzeHeap("Use." + name).AnalyzeEffects(), name);
        // Without path constraints the contradictory guards look feasible.
        // A possible publication must never be reported as a counterexample.
        var impossible = session.AnalyzeHeap("Use.Impossible");
        Require(impossible.AnalyzeEffects() is { Complete: true, NoExternalRead: Verdict.Proved,
            NoExternalWrite: Verdict.Unknown, NoEscape: Verdict.Unknown }, "infeasible publication");
        Limits(methods["Loop"]);
        foreach (int x in new[] { int.MinValue, 0, int.MaxValue })
            Require(impossible.Evaluate(new(), Int(x)) is { Outcome: HeapOutcome.Returned, Effects.IsEmpty: true,
                Allocated.IsEmpty: true }, "contradictory guards");
        Witnesses(methods, expected);
    }

    private static void Witnesses(Dictionary<string, HeapSummary> methods, Dictionary<string, int> expected)
    {
        var input = new HeapState().Object(1, "Node").Object(2, "Node").Array(3, 0)
            .Field(1, "Left", Ref(2)).Field(2, "Left", Ref(1))
            .Field(1, "Value", Int(1)).Field(2, "Value", Int(2)).Static("Ops.root", Ref(2)).Static("Ops.counter", Int(2));
        var observed = expected.Keys.ToDictionary(name => name, _ => 0);
        var sites = methods.ToDictionary(pair => pair.Key, pair => pair.Value.AnalyzeEffects());
        HeapResult Point(string name, params HeapValue[] args)
        {
            var result = methods[name].Evaluate(input, args);
            Require(result.Complete, $"{name} {result.Reason}");
            int flags = result.Escaped.IsEmpty ? 0 : Escape;
            foreach (var effect in result.Effects)
                if (effect.Location.Kind == HeapLocationKind.Static || effect.Location.ObjectId is 1 or 2 or 3)
                {
                    flags |= effect.Write ? Write : Read;
                    var possible = effect.Write ? sites[name].PossibleExternalWrites : sites[name].PossibleExternalReads;
                    Require(possible.Any(s => s.Site == effect.Site), $"{name} missing site {effect.Site}");
                    if (effect.Write && !effect.Value.IsInteger && result.Allocated.Contains(effect.Value.ObjectId))
                        Require(sites[name].PossiblePublications.Any(s => s.Site == effect.Site),
                            $"{name} missing publication {effect.Site}");
                }
            observed[name] |= flags;
            return result;
        }

        Point("Alias", Ref(1));
        Point("Either", Ref(1), Int(1));
        Point("Either", Ref(1), Int(0));
        Point("Fresh");
        Point("Entry", Ref(1));
        Point("Local", Int(1));
        Point("Element", Ref(3));
        Point("Buffer");
        Point("Length", Ref(3));
        Point("Borrow", Ref(1));
        Point("ByField", Ref(1));
        Point("BySite", Ref(1));
        // A shared region for the last two sites must preserve a.Left even
        // after b.Left is initialized to null. Both receivers are fresh.
        var many = Point("Many", Ref(1));
        Require(many.Allocated.Length == 65 && many.After.Int32Field(1, "Value") == 7 &&
            many.Escaped.SequenceEqual([many.Allocated[^1]]), "late allocation sites");
        Point("Return");
        Point("Publish");
        Point("Load");
        Require(Point("Walk", Ref(1)).Diverges, "two-node cycle");
        var fail = Point("Prefix", Ref(1), Int(int.MaxValue));
        Require(fail.Exception == nameof(OverflowException) && fail.Escaped.Length == 2 &&
            Point("Prefix", Ref(1), Int(0)) is { Outcome: HeapOutcome.Returned, Escaped.IsEmpty: true } &&
            Point("Prefix", Null, Int(0)) is { Exception: nameof(NullReferenceException), Escaped.IsEmpty: true },
            "publication survives only on overflow");

        // Choose follows the other node for positive x. Step passes the entry
        // argument down a tail edge. Loop touches it only in the second iteration.
        for (int id = 0; id <= 2; id++)
        for (int x = 0; x <= 2; x++)
        {
            var node = id == 0 ? Null : Ref(id);
            CheckWrite(Point("Choose", node, Int(x)), x > 0, 3 - id);
            CheckWrite(Point("Step", node, Int(x)), x > 0, id);
            CheckWrite(Point("Loop", node, Int(x)), x > 1, id);
            void CheckWrite(HeapResult result, bool external, int target)
            {
                bool fault = external && id == 0;
                var writes = result.Effects.Where(e => e.Write && e.Location.ObjectId is 1 or 2).ToArray();
                Require(result.Exception == (fault ? nameof(NullReferenceException) : null) &&
                    (external && !fault ? writes is [var write] && write.Location == HeapLocation.Field(target, "Value")
                        : writes.Length == 0), $"{result.Subject.Method} id {id} x {x}");
            }
        }
        foreach (var (name, flags) in expected)
            Require(observed[name] == flags, $"{name} missing witness or unsound proof");
    }

    private static void Limits(HeapSummary method)
    {
        int work = checked((int)method.AnalyzeEffects().Work);
        Incomplete(method.AnalyzeEffects(new(work - 1)), "one unit short");
        Incomplete(method.AnalyzeEffects(new(TimeLimit: TimeSpan.Zero)), "time limit");
        var token = new CancellationToken(canceled: true);
        try
        {
            method.AnalyzeEffects(null, token);
            throw new InvalidOperationException("cancellation ignored");
        }
        catch (OperationCanceledException e) when (e.CancellationToken == token) { }
        Require(method.AnalyzeEffects(new(work)) is { Complete: true, NoEscape: Verdict.Proved }, "retry at exact limit");
    }

    private static void Incomplete(HeapEffectSummary result, string name)
    {
        Require(result is { Complete: false, Reason.Length: > 0, NoExternalRead: Verdict.Unknown,
            NoExternalWrite: Verdict.Unknown, NoEscape: Verdict.Unknown }, name + " published partial conclusions");
        Hidden(() => _ = result.PossibleExternalReads);
        Hidden(() => _ = result.PossibleExternalWrites);
        Hidden(() => _ = result.PossiblePublications);

        void Hidden(Action access)
        {
            try { access(); }
            catch (InvalidOperationException) { return; }
            throw new InvalidOperationException(name + " exposed a partial site set");
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
