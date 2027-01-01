using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

// #626, issuecomment-8272174756. Compute the expected walk on a table of
// successors. Compile these methods for binding and IL, never invoke them.
internal static class HeapRecursionChecks
{
    private const string Library = """
        public sealed class Node
        {
            public Node Child;
            public int Value;
        }

        public static class Walk
        {
            public static int End(Node n)
            {
                if (n == null) return 0;
                return End(n.Child);
            }
            public static int Swap(Node a, Node b)
            {
                if (a == null) return 0;
                return Swap(b, b);
            }
            public static int Last(Node n)
            {
                if (n.Child == null) return n.Value;
                return Last(n.Child);
            }
            public static int Cut(Node n)
            {
                if (n.Child == null) return n.Value;
                var next = n.Child;
                n.Child = null;
                return Cut(next);
            }
            public static int Prefix(Node n)
            {
                n.Value = 17;
                return End(n);
            }
            static int Spin(Node n) => Spin(n);
            public static int Silent(Node n)
            {
                n.Value = checked(n.Value + 1);
                return Spin(n);
            }
            public static int Count(Node n, int x)
            {
                if (x == 0) return n.Value;
                return Count(n.Child, x - 1);
            }
            public static int Commit(Node n, int x)
            {
                if (x == 0) return n.Value;
                n.Value = checked(n.Value + 1);
                return Commit(n.Child, x - 1);
            }
            public static int Length(Node n)
            {
                if (n == null) return 0;
                return Length(n.Child) + 1;
            }
        }
        """;

    private const string Client = """
        public static class UsesWalk
        {
            public static int End(Node n) => Walk.End(n);
            public static int Swap(Node a, Node b) => Walk.Swap(a, b);
            public static int Last(Node n) => Walk.Last(n);
            public static int Cut(Node n) => Walk.Cut(n);
            public static int Prefix(Node n) => Walk.Prefix(n);
            public static int Silent(Node n) => Walk.Silent(n);
            public static int Count(Node n, int x) => Walk.Count(n, x);
            public static int Commit(Node n, int x) => Walk.Commit(n, x);
            public static int Length(Node n) => Walk.Length(n);
        }
        """;

    private const string NullFault = nameof(NullReferenceException);
    private const string Overflow = nameof(OverflowException);
    private static readonly int[] Values = [0, 41, int.MaxValue - 1, int.MaxValue];
    private static HeapValue Link(int id) => id == 0 ? Null : Ref(id);
    private static HeapLocation Child(int id) => HeapLocation.Field(id, "Child");
    private static HeapLocation Value(int id) => HeapLocation.Field(id, "Value");
    private readonly record struct Access(HeapLocation Location, HeapValue Value, bool Write = false);

    internal static void Run()
    {
        static CSharpCompilation Compile(string name, string code, params MetadataReference[] references) =>
            CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(code, path: name + ".cs")],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. references],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var source = Compile("Library", Library);
        Check(new AnalysisSession(source), "C#", "Walk.");
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            using var stream = new MemoryStream();
            var result = source.WithOptions(source.Options.WithOptimizationLevel(level)).Emit(stream);
            Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var image = stream.ToArray();
            var client = Compile("Caller", Client, MetadataReference.CreateFromImage(image));
            Check(new AnalysisSession(implementation: image), level.ToString(), "Walk.");
            Check(new AnalysisSession(client, image), "mixed " + level, "UsesWalk.");
        }
        Console.WriteLine("Passed tail recursion on finite heaps, cycle periods, updates and budget limits.");
    }

    private static void Check(AnalysisSession session, string route, string owner)
    {
        var length = session.AnalyzeHeap(owner + "Length");
        Require(!length.Complete && !string.IsNullOrWhiteSpace(length.Reason), route + " discarded pending addition");
        string[] names = ["End", "Last", "Cut", "Prefix", "Count", "Commit", "Silent", "Swap"];
        var methods = names.ToDictionary(n => n, n => session.AnalyzeHeap(owner + n));
        foreach (var (name, summary) in methods)
            Require(summary.Complete, $"{route} {name}: {summary.Reason}");

        for (int a = 0; a <= 3; a++)
        for (int b = 0; b <= 3; b++)
        for (int c = 0; c <= 3; c++)
        {
            int[] next = [0, a, b, c];
            var input = new HeapState().Object(1, "Node").Object(2, "Node").Object(3, "Node");
            for (int id = 1; id <= 3; id++)
                input = input.Field(id, "Child", Link(next[id])).Field(id, "Value", Int(Values[id]));

            for (int start = 0; start <= 3; start++)
            {
                string label = $"{route} links=[{a},{b},{c}] start={start}";
                // First repeat in the *unmodified* graph is a complete
                // description of each read-only walk, not of Cut or Count.
                List<int> path = [];
                int end = start;
                while (end != 0 && !path.Contains(end))
                {
                    path.Add(end);
                    end = next[end];
                }
                int? cycle = end == 0 ? null : path.IndexOf(end);
                foreach (string name in new[] { "End", "Last", "Cut", "Prefix" })
                {
                    var r = methods[name].Evaluate(input, Link(start));
                    WalkGraph(r, label + " " + name, name, next, start, path, end, cycle);
                }
                foreach (string name in new[] { "Count", "Commit" })
                foreach (int count in new[] { 0, 2, 4 })
                {
                    var r = methods[name].Evaluate(input, Link(start), Int(count));
                    CountSteps(r, $"{label} {name}({count})", name == "Commit", next, start, count);
                }
            }
        }
        Budget(methods["End"], route);
        SilentCycle(methods["Silent"], methods["Count"], route);
        ArgumentOrigins(methods["Swap"], route);
    }

    private static void WalkGraph(HeapResult actual, string label, string name, int[] next, int start,
        List<int> path, int end, int? cycle)
    {
        int[] values = [.. Values], children = [.. next];
        List<Access> effects = [];
        if (name is "End" or "Prefix")
        {
            if (name == "Prefix" && start != 0)
            {
                values[start] = 17;
                effects.Add(new(Value(start), Int(17), true));
            }
            int? offset = cycle + effects.Count;
            foreach (int node in path) effects.Add(new(Child(node), Link(next[node])));
            bool fault = name == "Prefix" && start == 0;
            Compare(actual, label, effects, offset, fault ? NullFault : null,
                fault || cycle != null ? null : Int(0), null, values, children);
            if (name == "End")
                Require(path.Select(Child).Prepend(HeapLocation.Argument(0)).ToHashSet()
                    .SetEquals(actual.ControlDependencies), label + " lost a null test at the repeated entry");
            return;
        }

        // Last reads Child once for the test and again for the tail argument.
        // Cut clears each non-null edge. On a cycle its first repeated node
        // now has a null child, so it is a leaf and no edge is followed twice.
        foreach (int node in path)
        {
            int successor = next[node];
            effects.Add(new(Child(node), Link(successor)));
            if (successor == 0) break;
            effects.Add(new(Child(node), Link(successor)));
            if (name == "Cut")
            {
                effects.Add(new(Child(node), Null, true));
                children[node] = 0;
            }
        }
        int? period = name == "Last" ? 2 * cycle : null;
        if (end != 0 && name == "Cut") effects.Add(new(Child(end), Null));
        int leaf = period != null || start == 0 ? 0 : end != 0 ? end : path[^1];
        if (leaf != 0) effects.Add(new(Value(leaf), Int(values[leaf])));
        Compare(actual, label, effects, period, start == 0 ? NullFault : null,
            leaf == 0 ? null : Int(values[leaf]), leaf == 0 ? null : Value(leaf), values, children);
    }

    private static void CountSteps(HeapResult actual, string label, bool commit, int[] next, int start, int count)
    {
        int[] values = [.. Values];
        List<Access> effects = [];
        int node = start;
        string? error = null;
        for (int i = 0; i < count && node != 0; i++)
        {
            if (commit)
            {
                effects.Add(new(Value(node), Int(values[node])));
                if (values[node] == int.MaxValue)
                {
                    error = Overflow;
                    break;
                }
                values[node]++;
                effects.Add(new(Value(node), Int(values[node]), true));
            }
            effects.Add(new(Child(node), Link(next[node])));
            node = next[node];
        }
        if (node == 0) error = NullFault;
        if (error == null) effects.Add(new(Value(node), Int(values[node])));
        Compare(actual, label, effects, null, error, error == null ? Int(values[node]) : null,
            error == null ? Value(node) : null, values, next);
    }

    private static void Compare(HeapResult actual, string label, List<Access> effects, int? cycleStart,
        string? exception, HeapValue? result, HeapLocation? dependency, int[] values, int[] children)
    {
        Require(actual.Complete, $"{label}: {actual.Reason}");
        var outcome = cycleStart != null ? HeapOutcome.Diverged :
            exception != null ? HeapOutcome.Threw : HeapOutcome.Returned;
        Require(actual.Outcome == outcome && actual.Diverges == cycleStart.HasValue && actual.CycleStart == cycleStart &&
            actual.Exception == exception && actual.ReturnValue == result,
            $"{label} expected cycle={cycleStart}, error={exception}, result={result}; " +
            $"got cycle={actual.CycleStart}, error={actual.Exception}, result={actual.ReturnValue}");
        Require(actual.Effects.Select(e => new Access(e.Location, e.Value, e.Write)).SequenceEqual(effects) &&
            actual.Effects.All(e => e.External && !string.IsNullOrEmpty(e.Site)), label + " access prefix or period");
        Require(dependency == null ? actual.ReturnDependencies.IsEmpty :
            actual.ReturnDependencies.Length == 1 && actual.ReturnDependencies[0] == dependency,
            label + " return dependency");
        if (cycleStart != null)
        {
            NoExitState(actual, label);
            return;
        }
        for (int id = 1; id <= 3; id++)
            Require(actual.After.Field(id, "Value") == Int(values[id]) &&
                actual.After.Field(id, "Child") == Link(children[id]), $"{label} final node {id}");
    }

    private static void Budget(HeapSummary walk, string route)
    {
        const int size = 257;
        var input = new HeapState();
        for (int id = 1; id <= size; id++)
            input = input.Object(id, "Node").Field(id, "Child", Link(id - 1));

        var limited = walk.Evaluate(input, [Ref(size)], new(WorkLimit: 128));
        Require(!limited.Complete && limited.Outcome == HeapOutcome.Unknown && !limited.Diverges && limited.CycleStart == null &&
            !string.IsNullOrEmpty(limited.Reason), route + " budget exhaustion mistaken for an outcome");
        NoExitState(limited, route);
        var complete = walk.Evaluate(input, Ref(size));
        var expected = Enumerable.Range(1, size).Reverse().Select(i => new Access(Child(i), Link(i - 1)));
        Require(complete.Complete && !complete.Diverges && complete.CycleStart == null &&
            complete.ReturnValue == Int(0) &&
            complete.Effects.Select(e => new Access(e.Location, e.Value, e.Write)).SequenceEqual(expected) &&
            limited.Effects.Select(e => new Access(e.Location, e.Value, e.Write))
                .SequenceEqual(expected.Take(limited.Effects.Length)),
            $"{route} finite chain after exhausting budget: {complete.Reason}");
    }

    private static void SilentCycle(HeapSummary silent, HeapSummary count, string route)
    {
        var self = new HeapState().Object(1, "Node").Field(1, "Child", Ref(1)).Field(1, "Value", Int(41));
        var spin = silent.Evaluate(self, Ref(1));
        // The two effects happen exactly once. The repeating suffix is empty.
        Require(spin.Outcome == HeapOutcome.Diverged && spin.CycleStart == 2 && spin.ReturnValue == null &&
            spin.Exception == null && spin.Effects is [{ Write: false }, { Write: true }] &&
            spin.Effects.All(e => e.Location == Value(1)) && spin.Effects[0].Value == Int(41) &&
            spin.Effects[1].Value == Int(42), route + " silent cycle after update");
        NoExitState(spin, route);
        var early = silent.Evaluate(self.Field(1, "Value", Int(int.MaxValue)), Ref(1));
        Require(early.Outcome == HeapOutcome.Threw && early.Exception == Overflow && !early.Diverges &&
            early.Effects is [{ Write: false }] && early.After.Field(1, "Value") == Int(int.MaxValue),
            route + " overflow before recursive call");

        // Same node and store throughout, but every argument pair is different.
        var limited = count.Evaluate(self, [Ref(1), Int(int.MaxValue)], new(WorkLimit: 256));
        Require(limited.Outcome == HeapOutcome.Unknown && !limited.Diverges && limited.CycleStart == null &&
            !string.IsNullOrEmpty(limited.Reason) && !limited.Effects.IsEmpty &&
            limited.Effects.All(e => !e.Write && e.Location == Child(1) && e.Value == Ref(1)),
            route + " countdown budget mistaken for repetition");
        NoExitState(limited, route);
    }

    private static void ArgumentOrigins(HeapSummary swap, string route)
    {
        var input = new HeapState().Object(1, "Node");
        var same = swap.Evaluate(input, Ref(1), Ref(1));
        var different = swap.Evaluate(input, Ref(1), Null);
        Require(same.Outcome == HeapOutcome.Diverged && same.CycleStart == 0 && same.Effects.IsEmpty &&
            different.Outcome == HeapOutcome.Returned && different.ReturnValue == Int(0),
            route + " second argument determines the next null test");
        // Equal concrete arguments can close the cycle before both origins
        // have reached the guard. The second argument still controls it.
        foreach (var r in new[] { same, different })
            Require(r.ControlDependencies.Contains(HeapLocation.Argument(0)) &&
                r.ControlDependencies.Contains(HeapLocation.Argument(1)), route + " lost guard argument");
    }

    private static void NoExitState(HeapResult result, string label)
    {
        try { _ = result.After; }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException(label + " reported an exit state without an exit");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
