using System.Text.Json;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapConditionChecks
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run(bool export = false)
    {
        const string source = """
            sealed class Box { public int Value; }
            static class Operations
            {
                static int Step(Box a, Box b) { a.Value = checked(a.Value + 1); return b.Value; }
                static int Cells(ref int a, ref int b) { a = checked(a + 1); return b; }
                static int Early(Box a, Box b) => Cells(ref a.Value, ref b.Value);
                static void Copy(Box a, Box b) => a.Value = checked(b.Value + 1);
                static int Twice(Box a, Box b) { Step(a, b); return Step(a, b); }
                static int Old(Box a, Box b) { int x = b.Value; Step(a, b); return x; }
                static int Add(int[] a) { a[0] = checked(a[0] + a[0]); return a[0]; }
                static int Read(int[] a, int index) => a[index];
                static int Put(Box a, Box b) { a.Value = 0; return 0; }
                static int Zero(Box a, Box b) => 0;
                static void WriteA(Box a) { a.Value = 1; a.Value = 0; }
                static void WriteB(Box a) { a.Value = 2; a.Value = 0; }
                static int Repeat(Box a, int n)
                {
                    if (n == 0) return a.Value;
                    Step(a, a);
                    return Repeat(a, n - 1);
                }
                static int AddTwo(Box a, int n) { a.Value = checked(a.Value + 2); return a.Value; }
                static int Branch(Box a, int n) { if (n == 0) return a.Value; return n; }
                static int Spin(Box a, int n) => Spin(a, n);
                static int Idempotent(Box a) { a.Value = 0; return Idempotent(a); }
                static int Minus(int x) => checked(x - 2);
            }
            """;
        var compilation = CSharpCompilation.Create("Queries", [CSharpSyntaxTree.ParseText(source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var pe = new MemoryStream();
        Require(compilation.Emit(pe).Success, "Heap query fixture");
        var input = new HeapState().Object(1, "Box").Field(1, "Value", Int(41))
            .Object(2, "Box").Field(2, "Value", Int(41));
        var same = new HeapDomain(input, [Ref(1), Ref(1)], HeapLocation.Field(1, "Value"));
        var separate = same with { Arguments = [Ref(1), Ref(2)] };
        var bad = same with { Arguments = [Ref(1), Null] };
        var missing = same with { Arguments = [Null, Ref(1)] };
        var csharp = new AnalysisSession(compilation);
        var binary = new AnalysisSession(implementation: pe.ToArray());
        const ulong all = 1UL << 32;
        void Check(string key, HeapCondition c, ulong count, Func<int, bool> reference)
        {
            Require(c.Complete && c.Count == count, $"{key} count={c.Count}, expected {count}, reason={c.Reason}");
            Require(c.Verdict == (count == all ? Verdict.Proved : Verdict.Refuted), key + " verdict");
            Require(count == all ? c.Counterexample == null : c.Counterexample is int n && !reference(n),
                key + " counterexample");
            foreach (int x in new[] { int.MinValue, int.MinValue + 1, int.MinValue + 2, -1073741825,
                -1073741824, -1, 0, 1, 41, 1073741823, 1073741824, int.MaxValue - 2, int.MaxValue - 1, int.MaxValue })
                Require(c.Accepts(x) == reference(x), $"{key} at {x}");
            if (export) Console.WriteLine(JsonSerializer.Serialize(new { key, c.Root, c.Nodes, c.Count, c.Counterexample }));
        }

        foreach (var session in new[] { csharp, binary })
        {
            string route = session == csharp ? "source-" : "il-";
            HeapSummary Method(string name) => session.AnalyzeHeap("Operations." + name);
            var step = Method("Step");
            var early = Method("Early");
            var twice = Method("Twice");
            Require(ReferenceEquals(step, Method("Step")) && session.Reused >= 3, "callee reuse");
            Check(route + "safe", step.InferPrecondition(HeapProperty.NoException, same), all - 1, x => x < int.MaxValue);
            Check(route + "twice", twice.InferPrecondition(HeapProperty.NoException, same), all - 2, x => x < int.MaxValue - 1);
            Check(route + "write", step.InferPrecondition(HeapProperty.NoExternalWrite, bad), 1, x => x == int.MaxValue);
            Check(route + "early", early.InferPrecondition(HeapProperty.NoExternalRead, bad), all, _ => true);
            Check(route + "same", step.SubstitutionCondition(early, same), all, _ => true);
            Check(route + "null", step.SubstitutionCondition(early, bad), 0, _ => false);
            Check(route + "error", step.SubstitutionCondition(early, bad, Observe.Exception), all - 1, x => x < int.MaxValue);
            Check(route + "state", step.SubstitutionCondition(early, bad, Observe.ExternalState), 1, x => x == int.MaxValue);
            Check(route + "old", step.SubstitutionCondition(Method("Old"), same, Observe.Return), 1, x => x == int.MaxValue);
            Check(route + "distinct", step.SubstitutionCondition(Method("Old"), separate, Observe.Return), all, _ => true);
            // Observe.Accesses selects addresses and directions, not intermediate values.
            var one = same with { Arguments = [Ref(1)] };
            Require(Method("WriteA").SubstitutionCondition(Method("WriteB"), one).Verdict == Verdict.Proved &&
                Method("WriteA").Evaluate(input, Ref(1)).Effects[0].Value !=
                Method("WriteB").Evaluate(input, Ref(1)).Effects[0].Value, "access observation");
            var put = Method("Put").SubstitutionCondition(Method("Zero"), same, Observe.ExternalState);
            Check(route + "put", put, 1, x => x == 0);
            Require(same.Replay(put.Subject, put.Counterexample!.Value).After.Field(1, "Value") !=
                same.Replay(put.Other!, put.Counterexample.Value).After.Field(1, "Value"), "replay");
            Check(route + "minus", Method("Minus").InferPrecondition(HeapProperty.NoException,
                new(new(), [Int(0)], HeapLocation.Argument(0))), all - 2, x => x >= int.MinValue + 2);
            var array = new HeapDomain(new HeapState().Array(1, 0), [Ref(1)], HeapLocation.Element(1, 0));
            Check(route + "double", Method("Add").InferPrecondition(HeapProperty.NoException, array),
                all / 2, x => x is >= -1073741824 and <= 1073741823);
            var repeat = Method("Repeat");
            var two = same with { Arguments = [Ref(1), Int(2)] };
            Check(route + "repeat", repeat.InferPrecondition(HeapProperty.NoException, two),
                all - 2, x => x < int.MaxValue - 1);
            var replace = repeat.SubstitutionCondition(Method("AddTwo"), two,
                Observe.Exception | Observe.Return | Observe.ExternalState);
            Check(route + "fuse", replace, all - 1, x => x != int.MaxValue - 1);
            var witness = replace.Counterexample!.Value;
            var original = two.Replay(repeat, witness);
            var fused = two.Replay(replace.Other!, witness);
            Require(original.Exception == nameof(OverflowException) && fused.Exception == original.Exception &&
                original.After.Field(1, "Value") == Int(int.MaxValue) &&
                fused.After.Field(1, "Value") == Int(int.MaxValue - 1), "changed exceptional store");
            var looping = Method("Idempotent").Evaluate(input, [Ref(1)], new(WorkLimit: 200));
            Require(looping.Outcome == HeapOutcome.Unknown && looping.Effects.Length > 1, "store resets history");
            var variableCount = two with { Variable = HeapLocation.Argument(1) };
            var symbolicIndex = array with { Variable = HeapLocation.Argument(1), Arguments = [Ref(1), Int(0)] };
            foreach (var unknown in new[] {
                Method("Branch").InferPrecondition(HeapProperty.NoException, variableCount),
                repeat.InferPrecondition(HeapProperty.NoException, variableCount),
                Method("Spin").InferPrecondition(HeapProperty.NoException, two),
                Method("Read").InferPrecondition(HeapProperty.NoException, symbolicIndex),
                step.SubstitutionCondition(early, same, options: new(WorkLimit: 12)),
                step.SubstitutionCondition(early, same, options: new(TimeLimit: TimeSpan.Zero)),
                step.SubstitutionCondition(Method("Copy"), same),
                step.InferPrecondition(HeapProperty.NoException, same with { Variable = HeapLocation.Argument(0) })
            })
                Require(unknown.Verdict == Verdict.Unknown && unknown.Reason != null && unknown.Count == null &&
                    unknown.Counterexample == null && unknown.Nodes.IsEmpty, "unconfirmed condition");
        }

        var copy = csharp.AnalyzeHeap("Operations.Copy");
        var other = binary.AnalyzeHeap("Operations.Copy");
        Check("cross-error", copy.SubstitutionCondition(other, missing, Observe.Exception), all - 1, x => x < int.MaxValue);
        Check("cross-access", copy.SubstitutionCondition(other, missing, Observe.Accesses), 0, _ => false);
        Check("cross-state", copy.SubstitutionCondition(other, missing, Observe.ExternalState), all, _ => true);
        Check("cross-valid", copy.SubstitutionCondition(other, separate), all, _ => true);
        if (!export) Console.WriteLine("Passed heap preconditions, observational comparisons and replay.");
    }
}
