using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

// #626, issuecomment-8271626735. Compile the subject for binding and IL only.
// The oracles below use object identity, Int32 bounds and the evaluation order
// of each example. Neither the subject nor another translation is the oracle.
internal static class HeapChecks
{
    private const string Library = """
        public sealed class Box
        {
            public int Value;
            public Box Child;
        }

        public static class Case
        {
            public static int Step(Box a, Box b)
            {
                a.Value = checked(a.Value + 1);
                return b.Value;
            }
            public static int Cells(ref int a, ref int b)
            {
                a = checked(a + 1);
                return b;
            }
            public static int Early(Box a, Box b) => Cells(ref a.Value, ref b.Value);
            public static void Copy(Box a, Box b) => a.Value = checked(b.Value + 1);
            public static int Copied(Box a, Box b)
            {
                Copy(a, b);
                return a.Value;
            }
            public static void CopyRef(Box a, Box b)
            {
                ref int slot = ref a.Value;
                slot = checked(b.Value + 1);
            }
            public static int Twice(Box a, Box b)
            {
                Step(a, b);
                return Step(b, a);
            }
            public static int Shared(Box a, Box b) => Step(a.Child, b.Child);
            public static int Elements(int[] a, int i, int[] b, int j)
            {
                a[i] = checked(a[i] + 1);
                return b[j];
            }
            public static int Addresses(int[] a, int i, int[] b, int j) => Cells(ref a[i], ref b[j]);
            public static int Rebind(int[] a)
            {
                var old = a;
                a = new int[1];
                a[0] = 7;
                return old[0];
            }
            static Box Make() => new Box();
            public static int Private()
            {
                var a = Make();
                var b = Make();
                return Step(a, b);
            }
            public static Box Cycle()
            {
                var a = Make();
                var b = Make();
                a.Child = b;
                b.Child = a;
                return a;
            }
            public static int Borrow(Box a)
            {
                var p = Make();
                p.Child = a;
                return Step(p.Child, a);
            }
            public static int Publish(Box a, Box b)
            {
                a.Child = Make();
                return Step(a.Child, b);
            }
            public static int Count;
            public static int Record(Box a)
            {
                Count = checked(Count + 1);
                return a.Value;
            }
        }
        """;

    private const string Client = """
        public static class Use
        {
            public static int Step(Box a, Box b) => Case.Step(a, b);
            public static int Early(Box a, Box b) => Case.Early(a, b);
            public static void Copy(Box a, Box b) => Case.Copy(a, b);
            public static int Copied(Box a, Box b) => Case.Copied(a, b);
            public static void CopyRef(Box a, Box b) => Case.CopyRef(a, b);
            public static int Twice(Box a, Box b) => Case.Twice(a, b);
            public static int Shared(Box a, Box b) => Case.Shared(a, b);
            public static int Elements(int[] a, int i, int[] b, int j) => Case.Elements(a, i, b, j);
            public static int Addresses(int[] a, int i, int[] b, int j) => Case.Addresses(a, i, b, j);
            public static int Rebind(int[] a) => Case.Rebind(a);
            public static int Private() => Case.Private();
            public static Box Cycle() => Case.Cycle();
            public static int Borrow(Box a) => Case.Borrow(a);
            public static int Publish(Box a, Box b) => Case.Publish(a, b);
            public static int Record(Box a) => Case.Record(a);
        }
        """;

    private const string NullFault = nameof(NullReferenceException);
    private const string Overflow = nameof(OverflowException);
    private const string Bounds = nameof(IndexOutOfRangeException);
    private static readonly int[] Values = [int.MinValue, 41, int.MaxValue - 1, int.MaxValue];
    private static readonly int[] Ids = [0, 1, 2];
    private static HeapValue Link(int id) => id == 0 ? Null : Ref(id);
    private static HeapLocation Value(int id) => HeapLocation.Field(id, "Value");
    private static HeapLocation Child(int id) => HeapLocation.Field(id, "Child");

    private static CSharpCompilation Compile(string name, string code, params MetadataReference[] additional) =>
        CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(code, path: name + ".cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. additional],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static byte[] Emit(CSharpCompilation compilation, bool reference = false)
    {
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream, options: new Microsoft.CodeAnalysis.Emit.EmitOptions(
            metadataOnly: reference, includePrivateMembers: !reference));
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    internal static void Run()
    {
        var source = Compile("Library", Library);
        Check(new AnalysisSession(source), "C#", false, false);
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var image = Emit(source.WithOptions(source.Options.WithOptimizationLevel(level)));
            var client = Compile("Client", Client, MetadataReference.CreateFromImage(image));
            Check(new AnalysisSession(implementation: image), level.ToString(), true, false);
            Check(new AnalysisSession(client, image), "client + " + level, true, true);
        }
        Unsupported(source);
        AssemblyCollision();
        CallDepth();
        Console.WriteLine("Passed heap identity, exception prefixes, data dependencies, frames and escape.");
    }

    private static void Check(AnalysisSession session, string route, bool il, bool mixed)
    {
        HeapSummary Analyze(string name)
        {
            var summary = session.AnalyzeHeap((mixed ? "Use." : "Case.") + name);
            Require(summary.Complete, $"{route} {name}: {summary.Reason}");
            Require(summary.Model == (mixed ? HeapModel.Mixed : il ? HeapModel.ImplementationIL : HeapModel.CSharp) &&
                summary.Dependencies.Any(d => d.Kind == EvidenceKind.Source) == (!il || mixed) &&
                summary.Dependencies.Any(d => d.Kind == EvidenceKind.IL) == il, $"{route} {name} evidence");
            return summary;
        }

        foreach (var name in new[] { "Step", "Early", "Copy", "Copied", "CopyRef", "Twice", "Shared" })
            Boxes(Analyze(name), name, route, il);
        foreach (var name in new[] { "Elements", "Addresses" })
            Arrays(Analyze(name), name, route);
        Allocation(Analyze, route);
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private readonly record struct Effect(bool Write, HeapLocation Location, HeapValue Value);

    private static void Compare(HeapResult actual, string label, string? exception, HeapValue? result,
        HeapLocation? dependency, List<Effect> effects)
    {
        Require(actual.Complete, $"{label}: {actual.Reason}");
        Require((exception == null) == string.IsNullOrWhiteSpace(actual.FaultSite), label + " fault site");
        Require(actual.Exception == exception && actual.ReturnValue == result,
            $"{label} expected {exception ?? result?.ToString() ?? "void"}, got {actual.Exception ?? actual.ReturnValue?.ToString() ?? "void"}");
        Require(dependency == null ? actual.ReturnDependencies.IsEmpty :
            actual.ReturnDependencies.Length == 1 && actual.ReturnDependencies[0] == dependency,
            $"{label} return dependency expected {dependency}, got [{string.Join(", ", actual.ReturnDependencies)}]");
        var observed = actual.Effects.Select(e => new Effect(e.Write, e.Location, e.Value));
        if (!observed.SequenceEqual(effects) || actual.Effects.Any(e => !e.External || string.IsNullOrEmpty(e.Site)))
            throw new InvalidOperationException(
                $"{label} expected [{string.Join(", ", effects)}], got [{string.Join(", ", actual.Effects)}]");
        Require(actual.Allocated.IsEmpty && actual.Escaped.IsEmpty, label + " spurious allocation");
    }

    private static void Boxes(HeapSummary summary, string name, string route, bool il)
    {
        // Exhaust every pair of roots, values and (for Shared) outgoing edges
        // on two nodes. A third, unpassed node retains an alias of the first.
        int[] links = name == "Shared" ? Ids : [0];
        foreach (int x in Values)
        foreach (int y in Values)
        foreach (int p in links)
        foreach (int q in links)
        {
            var input = new HeapState().Object(1, "Box").Object(2, "Box").Object(3, "Box")
                .Field(1, "Value", Int(x)).Field(2, "Value", Int(y)).Field(3, "Value", Int(-3))
                .Field(1, "Child", Link(p)).Field(2, "Child", Link(q)).Field(3, "Child", Ref(1));
            foreach (int a in Ids)
            foreach (int b in Ids)
            {
                int[] after = [0, x, y];
                int[] children = [0, p, q];
                List<Effect> effects = [];
                int first = a, second = b;
                if (name == "Shared")
                {
                    // Argument expressions run before entering Step. A null child
                    // is a valid argument, a null parent fails on its own read.
                    if (a != 0) effects.Add(new(false, Child(a), Link(children[a])));
                    if (a != 0 && b != 0) effects.Add(new(false, Child(b), Link(children[b])));
                    first = b == 0 ? 0 : children[a];
                    second = children[b];
                }
                HeapValue? result = null;
                HeapLocation? dependency = null;
                string? error;
                if (name is "Copy" or "Copied" or "CopyRef")
                {
                    // C# simple assignment checks the receiver first under the
                    // chosen spec reading. In Copy's IL, stfld follows add.ovf.
                    bool early = !il || name == "CopyRef";
                    if (b == 0 || (early && a == 0)) error = NullFault;
                    else
                    {
                        effects.Add(new(false, Value(b), Int(after[b])));
                        error = after[b] == int.MaxValue ? Overflow : a == 0 ? NullFault : null;
                        if (error == null)
                        {
                            after[a] = after[b] + 1;
                            effects.Add(new(true, Value(a), Int(after[a])));
                            if (name == "Copied")
                            {
                                // The last read is of a, but only old b supplies the value.
                                result = Int(after[a]);
                                dependency = Value(b);
                                effects.Add(new(false, Value(a), Int(after[a])));
                            }
                        }
                    }
                }
                else if (first == 0 || (name == "Early" && second == 0))
                    error = NullFault;
                else
                {
                    effects.Add(new(false, Value(first), Int(after[first])));
                    error = after[first] == int.MaxValue ? Overflow : second == 0 ? NullFault : null;
                    if (error != Overflow)
                    {
                        after[first]++;
                        effects.Add(new(true, Value(first), Int(after[first])));
                    }
                    if (error == null)
                    {
                        effects.Add(new(false, Value(second), Int(after[second])));
                        if (name == "Twice")
                        {
                            effects.Add(new(false, Value(b), Int(after[b])));
                            if (after[b] == int.MaxValue) error = Overflow;
                            else
                            {
                                after[b]++;
                                effects.Add(new(true, Value(b), Int(after[b])));
                                effects.Add(new(false, Value(a), Int(after[a])));
                            }
                        }
                        if (error == null)
                        {
                            int returned = name == "Twice" ? a : second;
                            result = Int(after[returned]);
                            dependency = Value(returned);
                        }
                    }
                }

                string label = $"{route} {name}({a},{b}) values={x},{y} children={p},{q}";
                var r = summary.Evaluate(input, Link(a), Link(b));
                Compare(r, label, error, result, dependency, effects);
                if (name is "Step" or "Early")
                {
                    bool early = name == "Early";
                    HashSet<HeapLocation> guards = [HeapLocation.Argument(0)];
                    if (a != 0 && (early || error != Overflow)) guards.Add(HeapLocation.Argument(1));
                    if (a != 0 && (!early || b != 0)) guards.Add(Value(a));
                    Require(guards.SetEquals(r.ControlDependencies), label + " guard dependencies");
                }
                if (name is "Copy" or "CopyRef" or "Copied" && error == null)
                    Require(r.Effects.Single(e => e.Write).DataDependencies.SequenceEqual([Value(b)]),
                        label + " stored value dependencies");
                Require(r.After.Field(1, "Value") == Int(after[1]) && r.After.Field(2, "Value") == Int(after[2]) &&
                    r.After.Field(1, "Child") == Link(p) && r.After.Field(2, "Child") == Link(q) &&
                    r.After.Field(3, "Value") == Int(-3) && r.After.Field(3, "Child") == Ref(1) &&
                    input.Field(1, "Value") == Int(x) && input.Field(2, "Value") == Int(y), label + " frame");
            }
        }
    }

    private static void Arrays(HeapSummary summary, string name, string route)
    {
        int[][] rows = [[], [41, 41], [int.MaxValue, 41], []];
        int[] indices = [-1, 0, 1, 2];
        var input = new HeapState().Array(1, [.. rows[1]]).Array(2, [.. rows[2]]).Array(3);
        string? Fault(int id, int index) =>
            id == 0 ? NullFault : index < 0 || index >= rows[id].Length ? Bounds : null;

        for (int a = 0; a < rows.Length; a++)
        for (int b = 0; b < rows.Length; b++)
        foreach (int i in indices)
        foreach (int j in indices)
        {
            string label = $"{route} {name}({a}[{i}],{b}[{j}])";
            List<Effect> effects = [];
            HeapValue? result = null;
            HeapLocation? dependency = null;
            var error = Fault(a, i) ?? (name == "Addresses" ? Fault(b, j) : null);
            bool wrote = error == null && rows[a][i] != int.MaxValue;
            if (error == null)
            {
                effects.Add(new(false, HeapLocation.Element(a, i), Int(rows[a][i])));
                error = wrote ? Fault(b, j) : Overflow;
                if (wrote) effects.Add(new(true, HeapLocation.Element(a, i), Int(rows[a][i] + 1)));
                if (error == null)
                {
                    result = Int(rows[b][j] + (a == b && i == j ? 1 : 0));
                    dependency = HeapLocation.Element(b, j);
                    effects.Add(new(false, HeapLocation.Element(b, j), result.Value));
                }
            }
            var r = summary.Evaluate(input, Link(a), Int(i), Link(b), Int(j));
            Compare(r, label, error, result, dependency, effects);
            for (int id = 1; id < rows.Length; id++)
            for (int index = 0; index < rows[id].Length; index++)
                Require(r.After.Element(id, index) == rows[id][index] + (wrote && id == a && index == i ? 1 : 0) &&
                    input.Element(id, index) == rows[id][index], label + " frame");
        }
    }

    private static void Allocation(Func<string, HeapSummary> analyze, string route)
    {
        var input = new HeapState().Object(1, "Box").Field(1, "Value", Int(41))
            .Field(1, "Child", Ref(1)).Array(2, 41).Static("Case.Count", Int(9));
        var local = analyze("Private").Evaluate(input);
        Require(local.Complete && local.Exception == null && local.ReturnValue == Int(0) &&
            local.ReturnDependencies.IsEmpty && local.Allocated.Distinct().Count() == 2 &&
            local.Escaped.IsEmpty && local.Effects.Length == 3 && local.Effects.All(e => !e.External),
            $"{route} private allocations: {local.Reason}");

        var cycle = analyze("Cycle").Evaluate(input);
        Require(cycle.Complete && cycle.Exception == null && cycle.Allocated.Length == 2 &&
            cycle.Allocated.All(id => id > 2) && cycle.Escaped.Length == 2 &&
            cycle.Allocated.All(cycle.Escaped.Contains) && cycle.Effects.All(e => !e.External),
            $"{route} escaped cycle: {cycle.Reason}");
        int root = cycle.ReturnValue!.Value.ObjectId;
        Require(cycle.After.Int32Field(root, "Value") == 0, route + " fresh default field");
        int child = cycle.After.Field(root, "Child").ObjectId;
        Require(root != child && cycle.Escaped.Contains(root) && cycle.Escaped.Contains(child) &&
            cycle.After.Field(child, "Child") == Ref(root), route + " returned graph");
        var chained = analyze("Step").Evaluate(cycle.After, Ref(root), Ref(child));
        Require(chained.Complete && chained.Exception == null && chained.ReturnValue == Int(0) &&
            chained.After.Field(root, "Value") == Int(1) && chained.ReturnDependencies.SequenceEqual([Value(child)]) &&
            chained.Effects is [{ External: true }, { External: true }, { External: true }],
            $"{route} defaults and entry identity after escape: {chained.Reason}");

        var borrowed = analyze("Borrow").Evaluate(input, Ref(1));
        Require(borrowed.Complete && borrowed.Exception == null && borrowed.ReturnValue == Int(42) &&
            borrowed.ReturnDependencies.SequenceEqual([Value(1)]) && borrowed.After.Field(1, "Value") == Int(42) &&
            borrowed.Allocated.Length == 1 && borrowed.Escaped.IsEmpty &&
            borrowed.Effects.Select(e => e.External).SequenceEqual([false, false, true, true, true]),
            $"{route} external child of fresh parent: {borrowed.Reason}");

        // A new object can escape through a store before a later read throws.
        var published = analyze("Publish").Evaluate(input, Ref(1), Null);
        Require(published.Complete && published.Exception == NullFault && published.ReturnValue == null &&
            published.Allocated.Length == 1 && published.Escaped.SequenceEqual(published.Allocated) &&
            published.After.Field(1, "Child") == Ref(published.Allocated[0]) &&
            published.After.Field(published.Allocated[0], "Value") == Int(1) &&
            published.Effects.Select(e => e.External).SequenceEqual([true, true, false, false]),
            $"{route} escape on exceptional exit: {published.Reason}");

        var array = analyze("Rebind").Evaluate(input, Ref(2));
        Require(array.Complete && array.Exception == null && array.ReturnValue == Int(41) &&
            array.ReturnDependencies.SequenceEqual([HeapLocation.Element(2, 0)]) && array.After.Element(2, 0) == 41 &&
            array.Allocated.Length == 1 && array.Escaped.IsEmpty && array.After.Element(array.Allocated[0], 0) == 7 &&
            array.Effects is [{ External: false, Write: true }, { External: true, Write: false }],
            $"{route} array rebind: {array.Reason}");

        var recorded = analyze("Record").Evaluate(input, Null);
        Require(recorded.Complete && recorded.Exception == NullFault && recorded.ReturnValue == null &&
            recorded.After.Static("Case.Count") == Int(10) && input.Static("Case.Count") == Int(9) &&
            recorded.Effects is [{ External: true, Write: false }, { External: true, Write: true }] &&
            recorded.Effects.All(e => e.Location == HeapLocation.Static("Case.Count")),
            $"{route} static update on exceptional exit: {recorded.Reason}");
    }

    private static void Unsupported(CSharpCompilation source)
    {
        var negative = Compile("Limits", """
            using System;
            using System.Runtime.InteropServices;
            sealed class Custom { public int Value; public Custom() { Value = 42; } }
            sealed class Cleanup { ~Cleanup() { } }
            sealed class Initialized { public static int N; static Initialized() { N = 1; } }
            [StructLayout(LayoutKind.Explicit)]
            sealed class Overlap { [FieldOffset(0)] public int X; [FieldOffset(0)] public int Y; }
            static class Limits
            {
                [ThreadStatic] static int n;
                static int Thread() => n;
                static Custom Construct() => new Custom();
                static Cleanup FinalizeLater() => new Cleanup();
                static int Start() => Initialized.N;
                static int Overlay(Overlap a) { a.X = 7; return a.Y; }
                static int Missing() => Environment.TickCount;
                static int Again() => Again();
                static uint Unsigned(uint x) => x;
                static bool Flag(bool x) => x;
            }
            """);
        foreach (var session in new[] { new AnalysisSession(negative), new AnalysisSession(implementation: Emit(negative)) })
        foreach (var name in new[] { "Thread", "Construct", "FinalizeLater", "Start", "Overlay", "Missing",
            "Again", "Unsigned", "Flag" })
            Unknown(session, "Limits." + name);

        var image = Emit(source);
        var client = Compile("Client", Client, MetadataReference.CreateFromImage(image));
        Unknown(new AnalysisSession(client), "Use.Step");
        Unknown(new AnalysisSession(client, Emit(source, reference: true)), "Use.Step");
        Unknown(new AnalysisSession(source, options: new(TimeLimit: TimeSpan.Zero)), "Case.Step");

        var session1 = new AnalysisSession(client, image);
        var step = session1.AnalyzeHeap("Use.Step");
        var original = new HeapState().Object(1, "Box").Field(1, "Value", Int(41));
        var partial = step.Evaluate(original.Object(2, "Box"), Ref(1), Ref(2));
        Require(!partial.Complete && !string.IsNullOrWhiteSpace(partial.Reason) &&
            partial.Effects is [{ Write: false }, { Write: true }] && partial.Effects[1].Value == Int(42),
            "missing b.Value erased the known write to a");
        Throws<InvalidOperationException>(() => _ = partial.After);
        Throws<ArgumentException>(() => original.Array(1, 99));
        Throws<ArgumentException>(() => original.Field(1, "Child", Ref(2)));
        Throws<OperationCanceledException>(() => session1.AnalyzeHeap("Use.Step", new(true)));
        Throws<OperationCanceledException>(() => step.Evaluate(original, [Ref(1), Ref(1)], new(), new(true)));
        var limited = step.Evaluate(original, [Ref(1), Ref(1)], new(WorkLimit: 0));
        Require(!limited.Complete && !string.IsNullOrWhiteSpace(limited.Reason), "work limit yielded a result");
        var replacement = Emit(Compile("Library", Library.Replace("checked(a.Value + 1)", "checked(a.Value + 2)")));
        var updated = session1.Update(client, replacement).AnalyzeHeap("Use.Step");
        Require(updated.Complete && updated.Evaluate(original, Ref(1), Ref(1)).ReturnValue == Int(43) &&
            step.Evaluate(original, Ref(1), Ref(1)).ReturnValue == Int(42) &&
            !updated.Dependencies.Where(d => d.Kind == EvidenceKind.IL).Intersect(step.Dependencies).Any(),
            "replaced implementation retained a stale result");
        foreach (var state in new[] { new HeapState(), new HeapState().Object(1, "Box"),
            new HeapState().Array(1, 41), new HeapState().Object(1, "Other").Field(1, "Value", Int(41)) })
        {
            var r = step.Evaluate(state, Ref(1), Ref(1));
            Require(!r.Complete && !string.IsNullOrWhiteSpace(r.Reason), "invalid heap was silently completed");
        }

        static void Throws<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException($"Expected {typeof(T).Name}");
        }
    }

    private static void Unknown(AnalysisSession session, string key)
    {
        var s = session.AnalyzeHeap(key);
        Require(!s.Complete && !string.IsNullOrWhiteSpace(s.Reason), $"unexpected guarantee for {key}");
    }

    private static void AssemblyCollision()
    {
        var image = Emit(Compile("Hidden", """
            internal static class Same { internal static int X; }
            public static class Api { public static void Set() { Same.X = 2; } }
            """));
        const string client = """
            static class Same
            {
                static int X;
                public static int Run() { X = 1; Api.Set(); return X; }
            }
            """;
        AnalysisSession Mixed(string text) =>
            new(Compile("Client", text, MetadataReference.CreateFromImage(image)), image);
        // Same.X denotes two distinct static fields. A name-only store cannot
        // answer this query, even when the colliding type in the DLL is hidden.
        Unknown(Mixed(client), "Same.Run");
        var distinct = Mixed(client.Replace("Same", "Local")).AnalyzeHeap("Local.Run");
        var r = distinct.Evaluate(new HeapState().Static("Same.X", Int(0)).Static("Local.X", Int(0)));
        Require(r.Complete && r.Exception == null && r.ReturnValue == Int(1) &&
            r.After.Static("Same.X") == Int(2) && r.After.Static("Local.X") == Int(1),
            $"mixed distinct static fields: {r.Reason}");
    }

    private static void CallDepth()
    {
        var source = Compile("Depth", "static class Chain { static int M0() => 7;" +
            string.Concat(Enumerable.Range(1, 65).Select(i => $"static int M{i}() => M{i - 1}();")) + "}");
        var image = Emit(source);
        foreach (bool il in new[] { false, true })
        {
            AnalysisSession Fresh() => il ? new(implementation: image) : new(source);
            Unknown(Fresh(), "Chain.M65");
            var warm = Fresh();
            for (int i = 0; i < 64; i++)
            {
                var s = warm.AnalyzeHeap($"Chain.M{i}");
                Require(s.Complete, $"depth {i + 1} (IL={il}): {s.Reason}");
            }
            // Looking up a cached callee must still account for its own calls.
            Unknown(warm, "Chain.M65");
        }
    }
}
