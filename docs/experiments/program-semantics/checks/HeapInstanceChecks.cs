using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapInstanceChecks
{
    private const string Library = """
        public class Cell
        {
            public int N;
            public static Cell New() => new Cell();
            public Cell Self() => this;
            public int Touch(int n) { this.N = n; return N; }
            public static int Touch(Cell ignored, int n) => n + 3;
            public int Copy(Cell other, int n) { Touch(n); return other.N; }
            public int Pair(int left, int right) => Touch(left - right);
            public int Tail(Cell other, int n)
            {
                if (n == 0) return 7;
                return other.Tail(this, n - 1);
            }
            public virtual int Open() => 9;
        }
        public abstract class Base { public int Read() => 1; }
        public class @int { public int Ping() => 2; }
        public class @void { public int Ping() => 3; }
        public class Derived : Cell { public int Read() => 23; }
        public class Property { public int Value => 23; public int Read() => Value; }
        """;

    private const string Client = """
        class Holder { public Cell Target; }
        static class Use
        {
            static int Put(Cell a, int n) => a.Touch(n);
            static Cell Echo(Cell a) => a.Self();
            static int Fresh(int n) => Cell.New().Touch(n);
            static Cell Escape() => Cell.New().Self();
            static int Copy(Cell a, Cell b, int n) => a.Copy(b, n);
            static int Replace(Holder h, Cell other) { h.Target = other; return 11; }
            static int Order(Holder h, Cell other, int n) =>
                h.Target.Pair(right: Replace(h, other), left: checked(n + 1));
            static int Virtual(Cell a) => a.Open();
        }
        """;

    private const string Touch = "Cell.Touch(this Cell,int)";
    private const string StaticTouch = "Cell.Touch(Cell,int)";
    private static readonly HeapState Input = new HeapState().Object(1, "Cell").Object(2, "Cell")
        .Field(1, "N", Int(1)).Field(2, "N", Int(2)).Object(3, "Holder").Field(3, "Target", Ref(1));

    internal static void Run()
    {
        var source = Compile(Library + Client);
        var local = new AnalysisSession(source);
        Entries(local);
        Calls(local, HeapModel.CSharp);
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var binary = new AnalysisSession(implementation: Emit(source, level));
            Entries(binary);
            Calls(binary, HeapModel.ImplementationIL);
            var image = Emit(Compile(Library), level);
            var client = Compile(Client, MetadataReference.CreateFromImage(image));
            var mixed = new AnalysisSession(client, image);
            Calls(mixed, HeapModel.Mixed);
            Replacement(mixed, client, level);
        }
        Console.WriteLine("Passed heap instance entries, call order, receiver aliases and implementation changes.");
    }

    private static void Entries(AnalysisSession session)
    {
        var instance = session.AnalyzeHeap(Touch);
        var plain = session.AnalyzeHeap(StaticTouch);
        Require(instance is { Complete: true, IsInstance: true, Method: Touch } &&
            plain is { Complete: true, IsInstance: false, Method: StaticTouch } &&
            instance.Parameters.SequenceEqual(["Cell", "int"]) && instance.Parameters.SequenceEqual(plain.Parameters) &&
            plain.Evaluate(Input, Null, Int(4)).ReturnValue == Int(7), instance.Reason ?? plain.Reason ?? "receiver slot");
        if (instance.Model == HeapModel.ImplementationIL)
            Require(instance.DefinitionToken.HasValue && plain.DefinitionToken.HasValue &&
                instance.DefinitionToken != plain.DefinitionToken &&
                session.BindHeapMethod(Touch).DefinitionToken == instance.DefinitionToken &&
                session.BindHeapMethod(StaticTouch).DefinitionToken == plain.DefinitionToken, "instance MethodDef");
        // Compare invocation behavior over common slots. This does not
        // assert that the static and instance MethodDefs are interchangeable.
        var live = new HeapDomain(Input, [Ref(1), Int(0)], Argument(1));
        var nil = live with { Arguments = [Null, Int(0)] };
        var wrapper = session.AnalyzeHeap("Use.Put");
        var view = Observe.Return | Observe.Exception | Observe.ExternalState | Observe.Accesses;
        Require(instance.SubstitutionCondition(wrapper, live, view) is
            { Verdict: Verdict.Proved, Count: 4294967296UL } &&
            instance.SubstitutionCondition(wrapper, nil, view) is { Verdict: Verdict.Proved, Count: 4294967296UL },
            "instance and invocation wrapper");
        var difference = instance.SubstitutionCondition(plain, nil, Observe.Exception);
        Require(difference is { Verdict: Verdict.Refuted, Count: 0, Counterexample: int n } &&
            nil.Replay(instance, n).Exception == nameof(NullReferenceException) &&
            nil.Replay(plain, n).Outcome == HeapOutcome.Returned, "null receiver is an argument only in the static method");
        var tail = session.AnalyzeHeap("Cell.Tail(this Cell,Cell,int)");
        Require(tail.Evaluate(Input, Ref(1), Null, Int(1)).Exception == nameof(NullReferenceException) &&
            tail.Evaluate(Input, Ref(1), Ref(2), Int(3)).ReturnValue == Int(7), "tail edge must check receiver");
        Require(!session.BindHeapMethod("int.Ping(this int)").Complete &&
            !session.BindHeapMethod("void.Ping(this void)").Complete, "reserved receiver");
        var self = session.AnalyzeHeap("Cell.Self(this Cell)");
        var ok = self.Evaluate(Input, Ref(1));
        var fault = self.Evaluate(Input, Null);
        Require(ok.ReturnValue == Ref(1) && ok.ReturnDependencies.SequenceEqual([Argument(0)]) &&
            fault is { Exception: nameof(NullReferenceException), FaultSite.Length: > 0, Effects.IsEmpty: true } &&
            fault.ControlDependencies.SequenceEqual([Argument(0)]) &&
            self.Evaluate(Input, Ref(3)).Outcome == HeapOutcome.Unknown, "this without a field access");
        foreach (var key in new[] { "Cell.Touch", "Cell.Touch(int)", "Cell.Touch(this Holder,int)",
            "Cell.Self", "Cell.Self()", "Cell.Open(this Cell)" })
            Unknown(session.AnalyzeHeap(key));
        var declaration = session.AnalyzeHeap("Base.Read(this Base)");
        Require(declaration.Complete && declaration.Evaluate(new HeapState().Object(1, "Base"), Ref(1)).Outcome ==
            HeapOutcome.Unknown, "a constant body does not make its abstract receiver valid");
        foreach (string type in new[] { "Derived", "Property" })
            Require(session.AnalyzeHeap($"{type}.Read(this {type})")
                .Evaluate(new HeapState().Object(1, type), Ref(1)).ReturnValue == Int(23), type + " read");
    }

    private static void Calls(AnalysisSession session, HeapModel model)
    {
        HeapSummary Get(string name)
        {
            var s = session.AnalyzeHeap("Use." + name);
            Require(s.Complete && s.Model == model && !s.IsInstance, $"{model} {name} {s.Reason}");
            return s;
        }
        // A nonvirtual call through a possibly null argument still requires
        // callvirt semantics, even when the callee only returns its receiver.
        var missing = Get("Echo").Evaluate(Input, Null);
        Require(missing is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true } &&
            missing.ControlDependencies.SequenceEqual([Argument(0)]), model + " null invocation");
        var put = Get("Put");
        var external = put.AnalyzeEffects();
        Require(external is { Complete: true, NoExternalRead: Verdict.Unknown, NoExternalWrite: Verdict.Unknown,
            NoEscape: Verdict.Proved } && external.PossibleExternalWrites.Single().Method == Touch &&
            external.PossibleExternalReads.Single().Method == Touch, model + " caller receiver");
        var fresh = Get("Fresh");
        var f = fresh.Evaluate(Input, Int(42));
        Require(fresh.AnalyzeEffects() is { NoExternalRead: Verdict.Proved, NoExternalWrite: Verdict.Proved,
            NoEscape: Verdict.Proved } && f.ReturnValue == Int(42) && f.Escaped.IsEmpty &&
            f.Effects is [{ External: false, Write: true }, { External: false, Write: false }], model + " fresh receiver");
        var escape = Get("Escape");
        var e = escape.Evaluate(Input);
        Require(escape.AnalyzeEffects() is { Complete: true, NoEscape: Verdict.Unknown } && e.Allocated is [var id] &&
            e.Escaped.SequenceEqual([id]) && e.ReturnValue == Ref(id), model + " publish this");

        var copy = Get("Copy");
        foreach (int other in new[] { 1, 2 })
        {
            var r = copy.Evaluate(Input, Ref(1), Ref(other), Int(17));
            Require(r.ReturnValue == Int(other == 1 ? 17 : 2) && r.ReturnDependencies.SequenceEqual(
                [other == 1 ? Argument(2) : Field(2, "N")]) &&
                r.Effects.Select(a => (a.Location, a.Write)).SequenceEqual([
                    (Field(1, "N"), true), (Field(1, "N"), false), (Field(other, "N"), false)]),
                model + " receiver alias " + other);
        }
        var late = copy.Evaluate(Input, Ref(1), Null, Int(17));
        Require(late.Exception == nameof(NullReferenceException) && late.After.Int32Field(1, "N") == 17 &&
            late.Effects.Length == 2 && late.ControlDependencies.ToHashSet().SetEquals([Argument(0), Argument(1)]),
            model + " fault inside instance body");
        Order(Get("Order"));
        Unknown(session.AnalyzeHeap("Use.Virtual"));
    }

    private static void Order(HeapSummary order)
    {
        // The first argument in source order replaces the receiver's storage.
        // Overflow in the second must preempt even a pending null receiver.
        var target = Field(3, "Target");
        foreach (var old in new[] { Ref(1), Null })
        foreach (int n in new[] { 30, int.MaxValue })
        {
            var r = order.Evaluate(Input.Field(3, "Target", old), Ref(3), Ref(2), Int(n));
            bool overflow = n == int.MaxValue, success = !overflow && old != Null;
            var expected = new HashSet<HeapLocation> { Argument(0), Argument(2) };
            if (!overflow) expected.Add(target);
            string label = $"{order.Model} receiver {old} argument {n}";
            Require(r.Complete && expected.SetEquals(r.ControlDependencies) &&
                r.Effects.Take(2).Select(a => (a.Location, a.Write, a.Value, a.DataDependencies.Single())).SequenceEqual([
                    (target, false, old, target), (target, true, Ref(2), Argument(1))]) &&
                r.After.Field(3, "Target") == Ref(2) && r.After.Int32Field(2, "N") == 2 &&
                r.After.Int32Field(1, "N") == (success ? 20 : 1), label);
            if (success)
                Require(r.ReturnValue == Int(20) && r.ReturnDependencies.SequenceEqual([Argument(2)]) &&
                    r.Effects.Length == 4, label);
            else
                Require(r.Exception == (overflow ? nameof(OverflowException) : nameof(NullReferenceException)) &&
                    r.FaultSite?.Length > 0 && r.Effects.Length == 2, label);
        }
    }

    private static void Replacement(AnalysisSession session, CSharpCompilation client, OptimizationLevel level)
    {
        const string body = "public int Touch(int n) { this.N = n; return N; }";
        AnalysisSession Edit(string replacement) => session.Update(client, Emit(Compile(Library.Replace(body, replacement)), level));
        var before = session.AnalyzeHeap("Use.Put");
        var after = Edit(body.Replace("= n;", "= n + 1;")).AnalyzeHeap("Use.Put");
        Require(after.Evaluate(Input, Ref(1), Int(41)).ReturnValue == Int(42) &&
            before.Evaluate(Input, Ref(1), Int(41)).ReturnValue == Int(41) &&
            after.Dependencies.Single(d => d.Method == Touch).Version !=
            before.Dependencies.Single(d => d.Method == Touch).Version, "stale receiver method");
        // The static overload has identical value slots. It cannot replace the instance method.
        foreach (string changed in new[] { body.Replace("int n)", "int n, int tag = 0)"),
            body.Replace("public", "private"), body.Replace("public", "public virtual") })
            Unknown(Edit(changed).AnalyzeHeap("Use.Put"));
    }

    private static CSharpCompilation Compile(string text, params MetadataReference[] extra) =>
        CSharpCompilation.Create(extra.Length == 0 ? "Library" : "Client", [CSharpSyntaxTree.ParseText(text)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. extra],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));

    private static byte[] Emit(CSharpCompilation source, OptimizationLevel level)
    {
        using var stream = new MemoryStream();
        var result = source.WithOptions(source.Options.WithOptimizationLevel(level)).Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static void Unknown(HeapSummary summary) => Require(summary is { Complete: false, Reason.Length: > 0 } &&
        summary.AnalyzeEffects().NoExternalWrite == Verdict.Unknown, "unexpected support " + summary.Method);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
