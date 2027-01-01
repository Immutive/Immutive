using System.Text.Json;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapProperty;
using static Immutive.SemanticsAnalysis.HeapValue;

// #626, issuecomment-8273278984. Filter membership comes from signed
// bounds and the masked C# shift count, independently of the decision graphs.
internal static class HeapFilterChecks
{
    private const int Max = int.MaxValue;
    private const ulong Half = 1UL << 31;
    private const ulong Selected = 1UL << 26;
    private static readonly int[] Samples = [int.MinValue, int.MinValue + 31, -33, -1, 0, 1, 30, 31, 32,
        41, 63, 64, 0x4000001f, Max - 32, Max - 1, Max];

    private const string Source = """
        sealed class Box { public int Value; }
        static class Cases
        {
            static bool Check(int x) => checked(x + 1) > 0;
            static bool Guard(int x) => x == int.MaxValue || checked(x + 1) > 0;
            static bool Low(int x) => x > 0 && (1 << x) < 0;
            static bool Unsigned(uint x) => x > 0;
            static bool Clock(int x) => x == System.Environment.TickCount;
            static int Step(Box a, Box b) { a.Value = checked(a.Value + 1); return b.Value; }
            static int Old(Box a, Box b) { int old = b.Value; Step(a, b); return old; }
        }
        static class Ready
        {
            static int field;
            static Ready() { field = 1; }
            static bool Rule(int x) => x < int.MaxValue;
        }
        """;

    internal static void Run(bool export = false)
    {
        var code = CSharpCompilation.Create("Filters", [CSharpSyntaxTree.ParseText(Source, path: "Filters.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var image = new MemoryStream();
        var result = code.Emit(image);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        Check(new AnalysisSession(code), "source-", export);
        Check(new AnalysisSession(implementation: image.ToArray()), "il-", export);
        if (!export) Console.WriteLine("Passed predicate-restricted heap queries, empty domains and witness replay.");
    }

    private static void Check(AnalysisSession session, string route, bool export)
    {
        var state = new HeapState().Object(1, "Box").Object(2, "Box")
            .Field(1, "Value", Int(0)).Field(2, "Value", Int(41));
        var variable = HeapLocation.Field(1, "Value");
        var domain = new HeapDomain(state, [Ref(1), Ref(1)], variable);
        var mixed = new HeapAlternatives(state, [[Ref(1), Ref(1)], [Ref(2), Ref(1)]]);
        var aliases = new HeapAlternatives(state, [[Ref(1), Ref(1)], [Ref(2), Ref(2)]]);
        var step = session.AnalyzeHeap("Cases.Step");
        var old = session.AnalyzeHeap("Cases.Old");
        var check = session.AnalyzePredicate("Cases.Check");
        var guard = session.AnalyzePredicate("Cases.Guard");
        var low = session.AnalyzePredicate("Cases.Low");
        Require(check.Complete && guard.Complete && low.Complete,
            $"{route} predicates: {check.Reason ?? guard.Reason ?? low.Reason}");
        var bits = low.Condition(PredicateOutcome.True);
        Require(bits.Nodes[bits.Root - 2].Bit == 0 && bits.Nodes.Any(n => n.Bit == 31),
            route + " expected low-bit-first predicate containing the sign bit");

        var yes = new HeapInputFilter(check);
        var no = new HeapInputFilter(check, PredicateOutcome.False);
        var overflow = new HeapInputFilter(check, PredicateOutcome.Overflow);
        var empty = new HeapInputFilter(guard, PredicateOutcome.Overflow);
        var selected = new HeapInputFilter(low);
        static bool Low(int x) => x > 0 && x % 32 == 31;
        static bool Safe(int x) => x != Max;
        static bool Fails(int x) => x == Max;

        void Single(string name, HeapCondition q, HeapInputFilter filter, ulong allowed, ulong count,
            Func<int, bool> admits, Func<int, bool> holds)
        {
            string key = route + name;
            Require(q.Complete && q.DomainCount == allowed && q.Count == count && q.Filter == filter &&
                q.IsVacuous == (allowed == 0) && q.Verdict == (count == allowed ? Verdict.Proved : Verdict.Refuted) &&
                q.Counterexample.HasValue == (count != allowed), $"{key}: {q.Reason}");
            foreach (int x in Samples)
                Require(q.Accepts(x) == (admits(x) && holds(x)), $"{key} input {x}");
            if (q.Counterexample is int v)
            {
                var left = domain.Replay(step, v);
                var right = q.Other == null ? null : domain.Replay(old, v);
                Require(admits(v) && !holds(v) && !Replay(left, right, q.Property), $"{key} excluded witness {v}");
            }
            if (export) Console.WriteLine(JsonSerializer.Serialize(new
            {
                key, q.DomainCount, q.IsVacuous, Verdict = q.Verdict.ToString(), q.Root, q.Nodes, q.Count, q.Counterexample
            }));
        }

        HeapCondition SafeWhen(HeapInputFilter filter) => step.InferPrecondition(NoException, domain, filter: filter);
        Single("check-true", SafeWhen(yes), yes, Half - 1, Half - 1, x => x >= 0 && x < Max, Safe);
        Single("check-false", SafeWhen(no), no, Half, Half, x => x < 0, Safe);
        Single("check-overflow", SafeWhen(overflow), overflow, 1, 0, Fails, Safe);
        Single("guard-empty", SafeWhen(empty), empty, 0, 0, _ => false, Safe);
        var safe = SafeWhen(selected);
        Single("low-safe", safe, selected, Selected, Selected - 1, Low, Safe);
        Single("low-write", step.InferPrecondition(NoExternalWrite, domain, filter: selected),
            selected, Selected, 1, Low, Fails);
        Single("low-return", step.SubstitutionCondition(old, domain, Observe.Return, filter: selected),
            selected, Selected, 1, Low, Fails);

        void Quantified(string name, HeapQuantifiedCondition q, HeapInputFilter filter,
            ulong allowed, ulong all, ulong any, Func<int, int, bool> holds)
        {
            string key = route + name;
            Require(q.Complete && q.DomainCount == allowed && q.Filter == filter && q.IsVacuous == (allowed == 0) &&
                q.All.Count == all && q.Any.Count == any && q.Verdict == (all == allowed ? Verdict.Proved : Verdict.Refuted),
                $"{key}: {q.Reason}");
            bool Admits(int x) => allowed != 0 && Low(x);
            foreach (int x in Samples)
                Require(q.All.Accepts(x) == (Admits(x) && holds(0, x) && holds(1, x)) &&
                    q.Any.Accepts(x) == (Admits(x) && (holds(0, x) || holds(1, x))), $"{key} input {x}");

            object? Example(HeapWitness? w, bool positive, bool needed)
            {
                Require((w != null) == needed, key + " witness existence");
                if (w == null) return null;
                var left = w.Replay(step);
                var right = q.Other == null ? null : w.Replay(old);
                Require(Admits(w.Value) && holds(w.CaseIndex, w.Value) == positive &&
                    left.Arguments.SequenceEqual(q.Inputs.Cases[w.CaseIndex]) &&
                    left.Before.Field(1, "Value") == Int(w.Value) && Replay(left, right, q.Property) == positive,
                    key + " witness replay");
                return new { w.CaseIndex, w.Value };
            }
            var witness = Example(q.Witness, true, any != 0);
            var counterexample = Example(q.Counterexample, false, all != allowed);
            if (export) Console.WriteLine(JsonSerializer.Serialize(new
            {
                key, q.DomainCount, q.IsVacuous, Verdict = q.Verdict.ToString(),
                All = new { q.All.Root, q.All.Nodes, q.All.Count },
                Any = new { q.Any.Root, q.Any.Nodes, q.Any.Count }, witness, counterexample
            }));
        }

        // Tuple 0 aliases the variable. Tuple 1 increments the fixed 41.
        // Its return agrees with Old only in the distinct-reference case.
        var pair = step.InferPrecondition(NoException, mixed, variable, filter: selected);
        Quantified("q-safe", pair, selected, Selected, Selected - 1, Selected, (i, x) => i == 1 || Safe(x));
        Quantified("q-return", step.SubstitutionCondition(old, mixed, variable, Observe.Return, filter: selected),
            selected, Selected, 1, Selected, (i, x) => i == 1 || Fails(x));
        Quantified("q-same", step.SubstitutionCondition(old, aliases, variable, Observe.Return, filter: selected),
            selected, Selected, 0, 1, (i, x) => i == 0 && Fails(x));
        Quantified("q-empty", step.InferPrecondition(NoException, mixed, variable, filter: empty),
            empty, 0, 0, 0, (i, x) => i == 1 || Safe(x));

        // One admitted value. The tuple with a=1 overflows, the other does not.
        var one = step.InferPrecondition(NoException, mixed, variable, filter: overflow);
        Require(one.DomainCount == 1 && one.IsVacuous == false && one.Verdict == Verdict.Refuted &&
            one.All.Count == 0 && one.Any.Count == 1 && one.Any.Accepts(Max) &&
            one.Witness is { CaseIndex: 1, Value: Max } w && w.Replay(step).Exception == null &&
            one.Counterexample is { CaseIndex: 0, Value: Max } c && c.Replay(step).Exception == nameof(OverflowException),
            route + " singleton separates All and Any");
        var unfiltered = step.InferPrecondition(NoException, domain);
        Require(unfiltered.Filter == null && unfiltered.DomainCount == 2 * Half && unfiltered.IsVacuous == false &&
            unfiltered.Count == 2 * Half - 1 && unfiltered.Counterexample == Max, route + " unfiltered result");

        foreach (string name in new[] { "Unsigned", "Clock" })
        {
            var predicate = session.AnalyzePredicate("Cases." + name);
            Require(predicate.Complete == (name == "Unsigned"), route + " predicate control " + name);
            var unsupported = new HeapInputFilter(predicate);
            Unknown(SafeWhen(unsupported));
            Unknown(step.SubstitutionCondition(old, mixed, variable, Observe.Return, filter: unsupported));
        }
        // An empty selection does not excuse an unsupported argument tuple.
        var invalid = new HeapAlternatives(state, [mixed.Cases[0], [Ref(9), Ref(1)]]);
        Unknown(step.InferPrecondition(NoException, invalid, variable, filter: empty));
        Unknown(step.InferPrecondition(NoException, domain, options: new(WorkLimit: checked((int)safe.Work - 1)),
            filter: selected));
        Unknown(step.InferPrecondition(NoException, mixed, variable, options: new(WorkLimit: checked((int)pair.Work - 1)),
            filter: selected));
        Unknown(step.SubstitutionCondition(old, domain, options: new(TimeLimit: TimeSpan.Zero), filter: empty));
        Throws<OperationCanceledException>(() => step.InferPrecondition(NoException, domain,
            token: new(true), filter: selected));
        Throws<OperationCanceledException>(() => step.SubstitutionCondition(old, mixed, variable,
            token: new(true), filter: selected));

        if (route == "il-")
        {
            var ready = session.AnalyzePredicateAfterInitialization("Ready.Rule(int)");
            var conditional = SafeWhen(new HeapInputFilter(ready));
            Require(ready.RequiredInitialization != null && conditional.Verdict == Verdict.Proved &&
                conditional.DomainCount == 2 * Half - 1 && conditional.Filter?.Predicate == ready &&
                conditional.Filter.Outcome == PredicateOutcome.True, "lost predicate initialization premise");
            Unknown(SafeWhen(new HeapInputFilter(session.AnalyzePredicate("Ready.Rule(int)"))));
        }
    }

    private static bool Replay(HeapResult left, HeapResult? right, HeapProperty? property)
    {
        Require(left.Complete && right?.Complete != false, "incomplete replay");
        return property switch
        {
            NoException => left.Exception == null,
            NoExternalWrite => !left.Effects.Any(e => e.Write && e.External),
            null => left.ReturnValue == right!.ReturnValue,
            _ => throw new InvalidOperationException("Unexpected property")
        };
    }

    private static void Unknown(HeapCondition q)
    {
        Require(q.Verdict == Verdict.Unknown && !string.IsNullOrWhiteSpace(q.Reason) && q.DomainCount == null &&
            q.IsVacuous == null && q.Root == null && q.Nodes.IsEmpty && q.Count == null && q.Counterexample == null,
            "partial filter result");
        Throws<InvalidOperationException>(() => q.Accepts(0));
    }

    private static void Unknown(HeapQuantifiedCondition q)
    {
        Require(q.Verdict == Verdict.Unknown && !string.IsNullOrWhiteSpace(q.Reason) && q.DomainCount == null &&
            q.IsVacuous == null && q.Witness == null && q.Counterexample == null, "partial tuple result");
        Throws<InvalidOperationException>(() => _ = q.All);
        Throws<InvalidOperationException>(() => _ = q.Any);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
