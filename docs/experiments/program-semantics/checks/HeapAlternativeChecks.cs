using System.Collections.Immutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;
using static Immutive.SemanticsAnalysis.HeapFrequency;

// #626: a choice is a whole tuple, not one independent choice per argument.
// Compute point outcomes from identities and bounds, without calling Evaluate
// or executing any member of the analyzed assembly.
internal static class HeapAlternativeChecks
{
    private const string Source = """
        public sealed class Box
        {
            public int Value;
            public Box Child;
        }

        public static class Steps
        {
            public static int Step(Box a, Box b)
            {
                a.Value = checked(a.Value + 1);
                return b.Value;
            }
            static int Walk(Box a)
            {
                if (a == null) return 0;
                return Walk(a.Child);
            }
            public static int Mark(Box a)
            {
                a.Value = checked(a.Value + 1);
                return Walk(a);
            }
            public static int Visits;
            public static int Offset(Box a, int x) => checked(x + a.Value);
            public static int Later(Box a, int x) => unchecked(checked(x + 1) + a.Value);
            public static int Visit(int[] a, int i)
            {
                Visits = Visits + 1;
                a[i] = checked(a[i] + 1);
                return a[i];
            }
            public static Box Fresh(int x)
            {
                var b = new Box();
                b.Value = x;
                return b;
            }
        }
        """;

    private static HeapLocation Value(int id) => HeapLocation.Field(id, "Value");
    private static HeapLocation Child(int id) => HeapLocation.Field(id, "Child");
    private static HeapValue Link(int id) => id == 0 ? Null : Ref(id);

    internal static void Run()
    {
        var code = CSharpCompilation.Create("Alternatives",
            [CSharpSyntaxTree.ParseText(Source, path: "Alternatives.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var stream = new MemoryStream();
        var result = code.Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        foreach (var session in new[] { new AnalysisSession(code), new AnalysisSession(implementation: stream.ToArray()) })
        {
            var step = session.AnalyzeHeap("Steps.Step");
            Require(step.Complete, step.Reason ?? "missing step");
            Subsets(step, 41, 41);
            Subsets(step, int.MaxValue, 17);
            Subsets(step, int.MinValue, int.MaxValue);
            Limits(step);
            Argument(session.AnalyzeHeap("Steps.Offset"));
            var later = session.AnalyzeHeap("Steps.Later");
            var delayed = new HeapAlternatives(Boxes(1, 2), [[Ref(1), Int(0)], [Null, Int(0)]]);
            var noRead = later.InferPrecondition(HeapProperty.NoExternalRead, delayed, HeapLocation.Argument(1));
            Require(noRead.Complete && noRead.Any.Count == 1UL << 32 &&
                noRead.All.Count == 1 && noRead.All.Accepts(int.MaxValue), "First read after checked guard");
            Cycles(session.AnalyzeHeap("Steps.Mark"));
            Storage(session.AnalyzeHeap("Steps.Visit"), session.AnalyzeHeap("Steps.Fresh"));
        }
        Console.WriteLine("Passed correlated tuple subsets, exit values, divergent effects and shared budgets.");
    }

    private static HeapState Boxes(int x, int y) =>
        new HeapState().Object(1, "Box").Object(2, "Box").Object(3, "Box")
            .Field(1, "Value", Int(x)).Field(2, "Value", Int(y)).Field(3, "Value", Int(-3))
            .Field(1, "Child", Ref(1)).Field(2, "Child", Null).Field(3, "Child", Ref(2));

    private readonly record struct Point(int A, int B, string? Error, int? Result, bool Stored)
    {
        internal bool Reads(int id) => A == id || Error == null && B == id;
        internal bool Writes(int id) => A == id && Stored;
    }

    private static void Subsets(HeapSummary step, int x, int y)
    {
        var state = Boxes(x, y);
        int[] before = [0, x, y, -3];
        Point Oracle(int a, int b)
        {
            bool overflow = a != 0 && before[a] == int.MaxValue;
            bool store = a != 0 && !overflow;
            string? error = overflow ? nameof(OverflowException) :
                a == 0 || b == 0 ? nameof(NullReferenceException) : null;
            int? returned = error != null ? null : before[b] + (a == b ? 1 : 0);
            return new(a, b, error, returned, store);
        }

        // Reverse enumeration catches accidental sorting. Includes the
        // off-diagonal {(1,2),(2,1)} as well as all null and alias patterns.
        var points = Enumerable.Range(0, 9).Reverse().Select(i => Oracle(i / 3, i % 3)).ToArray();
        for (int mask = 1; mask < 1 << points.Length; mask++)
        {
            var expected = points.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
            var inputs = new HeapAlternatives(state,
                [.. expected.Select(p => (ImmutableArray<HeapValue>)[Link(p.A), Link(p.B)])]);
            var join = step.EvaluateAlternatives(inputs);
            string label = $"{step.Model} ({x},{y}) subset {mask}";
            Require(join.Complete && join.Cases.Length == expected.Length, $"{label}: {join.Reason}");
            for (int i = 0; i < expected.Length; i++)
            {
                var p = expected[i];
                var r = join.Cases[i];
                Require(r.Complete && !r.Diverges && r.Arguments.SequenceEqual([Link(p.A), Link(p.B)]) &&
                    r.Exception == p.Error && r.ReturnValue == (p.Result is int n ? Int(n) : (HeapValue?)null),
                    $"{label} case {i} ({p.A},{p.B})");
            }

            HeapFrequency Frequency(int hits) => hits == 0 ? Never : hits == expected.Length ? Always : Sometimes;
            for (int id = 1; id <= 3; id++)
            {
                int After(Point p) => before[id] + (p.Writes(id) ? 1 : 0);
                var place = Value(id);
                Require(join.Reads(place) == Frequency(expected.Count(p => p.Reads(id))) &&
                    join.Writes(place) == Frequency(expected.Count(p => p.Writes(id))), $"{label} effects on {id}");
                Require(join.PostValues(place)?.SetEquals(expected.Select(After)) == true &&
                    join.PostValues(place, HeapOutcome.Returned)?.SetEquals(
                        expected.Where(p => p.Error == null).Select(After)) == true &&
                    join.PostValues(place, HeapOutcome.Threw)?.SetEquals(
                        expected.Where(p => p.Error != null).Select(After)) == true,
                    $"{label} exit values on {id}");
                for (int i = 0; i < expected.Length; i++)
                    Require(join.Cases[i].After.Field(id, "Value") == Int(After(expected[i])),
                        $"{label} case {i} final value on {id}");
                Require(state.Field(id, "Value") == Int(before[id]), label + " changed input");
            }
        }
    }

    private static void Cycles(HeapSummary mark)
    {
        var state = Boxes(41, 17);
        var all = mark.EvaluateAlternatives(new(state, [[Ref(1)], [Ref(2)], [Null]]));
        // The write on node 1 belongs only to the divergent execution.
        // The write on node 2 belongs only to the returning execution.
        Require(all.Complete && all.Cases is [{ Diverges: true }, { Outcome: HeapOutcome.Returned },
            { Exception: nameof(NullReferenceException) }] &&
            all.Writes(Value(1)) == Sometimes && all.Reads(Child(1)) == Sometimes &&
            all.Writes(Value(2)) == Sometimes && all.PostValues(Value(1))?.SetEquals([41]) == true &&
            all.PostValues(Value(2))?.SetEquals([17, 18]) == true &&
            all.PostValues(Value(2), HeapOutcome.Returned)?.SetEquals([18]) == true &&
            all.PostValues(Value(2), HeapOutcome.Threw)?.SetEquals([17]) == true,
            all.Reason ?? "mixed finite and divergent cases");
        var spin = mark.EvaluateAlternatives(new(state, [[Ref(1)]]));
        Require(spin.Complete && spin.Writes(Value(1)) == Always && spin.Reads(Child(1)) == Always &&
            spin.PostValues(Value(1)) is { Count: 0 }, "divergent path has effects and no exit state");
    }

    private static void Storage(HeapSummary visit, HeapSummary fresh)
    {
        var state = new HeapState().Array(1, 0, 41).Static("Steps.Visits", Int(5));
        var join = visit.EvaluateAlternatives(new(state, [[Ref(1), Int(0)], [Ref(1), Int(1)], [Ref(1), Int(2)]]));
        var first = HeapLocation.Element(1, 0);
        var second = HeapLocation.Element(1, 1);
        var visits = HeapLocation.Static("Steps.Visits");
        Require(join.Complete && join.Cases[2].Exception == nameof(IndexOutOfRangeException) &&
            join.Writes(visits) == Always && join.Reads(visits) == Always &&
            join.PostValues(visits, HeapOutcome.Threw)?.SetEquals([6]) == true &&
            join.Writes(first) == Sometimes && join.Reads(second) == Sometimes &&
            join.PostValues(first)?.SetEquals([0, 1]) == true && join.PostValues(second)?.SetEquals([41, 42]) == true &&
            join.PostValues(HeapLocation.Element(1, 2)) == null, join.Reason ?? "element or static update");

        var local = fresh.EvaluateAlternatives(new(state, [[Int(1)], [Int(2)]]));
        Require(local.Complete && local.Cases.All(r => r.Allocated.Length == 1 &&
            local.Writes(Value(r.Allocated[0])) == Never && local.PostValues(Value(r.Allocated[0])) == null),
            local.Reason ?? "fresh identities became external");
    }

    private static void Argument(HeapSummary offset)
    {
        var state = Boxes(-1, 1);
        var inputs = new HeapAlternatives(state, [[Ref(1), Int(8)], [Ref(2), Int(9)]]);
        var arg = HeapLocation.Argument(1);
        var answer = offset.InferPrecondition(HeapProperty.NoException, inputs, arg);
        Require(answer.Complete && answer.All.Count == (1UL << 32) - 2 && answer.Any.Count == 1UL << 32 &&
            answer.Counterexample is { } bad && bad.Replay(offset) is { Exception: nameof(OverflowException) } replay &&
            replay.Arguments[0] == inputs.Cases[bad.CaseIndex][0] && replay.Arguments[1] == Int(bad.Value) &&
            answer.Any.Accepts(bad.Value) && !answer.All.Accepts(bad.Value),
            "An exclusion for All can still have a different successful tuple");
        var missing = inputs with { Cases = [inputs.Cases[0], default] };
        Require(offset.InferPrecondition(HeapProperty.NoException, missing, arg).Reason?.Contains("Case 1") == true &&
            offset.EvaluateAlternatives(missing).Reason?.Contains("Case 1") == true, "Invalid tuple position");
    }

    private static void Limits(HeapSummary step)
    {
        var state = Boxes(1, 2);
        var both = new HeapAlternatives(state, [[Ref(1), Ref(2)], [Ref(2), Ref(1)]]);
        var complete = step.EvaluateAlternatives(both);
        Require(complete.Complete && complete.PostValues(Child(1)) == null &&
            complete.PostValues(HeapLocation.Field(1, "Missing")) == null &&
            complete.PostValues(Value(4)) == null, "missing or reference fields cannot supply an integer");
        Reject<ArgumentOutOfRangeException>(() => complete.PostValues(Value(1), HeapOutcome.Diverged));
        Reject<OperationCanceledException>(() => step.EvaluateAlternatives(both, token: new(true)));

        // Sufficient for either tuple separately, insufficient for both.
        // Never answer from a completed prefix after a limit or an invalid tuple.
        var first = step.EvaluateAlternatives(new(state, [[Ref(1), Ref(2)]]));
        var second = step.EvaluateAlternatives(new(state, [[Ref(2), Ref(1)]]));
        int limit = checked((int)Math.Max(first.Work, second.Work));
        Require(first.Complete && second.Complete && limit > 0 && complete.Work > limit,
            "missing aggregate work");
        Unknown(both, new(WorkLimit: limit));
        Unknown(both, new(TimeLimit: TimeSpan.Zero));
        Unknown(new(state, []));
        Unknown(new(state, [[Ref(1), Ref(2)], [Ref(1)]]));
        Unknown(new(state, [[Ref(1), Ref(2)], [Ref(1), Int(2)]]));
        Unknown(new(state.Object(4, "Box"), [[Ref(1), Ref(2)], [Ref(1), Ref(4)]]));

        void Unknown(HeapAlternatives inputs, AnalysisOptions? options = null)
        {
            var join = step.EvaluateAlternatives(inputs, options: options);
            Require(!join.Complete && !string.IsNullOrWhiteSpace(join.Reason) && join.Cases.IsEmpty &&
                join.Reads(Value(1)) == HeapFrequency.Unknown && join.Writes(Value(1)) == HeapFrequency.Unknown &&
                join.PostValues(Value(1)) == null, "partial or vacuous guarantee");
        }

        static void Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException($"Expected {typeof(T).Name}");
        }
    }

    private static void Require(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
    }
}
