using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapReadChecks
{
    private const string Code = """
        namespace N;
        class Cell
        {
            public Cell Next;
            public int Value;
            public int Take(Cell other) => other.Value;
            public int Ignore(int unused) => Value;
        }
        class Leaf : Cell
        {
            public new int Value;
            public int Hidden() => base.Ignore(Value);
        }
        class Child : Leaf { }
        static class Ops
        {
            static Cell Step(Cell n) => n.Next;
            static int Join(Cell x, Cell y)
            {
                var receiver = Step(x);
                return receiver.Take(Step(Step(y)));
            }
            static Cell Echo(Cell x, Cell y) => y;
            static int Down(Cell x, Child c) => ((Leaf)x.Next).Value;
            static Leaf Try(Cell x) => x.Next as Leaf;
            static Cell Choose(Cell x, Cell y) { if (x == null) return y; return x.Next; }
            static Cell Write(Cell x) { x.Next.Value = x.Value; return x; }
            static Cell Mutate(Cell x) => Write(Step(x));
        }
        """;

    internal static void Run()
    {
        var source = CSharpCompilation.Create("Reads", [CSharpSyntaxTree.ParseText(Code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));
        Check(new(source));
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            using var stream = new MemoryStream();
            var result = source.WithOptions(source.Options.WithOptimizationLevel(level)).Emit(stream);
            Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            Check(new(implementation: stream.ToArray()));
        }
        Console.WriteLine("Passed symbolic heap read paths, ordered fault prefixes and point checks.");
    }

    private static void Check(AnalysisSession session)
    {
        var echo = Expect(session.AnalyzeHeap("N.Ops.Echo"), "1");
        Require(echo.Conditions.IsEmpty, "returning a nullable argument needs no check");
        Point(echo, new(), [Null, Null], Null, -1);

        const string step = "N.Ops.Step(N.Cell)", take = "N.Cell.Take(this N.Cell,N.Cell)";
        const string x = "0/N.Cell:Next", y = "1/N.Cell:Next", yy = y + "/N.Cell:Next";
        var join = Expect(session.AnalyzeHeap("N.Ops.Join"), yy + "/N.Cell:Value",
            (x, step), (y, step), (yy, step), (yy + "/N.Cell:Value", take));
        Guards(join, ("0", step, 0, null), ("1", step, 1, null), (y, step, 2, null),
            (x, join.Subject.Method, 3, null), (yy, take, 3, null));
        Limits(join);

        // Enumerate every argument pair on a cycle and a chain ending in null.
        // The receiver and the argument can both be null after exactly three reads.
        int[] next = [0, 2, 1, 0, 3];
        static HeapValue Cell(int id) => id == 0 ? Null : Ref(id);
        var state = new HeapState();
        for (int id = 1; id < next.Length; id++) state = state.Object(id, "N.Cell");
        for (int id = 1; id < next.Length; id++)
            state = state.Field(id, "Next", Cell(next[id])).Field(id, "Value", Int(10 * id));
        for (int a = 0; a < next.Length; a++)
        for (int b = 0; b < next.Length; b++)
        {
            int last = next[next[b]];
            int fault = Array.IndexOf(new[] { a, b, next[b], next[a], last }, 0);
            HeapLocation[] reads = [Field(a, "Next"), Field(b, "Next"), Field(next[b], "Next"), Field(last, "Value")];
            Point(join, state, [Cell(a), Cell(b)], fault < 0 ? Int(10 * last) : null, fault,
                reads[..(fault < 0 ? 4 : Math.Min(fault, 3))]);
        }

        var hidden = Expect(session.AnalyzeHeap("N.Leaf.Hidden(this N.Leaf)"), "0/N.Cell:Value",
            ("0/N.Leaf:Value", "N.Leaf.Hidden(this N.Leaf)"), ("0/N.Cell:Value", "N.Cell.Ignore(this N.Cell,int)"));
        var leaf = new HeapState().Object(1, "N.Cell").Object(2, "N.Leaf")
            .Field(2, "Value", Int(11)).Field(2, "N.Cell.Value", Int(23));
        Require(!hidden.Conditions.IsEmpty && hidden.Conditions.All(c => Path(c.Path) == "0" &&
            c.Exception == nameof(NullReferenceException) && c.TargetType == null), "instance entry guard");
        Point(hidden, leaf, [Null], null, 0);
        Point(hidden, leaf, [Ref(2)], Int(23), -1, Field(2, "Value"), Field(2, "N.Cell.Value"));

        if (join.Subject.Model == HeapModel.ImplementationIL)
        {
            const string down = "N.Ops.Down(N.Cell,N.Child)";
            var cast = Expect(session.AnalyzeHeap(down), x + "/N.Leaf:Value", (x, down), (x + "/N.Leaf:Value", down));
            Guards(cast, ("0", down, 0, null), (x, down, 1, "N.Leaf"), (x, down, 1, null));
            var child = leaf.Object(3, "N.Child").Field(3, "N.Leaf.Value", Int(37));
            Point(cast, child, [Null, Null], null, 0);
            Point(cast, child.Field(1, "Next", Ref(1)), [Ref(1), Null], null, 1, Field(1, "Next"));
            Point(cast, child.Field(1, "Next", Null), [Ref(1), Null], null, 2, Field(1, "Next"));
            Point(cast, child.Field(1, "Next", Ref(3)), [Ref(1), Null], Int(37), -1,
                Field(1, "Next"), Field(3, "N.Leaf.Value"));
            Unsupported("Try");
        }
        Unsupported("Choose");
        Unsupported("Mutate");
        Incomplete(session.AnalyzeHeap("N.Ops.Missing").AnalyzeReadPaths());

        void Unsupported(string name)
        {
            var method = session.AnalyzeHeap("N.Ops." + name);
            Require(method.Complete, method.Reason ?? name);
            Incomplete(method.AnalyzeReadPaths());
        }
    }

    private static string Path(HeapPath path) => path.Argument +
        string.Concat(path.Fields.Select(f => "/" + f.DeclaringType + ":" + f.Name));

    private static HeapReadSummary Expect(HeapSummary method, string returned, params (string, string)[] reads)
    {
        var result = method.AnalyzeReadPaths();
        ISemanticSummary evidence = result;
        Require(method.Complete && result is { Complete: true, Reason: null, Work: > 0 } && result.Subject == method &&
            evidence.Method == method.Method && evidence.Dependencies.SequenceEqual(method.Dependencies) &&
            evidence.ExecutionAssumptions == method.ExecutionAssumptions && Path(result.ReturnPath) == returned &&
            result.Reads.Select(r => (Path(r.Path), r.Method)).SequenceEqual(reads),
            $"{method.Model} {method.Method} read paths {result.Reason}");
        return result;
    }

    private static void Guards(HeapReadSummary result, params (string, string, int, string?)[] expected) =>
        Require(result.Conditions.Select(c => (Path(c.Path), c.Method, c.ReadsBefore, c.TargetType)).SequenceEqual(expected) &&
            result.Conditions.All(c => c.Exception == (c.TargetType == null ? nameof(NullReferenceException) :
                nameof(InvalidCastException))), result.Subject.Method + " guard order");

    private static void Point(HeapReadSummary result, HeapState state, HeapValue[] args, HeapValue? value,
        int fault, params HeapLocation[] reads)
    {
        var point = result.Subject.Evaluate(state, args);
        Require(point.ReturnValue == value && point.Effects.Select(e => e.Location).SequenceEqual(reads) &&
            point.Effects.All(e => !e.Write && e.External) &&
            point.Effects.Select(e => e.Site).SequenceEqual(result.Reads.Take(reads.Length).Select(r => r.Site)) &&
            (fault < 0 ? point.Outcome == HeapOutcome.Returned && result.Reads.Length == reads.Length :
                point.Outcome == HeapOutcome.Threw && point.FaultSite == result.Conditions[fault].Site &&
                point.Exception == result.Conditions[fault].Exception && result.Conditions[fault].ReadsBefore == reads.Length),
            $"{result.Subject.Method}({string.Join(", ", args)}) prefix {fault} {point.Reason}");
    }

    private static void Limits(HeapReadSummary result)
    {
        var method = result.Subject;
        int work = checked((int)result.Work);
        Incomplete(method.AnalyzeReadPaths(new(work - 1)));
        Incomplete(method.AnalyzeReadPaths(new(TimeLimit: TimeSpan.Zero)));
        var token = new CancellationToken(canceled: true);
        try { method.AnalyzeReadPaths(null, token); throw new InvalidOperationException("cancellation ignored"); }
        catch (OperationCanceledException e) when (e.CancellationToken == token) { }
        Require(method.AnalyzeReadPaths(new(work)).Complete, "retry at exact work limit");
    }

    private static void Incomplete(HeapReadSummary result)
    {
        Require(result is { Complete: false, Reason.Length: > 0 }, "unexpected support " + result.Subject.Method);
        Hidden(() => _ = result.ReturnPath);
        Hidden(() => _ = result.Reads);
        Hidden(() => _ = result.Conditions);
        static void Hidden(Action get)
        {
            try { get(); }
            catch (InvalidOperationException) { return; }
            throw new InvalidOperationException("partial read relation exposed");
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
