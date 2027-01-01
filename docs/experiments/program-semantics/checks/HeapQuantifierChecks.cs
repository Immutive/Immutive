using System.Text.Json;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapQuantifierChecks
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run(bool export = false)
    {
        const string source = """
            sealed class Box { public int Value; }
            static class Cases
            {
                static int Step(Box a, Box b) { a.Value = checked(a.Value + 1); return b.Value; }
                static int Old(Box a, Box b) { int old = b.Value; Step(a, b); return old; }
                static int Cells(ref int a, ref int b) { a = checked(a + 1); return b; }
                static int Early(Box a, Box b) => Cells(ref a.Value, ref b.Value);
                static int Add(Box a, Box b) => checked(a.Value + b.Value);
                static void Copy(Box a, Box b) { a.Value = b.Value; }
                static void Skip(Box a, Box b) { }
                static int Repeat(Box a, int n)
                {
                    if (n == 0) return checked(a.Value + 1);
                    return Repeat(a, n - 1);
                }
            }
            """;
        var compilation = CSharpCompilation.Create("Aliases", [CSharpSyntaxTree.ParseText(source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var image = new MemoryStream();
        Require(compilation.Emit(image).Success, "Compile alias cases");
        const ulong all = 1UL << 32;
        const int max = int.MaxValue;
        var state = new HeapState().Object(1, "Box").Field(1, "Value", Int(41))
            .Object(2, "Box").Field(2, "Value", Int(41))
            .Object(3, "Box").Field(3, "Value", Int(max))
            .Object(4, "Box").Field(4, "Value", Int(-1))
            .Object(5, "Box").Field(5, "Value", Int(1))
            .Object(6, "Box").Field(6, "Value", Int(2));
        var variable = HeapLocation.Field(1, "Value");
        var swap = new HeapAlternatives(state, [[Ref(1), Ref(2)], [Ref(2), Ref(1)]]);
        var same = new HeapAlternatives(state, [[Ref(1), Ref(1)], [Ref(2), Ref(2)]]);
        var overflow = new HeapAlternatives(state, [[Ref(3), Ref(1)], [Ref(1), Ref(2)]]);
        var nullable = new HeapAlternatives(state, [[Ref(1), Null], [Ref(1), Ref(1)]]);
        var offsets = new HeapAlternatives(state, [[Ref(1), Ref(4)], [Ref(1), Ref(5)]]);
        var increments = new HeapAlternatives(state, [[Ref(1), Ref(5)], [Ref(1), Ref(6)]]);

        var csharp = new AnalysisSession(compilation);
        foreach (var session in new[] { csharp, new AnalysisSession(implementation: image.ToArray()) })
        {
            string route = session == csharp ? "source-" : "il-";
            HeapSummary Method(string name) => session.AnalyzeHeap("Cases." + name);
            var step = Method("Step");
            var old = Method("Old");
            var early = Method("Early");
            var add = Method("Add");
            var copy = Method("Copy");
            var skip = Method("Skip");

            void Check(string name, HeapAlternatives inputs, HeapQuantifiedCondition q, ulong every, ulong some,
                Func<int, int, bool> formula, HeapSummary first, Func<HeapResult, HeapResult?, bool> holds,
                HeapSummary? second = null)
            {
                string key = route + name;
                Require(q.Complete && q.All.Count == every && q.Any.Count == some &&
                    q.Verdict == (every == all ? Verdict.Proved : Verdict.Refuted), $"{key}: {q.Reason}");
                foreach (int x in new[] { int.MinValue, int.MinValue + 1, -2, -1, 0, 1, 2, 41, max - 1, max })
                {
                    var cases = Enumerable.Range(0, inputs.Cases.Length);
                    Require(q.All.Accepts(x) == cases.All(i => formula(i, x)) &&
                        q.Any.Accepts(x) == cases.Any(i => formula(i, x)), $"{key} at {x}");
                }

                object? Replay(HeapWitness? witness, bool positive, bool needed)
                {
                    Require((witness != null) == needed, key + " witness existence");
                    if (witness == null) return null;
                    int i = witness.CaseIndex, x = witness.Value;
                    Require((uint)i < inputs.Cases.Length && formula(i, x) == positive, key + " witness tuple");
                    HeapResult Apply(HeapSummary method)
                    {
                        var result = witness.Replay(method);
                        Require(result.Complete && result.Before.Field(1, "Value") == Int(x) &&
                            result.Arguments.SequenceEqual(inputs.Cases[i]), key + " replay binding");
                        return result;
                    }
                    Require(holds(Apply(first), second == null ? null : Apply(second)) == positive, key + " replay");
                    return new { witness.CaseIndex, witness.Value };
                }
                var witness = Replay(q.Witness, true, some != 0);
                var counterexample = Replay(q.Counterexample, false, every != all);
                if (export) Console.WriteLine(JsonSerializer.Serialize(new
                {
                    key, All = new { q.All.Root, q.All.Nodes, q.All.Count },
                    Any = new { q.Any.Root, q.Any.Nodes, q.Any.Count }, witness, counterexample
                }));
            }

            // Both domains have identical per-argument marginals. Taking their
            // Cartesian product invents an alias in swap and a distinct pair in same.
            Check("swap", swap, step.SubstitutionCondition(old, swap, variable, Observe.Return),
                all, all, (_, _) => true, step, (a, b) => a.ReturnValue == b!.ReturnValue, old);
            Check("alias", same, step.SubstitutionCondition(old, same, variable, Observe.Return),
                0, 1, (i, x) => i == 0 && x == max, step, (a, b) => a.ReturnValue == b!.ReturnValue, old);
            Check("safe-pair", overflow, step.InferPrecondition(HeapProperty.NoException, overflow, variable),
                0, all - 1, (i, x) => i == 1 && x < max, step, (a, _) => a.Exception == null);
            Check("untouched", overflow, step.InferPrecondition(HeapProperty.NoExternalWrite, overflow, variable),
                1, all, (i, x) => i == 0 || x == max, step, (a, _) => a.Effects.All(e => !e.Write));

            // If b is null, Early never reads. Step reads and either throws
            // before storing (MaxValue), or stores before the null failure.
            Check("no-read", nullable, step.InferPrecondition(HeapProperty.NoExternalRead, nullable, variable),
                0, 0, (_, _) => false, step, (a, _) => a.Effects.IsEmpty);
            Check("early-read", nullable, early.InferPrecondition(HeapProperty.NoExternalRead, nullable, variable),
                0, all, (i, _) => i == 0, early, (a, _) => a.Effects.IsEmpty);
            Check("same-error", nullable, step.SubstitutionCondition(early, nullable, variable, Observe.Exception),
                all - 1, all, (i, x) => i == 1 || x < max, step, (a, b) => a.Exception == b!.Exception, early);
            Check("same-state", nullable, step.SubstitutionCondition(early, nullable, variable, Observe.ExternalState),
                1, all, (i, x) => i == 1 || x == max, step,
                (a, b) => a.After.Field(1, "Value") == b!.After.Field(1, "Value"), early);

            // No x satisfies both Copy == Skip cases. Each has its own singleton.
            Check("copy", offsets, copy.SubstitutionCondition(skip, offsets, variable, Observe.ExternalState),
                0, 2, (i, x) => x == (i == 0 ? -1 : 1), copy,
                (a, b) => a.After.Field(1, "Value") == b!.After.Field(1, "Value"), skip);
            var sum = add.InferPrecondition(HeapProperty.NoException, offsets, variable);
            Check("sum", offsets, sum, all - 2, all, (i, x) => i == 0 ? x > int.MinValue : x < max,
                add, (a, _) => a.Exception == null);
            // At MaxValue - 1 only the +1 tuple succeeds. Both projections
            // have a nonconstant root, and neither can stand in for the other.
            Check("increment", increments, add.InferPrecondition(HeapProperty.NoException, increments, variable),
                all - 2, all - 1, (i, x) => x < max - i, add, (a, _) => a.Exception == null);

            // The limit suffices for either single query, but not for their union.
            var limit = new AnalysisOptions(WorkLimit: checked((int)sum.Work - 1));
            foreach (var args in offsets.Cases)
                Require(add.InferPrecondition(HeapProperty.NoException,
                    new HeapAlternatives(state, [args]), variable, options: limit).Complete, "single query budget");
            Unknown(add.InferPrecondition(HeapProperty.NoException, offsets, variable, options: limit));
            Unknown(step.SubstitutionCondition(early, nullable, variable, options: new(TimeLimit: TimeSpan.Zero)));
            Unknown(step.InferPrecondition(HeapProperty.NoException, new HeapAlternatives(state, []), variable));
            // Empty All and universal Any after two cases still cannot justify
            // returning success before validating the final dangling reference.
            var invalid = new HeapAlternatives(state, [[Null, Ref(1)], [Ref(2), Ref(1)], [Ref(9), Ref(1)]]);
            Unknown(step.InferPrecondition(HeapProperty.NoException, invalid, variable));
            Unknown(step.SubstitutionCondition(early, invalid, variable));
            Throws<OperationCanceledException>(() => step.InferPrecondition(HeapProperty.NoException,
                swap, variable, token: new(true)));
        }

        // A small session can translate the body but cannot run fifty calls.
        // The witness must inherit the larger budget that established it.
        var repeat = new AnalysisSession(compilation, options: new(WorkLimit: 256)).AnalyzeHeap("Cases.Repeat");
        var recursive = new HeapAlternatives(state, [[Ref(1), Int(50)]]);
        Require(repeat.Complete &&
            repeat.Evaluate(state.Field(1, "Value", Int(max)), Ref(1), Int(50)).Outcome == HeapOutcome.Unknown,
            "Expected the session budget to stop replay");
        var query = repeat.InferPrecondition(HeapProperty.NoException, recursive, variable, options: AnalysisOptions.Offline);
        Require(query.Complete && query.Counterexample is { Value: max } example &&
            example.Replay(repeat).Exception == nameof(OverflowException) &&
            example.Replay(repeat, options: new(WorkLimit: 0)).Outcome == HeapOutcome.Unknown,
            $"Witness replay must respect the query and explicit replay budgets: {query.Reason}");
        if (!export) Console.WriteLine("Passed correlated heap alternatives, witnesses and shared query budgets.");
    }

    private static void Unknown(HeapQuantifiedCondition q)
    {
        Require(!q.Complete && q.Verdict == Verdict.Unknown && !string.IsNullOrWhiteSpace(q.Reason) &&
            q.Witness == null && q.Counterexample == null, "unexpected quantified result");
        Throws<InvalidOperationException>(() => _ = q.All);
        Throws<InvalidOperationException>(() => _ = q.Any);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }
}
