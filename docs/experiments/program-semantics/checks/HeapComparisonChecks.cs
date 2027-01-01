using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;
using static Immutive.SemanticsAnalysis.Observe;
using static Immutive.SemanticsAnalysis.Verdict;

// #626, issuecomment-8273069956. Expected verdicts are for one input and
// the specified observations. Never load or run the compared methods.
internal static class HeapComparisonChecks
{
    private const string Source = """
        public sealed class N
        {
            public int Value;
            public N Next;
            public N(int value) { Value = value; }
        }
        public sealed class Pair
        {
            public readonly N First;
            public readonly N Second;
            public Pair(N first, N second) { First = first; Second = second; }
        }
        public static class Build
        {
            public static N Shared(N p)
            {
                var x = new N(7);
                var y = new N(7);
                p.Next = x;
                return x;
            }
            public static N Separate(N p)
            {
                var x = new N(7);
                var y = new N(7);
                p.Next = x;
                return y;
            }
            public static N Cycle()
            {
                var x = new N(7);
                var y = new N(7);
                x.Next = y;
                y.Next = x;
                return x;
            }
            public static N Reversed()
            {
                var y = new N(7);
                var x = new N(7);
                y.Next = x;
                x.Next = y;
                return x;
            }
            public static N Self()
            {
                var x = new N(7);
                var y = new N(7);
                x.Next = x;
                y.Next = y;
                return x;
            }
            public static N Ring(int size)
            {
                var root = new N(0);
                var tail = root;
                while (size > 1)
                {
                    var node = new N(size);
                    tail.Next = node;
                    tail = node;
                    size = size - 1;
                }
                tail.Next = root;
                return root;
            }
            public static Pair Same(N a, N b) => new Pair(a, a);
            public static Pair Both(N a, N b) => new Pair(a, b);
            public static int[] Empty(int x) => new int[2];
            public static int[] Longer(int x) => new int[3];
            public static int[] Fill(int x)
            {
                var a = new int[2];
                a[1] = x;
                return a;
            }
            public static int Late(N p, int k)
            {
                p.Next = new N(7);
                int r = checked(k + 1);
                p.Next = null;
                return r;
            }
            public static int Early(N p, int k)
            {
                p.Next = new N(7);
                p.Next = null;
                return checked(k + 1);
            }
            public static int Plain(N p, int k) => checked(k + 1);
            public static int Fault(N p, int k) => p.Next.Value;
            public static int Restore(N p, int k) { p.Value = k; p.Value = 7; return 0; }
            public static int Repeat(N p, int k) { p.Value = 7; p.Value = 7; return 0; }
            static N Publish(N p)
            {
                var n = new N(7);
                p.Next = n;
                return n;
            }
            public static Pair Nested(N p, int k) => new Pair(Publish(p), new N(checked(k + 1)));
            public static N Copy(N p) => new N(p.Value);
            public static N Zero(N p) => new N(0);
            public static N Spin(N p) => Spin(p);
            public static N Clock(N p) => new N(System.Environment.TickCount);
        }
        """;

    private static readonly HeapState State = new HeapState().Object(1, "N").Object(2, "N")
        .Field(1, "Value", Int(7)).Field(2, "Value", Int(7)).Field(1, "Next", Null).Field(2, "Next", Null);

    internal static void Run()
    {
        static CSharpCompilation Compile(string name, string code, params MetadataReference[] references) =>
            CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(code, path: name + ".cs")],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. references],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var source = Compile("Objects", Source);
        var session = new AnalysisSession(source);
        Fixtures(session, "C#");
        var nested = session.AnalyzeHeap("Build.Nested");
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            using var stream = new MemoryStream();
            var result = source.WithOptions(source.Options.WithOptimizationLevel(level)).Emit(stream);
            Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var image = stream.ToArray();
            var il = new AnalysisSession(implementation: image);
            Fixtures(il, level.ToString());
            var client = Compile("Client", """
                public static class Caller
                {
                    public static Pair Make(N p, int k) => Build.Nested(p, k);
                }
                """, MetadataReference.CreateFromImage(image));
            var mixed = new AnalysisSession(client, image);
            Nested(nested, il.AnalyzeHeap("Build.Nested"));
            Nested(nested, mixed.AnalyzeHeap("Caller.Make"));
            if (level == OptimizationLevel.Release)
            {
                // Allocation alone compares the ordered types, even when
                // final graphs differ or the number of allocations agrees.
                Expect(session.AnalyzeHeap("Build.Self"), il.AnalyzeHeap("Build.Cycle"),
                    [], Proved, observations: 0, allocations: true);
                Expect(nested, il.AnalyzeHeap("Build.Nested"), [Ref(1), Int(41)],
                    Refuted, observations: 0, allocations: true);
            }
        }
        Console.WriteLine("Passed joint fresh identity, cycles, arrays, exceptional publication and allocation order.");
    }

    private static HeapComparison Expect(HeapSummary left, HeapSummary right, HeapValue[] args, Verdict expected,
        Observe observations = All, bool allocations = false, HeapState? state = null, AnalysisOptions? options = null)
    {
        var result = left.CompareAt(right, state ?? State, args, observations: observations,
            compareAllocations: allocations, options: options);
        string label = $"{left.Model} {left.Method} vs {right.Model} {right.Method} " +
            $"({string.Join(',', args)}) {observations}, allocations={allocations}";
        Require(result.Verdict == expected,
            $"{label} expected {expected}, got {result.Verdict}: {result.Reason ?? result.Difference}");
        if (expected == Unknown)
            Require(!string.IsNullOrEmpty(result.Reason), label + " unexplained unknown");
        else
            Require(result.Left is { Complete: true } a && result.Right is { Complete: true } b &&
                a.Arguments.SequenceEqual(args) && b.Arguments.SequenceEqual(args), label + " missing executions");
        if (expected == Refuted)
            Require(!string.IsNullOrEmpty(result.Difference), label + " missing observed difference");
        if (expected == Proved)
            Require(result.FreshMapping.Keys.All(result.Left!.Allocated.Contains) &&
                result.FreshMapping.Values.All(result.Right!.Allocated.Contains) &&
                result.FreshMapping.Values.Distinct().Count() == result.FreshMapping.Count, label + " invalid map");
        return result;
    }

    private static void Fixtures(AnalysisSession session, string route)
    {
        HeapSummary Get(string name)
        {
            var summary = session.AnalyzeHeap("Build." + name);
            Require(summary.Complete, $"{route} {name}: {summary.Reason}");
            return summary;
        }

        // The left result is both the return and p.Next. Either observation
        // admits a match, but each requires a different partner on the right.
        var shared = Get("Shared");
        var separate = Get("Separate");
        var returned = Expect(shared, separate, [Ref(1)], Proved, Return);
        var published = Expect(shared, separate, [Ref(1)], Proved, ExternalState);
        int x = returned.Left!.ReturnValue!.Value.ObjectId;
        int y = returned.Right!.ReturnValue!.Value.ObjectId;
        int stored = published.Right!.After.Field(1, "Next").ObjectId;
        Require(returned.FreshMapping[x] == y && published.FreshMapping[x] == stored && y != stored,
            route + " incompatible individual correspondences");
        Expect(shared, separate, [Ref(1)], Refuted, Return | ExternalState);
        Expect(separate, shared, [Ref(1)], Refuted, Return | ExternalState);
        Expect(shared, separate, [Ref(1)], Proved, Accesses);
        Expect(shared, separate, [Ref(1)], Refuted, Return | Accesses);
        Expect(shared, separate, [Ref(1)], Refuted, Return, allocations: true);

        var cycle = Get("Cycle");
        var reversed = Get("Reversed");
        var self = Get("Self");
        var renamed = Expect(cycle, reversed, [], Proved, Return | ExternalState);
        var leftIds = renamed.Left!.Allocated;
        var rightIds = renamed.Right!.Allocated;
        Require(renamed.FreshMapping.Count == 2 && renamed.FreshMapping[leftIds[0]] == rightIds[1] &&
            renamed.FreshMapping[leftIds[1]] == rightIds[0], route + " cycle order");
        Expect(cycle, reversed, [], Refuted, Return, allocations: true);
        Expect(cycle, reversed, [], Proved, Accesses);
        Expect(cycle, reversed, [], Refuted, Return | Accesses);
        // The two cycles have the same infinite sequence of values, but
        // result.Next == result holds on only one side.
        Expect(cycle, self, [], Refuted, Return);
        Expect(self, cycle, [], Refuted, Return);
        Expect(cycle, self, [], Proved, Accesses, allocations: true);
        Expect(cycle, self, [], Refuted, Accesses | Return);

        var same = Get("Same");
        var both = Get("Both");
        Expect(same, both, [Null, Null], Proved);
        Expect(same, both, [Ref(1), Ref(1)], Proved);
        Expect(same, both, [Ref(1), Ref(2)], Refuted, Return);
        Expect(same, both, [Ref(1), Null], Refuted, Return);
        Expect(same, both, [Ref(1), Ref(2)], Proved, Accesses);

        var empty = Get("Empty");
        var fill = Get("Fill");
        Expect(empty, fill, [Int(0)], Proved, Return);
        Expect(empty, fill, [Int(0)], Refuted, Accesses);
        Expect(empty, fill, [Int(1)], Refuted, Return);
        Expect(empty, Get("Longer"), [Int(0)], Refuted, Return);
        Expect(empty, fill, [Int(1)], Proved, ExternalState);

        var late = Get("Late");
        var early = Get("Early");
        HeapValue[] atMax = [Ref(1), Int(int.MaxValue)];
        Expect(late, early, [Ref(1), Int(41)], Proved);
        Expect(late, early, atMax, Proved, Return | Observe.Exception);
        var fault = Expect(late, early, atMax, Refuted, ExternalState);
        Require(fault.Left!.Exception == nameof(OverflowException) && fault.Right!.Exception == nameof(OverflowException) &&
            fault.Left.After.Field(1, "Next") == Ref(fault.Left.Allocated.Single()) &&
            fault.Right.After.Field(1, "Next") == Null, route + " exceptional external state");
        Expect(late, early, atMax, Refuted, Accesses);
        Expect(early, Get("Fault"), atMax, Refuted, Observe.Exception);
        Expect(early, Get("Plain"), atMax, Proved, Return | Observe.Exception | ExternalState);
        Expect(early, Get("Plain"), atMax, Refuted, Accesses);
        // Same writes and final value. Intermediate values and origin labels
        // do not participate in the selected access observation.
        Expect(Get("Restore"), Get("Repeat"), [Ref(1), Int(42)], Proved);

        var copy = Get("Copy");
        var zero = Get("Zero");
        Expect(copy, zero, [Ref(1)], Unknown, Return, state: new HeapState().Object(1, "N"));
        Expect(copy, zero, [Ref(1)], Proved, Return, state: State.Field(1, "Value", Int(0)));
        Expect(copy, zero, [Ref(1)], Refuted, Return);
        var spin = Get("Spin");
        Expect(spin, spin, [Ref(1)], Unknown);
        Expect(session.AnalyzeHeap("Build.Clock"), zero, [Ref(1)], Unknown);
        Limits(Get("Ring"), route);
    }

    private static void Nested(HeapSummary source, HeapSummary other)
    {
        // C# allocates the pair first. IL reaches newobj for it last.
        // If the second argument overflows, both retain the published child.
        foreach (int k in new[] { 41, int.MaxValue })
        {
            HeapValue[] args = [Ref(1), Int(k)];
            var equal = Expect(source, other, args, Proved);
            var a = equal.Left!;
            var b = equal.Right!;
            int published = a.After.Field(1, "Next").ObjectId;
            Require(equal.FreshMapping[published] == b.After.Field(1, "Next").ObjectId &&
                a.Allocated.Length == 3 && b.Allocated.Length == (k == 41 ? 3 : 1), "published child mapping");
            if (k == 41)
                Require(equal.FreshMapping[a.Allocated[0]] == b.Allocated[2] &&
                    a.After.Field(a.Allocated[0], "First") == Ref(published), "nested return and external alias");
            else
                Require(a.Exception == nameof(OverflowException) && b.Exception == a.Exception &&
                    equal.FreshMapping.Count == 1, "unreachable default objects on overflow");
            Expect(source, other, args, Refuted, allocations: true);
        }
    }

    private static void Limits(HeapSummary ring, string route)
    {
        HeapValue[] args = [Int(128)];
        var match = Expect(ring, ring, args, Proved, Return);
        Require(match.FreshMapping.Count == 128 && match.Work > 0, route + " incomplete ring");
        Expect(ring, ring, args, Unknown, Return, options: new(WorkLimit: checked((int)match.Work - 1)));
        Expect(ring, ring, args, Unknown, Return, options: new(TimeLimit: TimeSpan.Zero));
        Reject<ArgumentOutOfRangeException>(() => ring.CompareAt(ring, State, args, observations: 0));
        Reject<OperationCanceledException>(() => ring.CompareAt(ring, State, args, token: new(true)));
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private static void Require(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
    }
}
