using System.Text.Json;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapFreshConditionChecks
{
    private const string Source = """
        sealed class Box
        {
            public int Value;
            public Box Child;
            public Box() { }
            public Box(int x) { Value = x; }
        }
        static class Build
        {
            static Box Copy(Box p) => new Box(p.Value);
            static Box Constant(Box p) => new Box(17);
            static Box Original(Box p) => p;
            static Box Garbage(Box p)
            {
                var unused = new Box(p.Value + 1);
                return Copy(p);
            }

            static void Publish(Box p)
            {
                var b = Copy(p);
                p.Child = b;
                b.Value = checked(p.Value + 1);
            }
            static void Default(Box p)
            {
                var b = new Box();
                p.Child = b;
                b.Value = checked(p.Value + 1);
            }
            static void Tail(Box p)
            {
                Publish(p);
                p.Child.Value = 42;
            }
            static void Repoint(Box p)
            {
                var a = Copy(p);
                p.Child = Copy(p);
                a.Value = checked(p.Value + 1);
                p.Child = a;
            }

            static Box Shared(Box p)
            {
                int x = checked(p.Value + 1);
                var a = new Box(x);
                var b = new Box(x);
                p.Child = a;
                return a;
            }
            static Box Split(Box p)
            {
                int x = checked(p.Value + 1);
                var a = new Box(x);
                var b = new Box(x);
                p.Child = a;
                return b;
            }

            static int[] Fill(int[] p)
            {
                var a = new int[2];
                a[1] = p[0];
                return a;
            }
            static int[] Empty(int[] p) => new int[2];
            static int[] Longer(int[] p) => new int[3];
            static int[] Variable(int[] p) => new int[p[0]];
            static void Clear(int[] p) { p[0] = 0; }
            static void Keep(int[] p) { }
        }
        """;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run(bool export = false)
    {
        var source = CSharpCompilation.Create("FreshQueries", [CSharpSyntaxTree.ParseText(Source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var pe = new MemoryStream();
        Require(source.Emit(pe).Success, "Fresh condition fixture");
        var csharp = new AnalysisSession(source);
        var box = new HeapDomain(new HeapState().Object(1, "Box").Field(1, "Value", Int(41)).Field(1, "Child", Null),
            [Ref(1)], HeapLocation.Field(1, "Value"));
        var array = new HeapDomain(new HeapState().Array(1, 0), [Ref(1)], HeapLocation.Element(1, 0));
        const ulong all = 1UL << 32;
        foreach (var session in new[] { csharp, new AnalysisSession(implementation: pe.ToArray()) })
        {
            string prefix = session == csharp ? "source-fresh-" : "il-fresh-";
            HeapSummary Method(string name) => session.AnalyzeHeap("Build." + name);
            void Check(string name, HeapCondition c, ulong count, Func<int, bool> expected)
            {
                string key = prefix + name;
                Require(c.Complete && c.Count == count && c.Verdict == (count == all ? Verdict.Proved : Verdict.Refuted),
                    $"{key} expected {count}, got {c.Count} {c.Reason}");
                Require(count == all ? c.Counterexample == null : c.Counterexample is int n && !expected(n),
                    key + " counterexample");
                foreach (int x in new[] { int.MinValue, -1, 0, 1, 17, 41, 42, int.MaxValue - 1, int.MaxValue })
                    Require(c.Accepts(x) == expected(x), $"{key} at {x}");
                if (export) Console.WriteLine(JsonSerializer.Serialize(new { key, c.Root, c.Nodes, c.Count, c.Counterexample }));
            }

            var copy = Method("Copy");
            Check("copy", copy.SubstitutionCondition(Method("Constant"), box, Observe.Return), 1, x => x == 17);
            Alternatives(copy, Method("Constant"), box);
            Check("original", copy.SubstitutionCondition(Method("Original"), box, Observe.Return), 0, _ => false);
            Check("garbage", copy.SubstitutionCondition(Method("Garbage"), box,
                Observe.Return | Observe.ExternalState), all, _ => true);
            Check("garbage-trace", copy.SubstitutionCondition(Method("Garbage"), box, Observe.Accesses), 0, _ => false);

            var publish = Method("Publish");
            Check("safe", publish.InferPrecondition(HeapProperty.NoException, box), all - 1, x => x != int.MaxValue);
            Check("published", publish.InferPrecondition(HeapProperty.NoExternalWrite, box), 0, _ => false);
            // On overflow the published child retains its initial field. On
            // success the common store overwrites that field before returning.
            var initial = publish.SubstitutionCondition(Method("Default"), box, Observe.ExternalState);
            Check("prefix", initial, all - 1, x => x != int.MaxValue);
            int fault = initial.Counterexample!.Value;
            var before = box.Replay(publish, fault);
            var zero = box.Replay(initial.Other!, fault);
            Require(before.Exception == nameof(OverflowException) && zero.Exception == before.Exception &&
                Published(before) == int.MaxValue && Published(zero) == 0, prefix + "published overflow");

            var tail = publish.SubstitutionCondition(Method("Tail"), box, Observe.ExternalState | Observe.Exception);
            Check("tail", tail, 2, x => x is 41 or int.MaxValue);
            int normal = tail.Counterexample!.Value;
            var left = box.Replay(publish, normal);
            var right = box.Replay(tail.Other!, normal);
            Require(left.Outcome == HeapOutcome.Returned && right.Outcome == HeapOutcome.Returned &&
                Published(left) == normal + 1 && Published(right) == 42 && normal != 41, prefix + "normal store");
            Check("tail-trace", publish.SubstitutionCondition(tail.Other!, box, Observe.Accesses), 1, x => x == int.MaxValue);
            // Publish's only child must map to Repoint's second allocation on
            // overflow and its first on success. Each exit needs its own map.
            Check("repoint", publish.SubstitutionCondition(Method("Repoint"), box, Observe.ExternalState), all, _ => true);

            var shared = Method("Shared");
            var split = Method("Split");
            Check("unpublished", shared.InferPrecondition(HeapProperty.NoExternalWrite, box), 1, x => x == int.MaxValue);
            Check("return", shared.SubstitutionCondition(split, box, Observe.Return), all, _ => true);
            Check("state", shared.SubstitutionCondition(split, box, Observe.ExternalState), all, _ => true);
            Check("joint", shared.SubstitutionCondition(split, box, Observe.Return | Observe.ExternalState),
                1, x => x == int.MaxValue);
            Check("joint-trace", shared.SubstitutionCondition(split, box, Observe.Return | Observe.Accesses),
                1, x => x == int.MaxValue);

            var fill = Method("Fill");
            Check("array", fill.SubstitutionCondition(Method("Empty"), array, Observe.Return), 1, x => x == 0);
            Check("length", fill.SubstitutionCondition(Method("Longer"), array, Observe.Return), 0, _ => false);
            // The entry element is sparse because its concrete seed is zero.
            Check("sparse", Method("Clear").SubstitutionCondition(Method("Keep"), array, Observe.ExternalState),
                1, x => x == 0);
            var variable = Method("Variable");
            Require(variable.Complete, variable.Reason ?? "Variable length fixture");
            foreach (var unknown in new[] {
                variable.InferPrecondition(HeapProperty.NoException, array),
                variable.SubstitutionCondition(variable, array),
                publish.SubstitutionCondition(tail.Other!, box, tail.Observations!.Value,
                    options: new(WorkLimit: checked((int)tail.Work - 1)))
            })
                Require(unknown.Verdict == Verdict.Unknown && unknown.Reason != null && unknown.Count == null &&
                    unknown.Counterexample == null && unknown.Root == null && unknown.Nodes.IsEmpty, prefix + "unknown");
        }
        if (!export) Console.WriteLine("Passed symbolic allocation, joint aliasing and publication at exceptional exits.");
    }

    private static int Published(HeapResult result)
    {
        int child = result.After.ReferenceField(1, "Child").ObjectId;
        Require(result.Escaped.SequenceEqual([child]), "Escaped child");
        return result.After.Int32Field(child, "Value");
    }

    private static void Alternatives(HeapSummary copy, HeapSummary constant, HeapDomain box)
    {
        var missing = box.State.Object(2, "Box");
        var inputs = new HeapAlternatives(missing.Field(2, "Value", Int(17)), [[Ref(2)], [Ref(1)]]);
        var q = copy.SubstitutionCondition(constant, inputs, box.Variable, Observe.Return);
        Require(q.Verdict == Verdict.Refuted && q.All.Count == 1 && q.All.Accepts(17) && q.Any.Count == 1UL << 32,
            q.Reason ?? "Fresh return over alternative arguments");
        static int Returned(HeapResult result) => result.After.Int32Field(result.ReturnValue!.Value.ObjectId, "Value");
        Require(q.Witness is { CaseIndex: 0 } yes && Returned(yes.Replay(copy)) == 17 &&
            Returned(yes.Replay(constant)) == 17, "Fresh return agreement");
        Require(q.Counterexample is { CaseIndex: 1, Value: not 17 } no && Returned(no.Replay(copy)) == no.Value &&
            Returned(no.Replay(constant)) == 17, "Fresh return disagreement");
        var unknown = copy.SubstitutionCondition(constant, inputs with { State = missing }, box.Variable, Observe.Return);
        Require(unknown.Verdict == Verdict.Unknown && unknown.Witness == null && unknown.Counterexample == null,
            "Unknown field in an alternative");
    }
}
