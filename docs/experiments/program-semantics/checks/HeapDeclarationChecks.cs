using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapDeclarationChecks
{
    private const string Code = """
        abstract class Closed
        {
            private Closed() { }
            public int X;
            public int Read() => X;
            public abstract int Missing();
        }
        abstract class Root
        {
            public int X;
            public int Value => X;
            public int Via(Left known) => Value;
            public virtual int Dispatch() => X;
        }
        class Left : Root { public new int X; public new int Value => X; }
        sealed class Right : Root { }
        sealed class Grand : Left { }
        abstract class Cold { static Cold() { } public int X; public int Read() => X; }
        sealed class Warm : Cold { }
        """;

    private const string Getter = "Root.get_Value(this Root)", Cold = "Cold.Read(this Cold)";
    private static readonly HeapState Input = new HeapState()
        .Object(1, "Root").Field(1, "X", Int(1))
        .Object(2, "Left").Field(2, "Root.X", Int(2)).Field(2, "X", Int(42))
        .Object(3, "Right").Field(3, "Root.X", Int(3))
        .Object(4, "Grand").Field(4, "Root.X", Int(4)).Field(4, "Left.X", Int(44))
        .Object(5, "Closed").Field(5, "X", Int(5))
        .Object(6, "Warm").Field(6, "Cold.X", Int(6));

    internal static void Run()
    {
        var source = CSharpCompilation.Create("Declarations", [CSharpSyntaxTree.ParseText(Code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));
        Check(new AnalysisSession(source));
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            using var stream = new MemoryStream();
            var result = source.WithOptions(source.Options.WithOptimizationLevel(level)).Emit(stream);
            Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            Check(new AnalysisSession(implementation: stream.ToArray()));
        }
        Console.WriteLine("Passed abstract declarations, read paths, concrete evidence and exact receiver checks.");
    }

    private static void Check(AnalysisSession session)
    {
        // There is no constructible subtype of Closed in this program.
        var closed = session.AnalyzeHeap("Closed.Read(this Closed)");
        var paths = closed.AnalyzeReadPaths();
        Require(closed is { Complete: true, IsInstance: true, RuntimeReceiverType: null } &&
            closed.AnalyzeEffects() is { Complete: true, NoExternalRead: Verdict.Unknown, NoExternalWrite: Verdict.Proved } &&
            paths.Complete && paths.ReturnPath is { Argument: 0, Fields: [{ DeclaringType: "Closed", Name: "X" }] } &&
            paths.Reads.Length == 1 && paths.Conditions is [{ ReadsBefore: 0, TargetType: null }] &&
            closed.Evaluate(Input, Ref(5)).Outcome == HeapOutcome.Unknown &&
            closed.Evaluate(Input, Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true },
            closed.Reason ?? paths.Reason ?? "declaration does not imply an instance");

        // Only Via's signature contributes Left. The inherited call must read Root.X.
        var via = session.AnalyzeHeap("Root.Via(this Root,Left)");
        Require(via.Evaluate(Input, Ref(2), Null).ReturnValue == Int(2) &&
            via.Evaluate(Input, Ref(4), Null).Outcome == HeapOutcome.Unknown, via.Reason ?? "signature evidence");
        var declaration = session.AnalyzeHeap(Getter);
        Require(declaration.Complete && declaration.Evaluate(Input, Ref(1)).Outcome == HeapOutcome.Unknown &&
            declaration.Evaluate(Input, Ref(2)).Outcome == HeapOutcome.Unknown, "abstract or unknown receiver");
        var invalid = new HeapDomain(Input, [Ref(1)], HeapLocation.Field(1, "X"));
        Require(declaration.CompareAt(declaration, Input, [Ref(1)]).Verdict == Verdict.Unknown &&
            declaration.InferPrecondition(HeapProperty.NoException, invalid).Verdict == Verdict.Unknown,
            "invalid abstract objects must not witness agreement or satisfy a quantified property");
        foreach (string key in new[] { "Closed.Missing(this Closed)", "Root.Dispatch(this Root)", Cold })
            Require(!session.AnalyzeHeap(key).Complete, "unsupported entry " + key);
        if (declaration.Model == HeapModel.CSharp) return;

        var family = session.AnalyzeHeap(Getter, runtimeTypes: ["Left", "Right", "Grand"]);
        foreach (int id in new[] { 2, 3, 4 })
        {
            var r = family.Evaluate(Input, Ref(id));
            Require(r.ReturnValue == Int(id) && r.ReturnDependencies.SequenceEqual([HeapLocation.Field(id, "Root.X")]),
                family.Reason ?? "hidden field or getter");
        }
        var exact = session.AnalyzeHeapOn(Getter, "Left", runtimeTypes: ["Right", "Grand"]);
        Require(family.RuntimeReceiverType == null && family.Evaluate(Input, Ref(1)).Outcome == HeapOutcome.Unknown &&
            exact.RuntimeReceiverType == "Left" && exact.Evaluate(Input, Ref(2)).ReturnValue == Int(2) &&
            exact.Evaluate(Input, Ref(3)).Outcome == HeapOutcome.Unknown &&
            exact.Evaluate(Input, Ref(4)).Outcome == HeapOutcome.Unknown &&
            !session.AnalyzeHeapOn("Root.Dispatch(this Root)", "Left").Complete &&
            session.AnalyzeHeap(Getter).Evaluate(Input, Ref(2)).Outcome == HeapOutcome.Unknown, "receiver isolation");

        var conditional = session.AnalyzeHeapAssumingInitializedTypes(Cold);
        var known = session.AnalyzeHeapAssumingInitializedTypes(Cold, runtimeTypes: ["Warm"]);
        Require(conditional.RequiredInitialization?.TypeName == "Cold" &&
            conditional.AnalyzeReadPaths().RequiredInitialization == conditional.RequiredInitialization &&
            conditional.Evaluate(Input, Ref(6)).Outcome == HeapOutcome.Unknown &&
            known.RequiredInitialization == conditional.RequiredInitialization &&
            known.Evaluate(Input, Ref(6)).ReturnValue == Int(6) && !session.AnalyzeHeap(Cold).Complete,
            conditional.Reason ?? known.Reason ?? "initializer and runtime type are separate premises");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
