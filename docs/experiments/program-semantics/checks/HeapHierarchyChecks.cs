using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapHierarchyChecks
{
    private const string Library = """
        namespace Model;

        public abstract class Root
        {
            public int Value;
            public int Read => Value;
            public void Put(int n) { Value = n; }
            public virtual int Open => 1;
        }

        public class Middle : Root
        {
            public new int Value;
            public new int Read => Value;
        }

        public class Leaf : Middle
        {
            public new int Value;
            public int Sum => base.Read + Value;
            public int Save(Root other, int n)
            {
                Put(n);
                return other.Read;
            }
            public int Change
            {
                get
                {
                    Value = 17;
                    base.Value = checked(base.Value + 1);
                    return base.Value;
                }
            }
            public Root Alias() => this;
            public int Via() => Alias().Read;
            public override int Open => Change;
            public int Dispatch(Root other) => other.Open;
            public static Leaf New() => new Leaf();
        }

        public class Initial { static Initial() { } }
        public class Branch : Initial { }
        public class Last : Branch { public int Read() => 8; }
        public class Generic<T> { }
        public class Closed : Generic<int> { public int Read() => 5; }
        """;

    private const string Save = "Model.Leaf.Save(this Model.Leaf,Model.Root,int)";
    private const string Sum = "Model.Leaf.get_Sum(this Model.Leaf)";
    private const string Change = "Model.Leaf.get_Change(this Model.Leaf)";
    private const string RootSlot = "Model.Root.Value";
    private const string MiddleSlot = "Model.Middle.Value";
    private static readonly HeapState Input = new HeapState()
        .Object(1, "Model.Leaf").Field(1, RootSlot, Int(10)).Field(1, MiddleSlot, Int(5)).Field(1, "Value", Int(3))
        .Object(2, "Model.Leaf").Field(2, RootSlot, Int(20));

    internal static void Run()
    {
        var source = Compile(Library);
        var first = new AnalysisSession(source);
        Check(first, HeapModel.CSharp);
        Rebind(first);
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            using var pe = new MemoryStream();
            var emit = source.WithOptions(source.Options.WithOptimizationLevel(level)).Emit(pe);
            Require(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
            Check(new(implementation: pe.ToArray()), HeapModel.ImplementationIL);
        }
        Console.WriteLine("Passed hierarchy, getter effects, hidden field identity and hierarchy edits.");
    }

    private static void Check(AnalysisSession session, HeapModel model)
    {
        HeapSummary Get(string key)
        {
            var s = session.AnalyzeHeap(key);
            Require(s.Complete && s.Model == model && s.IsInstance, $"{model} {key} {s.Reason}");
            return s;
        }

        // Three declarations have the same spelling. base.Read is statically bound to Middle.
        var sum = Get(Sum);
        var total = sum.Evaluate(Input, Ref(1));
        Require(total.ReturnValue == Int(8) && total.Effects.Select(a => a.Location)
            .SequenceEqual([Field(1, MiddleSlot), Field(1, "Value")]), model + " inherited getter");
        if (model == HeapModel.ImplementationIL)
            Require(sum.DefinitionToken.HasValue && sum.DefinitionToken == session.BindHeapMethod(Sum).DefinitionToken,
                "getter MethodDef");
        Require(sum.Evaluate(new HeapState().Object(1, "Model.Leaf").Field(1, "Value", Int(3)), Ref(1))
            .Outcome == HeapOutcome.Unknown, "never fall back to the hidden field");
        Require(Get("Model.Leaf.Via(this Model.Leaf)").Evaluate(Input, Ref(1)).ReturnValue == Int(10),
            "upcast preserves identity and binds Root.Read");

        var save = Get(Save);
        foreach (int id in new[] { 1, 2 })
        {
            var r = save.Evaluate(Input, Ref(1), Ref(id), Int(41));
            Require(r.ReturnValue == Int(id == 1 ? 41 : 20) &&
                r.ReturnDependencies.SequenceEqual([id == 1 ? Argument(2) : Field(2, RootSlot)]) &&
                r.Effects.Select(a => (a.Location, a.Write)).SequenceEqual([
                    (Field(1, RootSlot), true), (Field(id, RootSlot), false)]) &&
                r.After.Int32Field(1, RootSlot) == 41 && r.After.Int32Field(1, MiddleSlot) == 5 &&
                r.After.Int32Field(1, "Value") == 3, model + " base receiver alias " + id);
        }
        var missing = save.Evaluate(Input, Ref(1), Null, Int(42));
        Require(missing.Exception == nameof(NullReferenceException) && missing.Effects.Length == 1 &&
            missing.After.Int32Field(1, RootSlot) == 42, "null getter after prior write");
        Require(save.Evaluate(Input.Object(3, "Model.Root").Field(3, "Value", Int(0)), Ref(1), Ref(3), Int(1))
            .Outcome == HeapOutcome.Unknown, "abstract object cannot supply a concrete argument");

        var change = Get(Change);
        var effects = change.AnalyzeEffects();
        Require(effects is { Complete: true, NoExternalWrite: Verdict.Unknown, NoEscape: Verdict.Proved } &&
            effects.PossibleExternalWrites.Any(a => a.Method == Change), "getter may write");
        Require(change.Evaluate(Input, Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true },
            "getter entry must check null");
        var domain = new HeapDomain(Input, [Ref(1)], Field(1, MiddleSlot));
        Require(change.InferPrecondition(HeapProperty.NoException, domain) is
            { Verdict: Verdict.Refuted, Count: 4294967295UL, Counterexample: int.MaxValue }, "inherited overflow condition");
        var overflow = domain.Replay(change, int.MaxValue);
        Require(overflow.Exception == nameof(OverflowException) && overflow.After.Int32Field(1, "Value") == 17 &&
            overflow.After.Int32Field(1, MiddleSlot) == int.MaxValue && overflow.Effects.Length == 2,
            "getter preserves earlier write on overflow");
        Require(change.AnalyzeEffects(new(WorkLimit: 0)) is { Complete: false, NoExternalWrite: Verdict.Unknown } &&
            change.Evaluate(Input, [Ref(1)], new(WorkLimit: 0)).Outcome == HeapOutcome.Unknown, "budget");

        // A translated declaration cannot use an abstract object, nor does
        // it acquire Leaf's class evidence from the callers above.
        var invalid = new HeapState().Object(1, "Model.Root").Field(1, "Value", Int(9));
        var read = Get("Model.Root.get_Read(this Model.Root)");
        var put = Get("Model.Root.Put(this Model.Root,int)");
        Require(read.Evaluate(invalid, Ref(1)).Outcome == HeapOutcome.Unknown &&
            put.Evaluate(invalid, Ref(1), Int(1)).Outcome == HeapOutcome.Unknown &&
            read.Evaluate(Input, Ref(1)).Outcome == HeapOutcome.Unknown, "invalid direct receiver");
        foreach (var key in new[] { "Model.Leaf.Dispatch(this Model.Leaf,Model.Root)", "Model.Leaf.New", "Model.Last.Read(this Model.Last)",
            "Model.Closed.Read(this Model.Closed)" })
            Unknown(session.AnalyzeHeap(key));
    }

    private static void Rebind(AnalysisSession first)
    {
        var old = first.AnalyzeHeap(Sum);
        var edit = Compile(Library.Replace("new int Read => Value;", "new int Read => Value + 2;"));
        var changed = first.Update(edit).AnalyzeHeap(Sum);
        Require(changed.Evaluate(Input, Ref(1)).ReturnValue == Int(10) &&
            new AnalysisSession(edit).AnalyzeHeap(Sum).Evaluate(Input, Ref(1)).ReturnValue == Int(10) &&
            old.Evaluate(Input, Ref(1)).ReturnValue == Int(8), "getter edit invalidates caller");

        // Same signatures, instructions and source positions. A previously valid
        // concrete Root argument no longer exists after marking the class abstract.
        var concrete = new AnalysisSession(Compile(Library.Replace("abstract class Root", "         class Root")));
        var prior = concrete.AnalyzeHeap(Save);
        var root = Input.Object(3, "Model.Root").Field(3, "Value", Int(8));
        var again = concrete.Update(Compile(Library)).AnalyzeHeap(Save);
        Require(prior.Evaluate(root, Ref(1), Ref(3), Int(1)).ReturnValue == Int(8) &&
            again.Complete && again.Evaluate(root, Ref(1), Ref(3), Int(1)).Outcome == HeapOutcome.Unknown,
            "abstract type change must invalidate an unchanged caller");

        // The instructions in Leaf.Sum do not change. Only a transitive ancestor now has a .cctor.
        var init = Compile(Library.Replace("public virtual int Open", "static Root() { } public virtual int Open"));
        Unknown(first.Update(init).AnalyzeHeap(Sum));
        Unknown(new AnalysisSession(init).AnalyzeHeap(Sum));
    }

    private static CSharpCompilation Compile(string text) =>
        CSharpCompilation.Create("Family", [CSharpSyntaxTree.ParseText(text)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));

    private static void Unknown(HeapSummary s) => Require(s is { Complete: false, Reason.Length: > 0 } &&
        s.AnalyzeEffects().NoExternalWrite == Verdict.Unknown, "unjustified support " + s.Method);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
