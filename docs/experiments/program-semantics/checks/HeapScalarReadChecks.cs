using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapScalarReadChecks
{
    private const string Code = """
        class @double { public int Touch() => 7; }
        class Sample
        {
            public double X, Y;
            public double Scale { get; }
            public double Direct() => X;
            public double Forward() => Direct();
            public double Sum() => X + Y;
            public int Equal() { if (X == Y) return 1; return 0; }
            public void Copy() { X = Y; }
            public static int Ignore(double x) => 1;
            public static int Wrong(@double x) => 2;
        }
        class Holder
        {
            public int Tag;
            public Sample Child;
            public double Read() => Child.Forward();
            public Sample Mark() { Tag = 8; return Child; }
            public double After() => Mark().Direct();
        }
        """;
    private const string Read = "Holder.Read(this Holder)", Forward = "Sample.Forward(this Sample)";
    private const string Direct = "Sample.Direct(this Sample)", Auto = "Sample.get_Scale(this Sample)";
    private const string Scale = "<Scale>k__BackingField";
    private static readonly HeapState Input = new HeapState().Object(1, "Holder").Object(2, "Sample")
        .Field(1, "Tag", Int(1)).Field(1, "Child", Ref(2));

    internal static void Run()
    {
        var source = Compile(Code);
        var changed = Compile(Code.Replace("Direct() => X", "Direct() => Y"));
        var first = new AnalysisSession(source);
        Check(first, EvidenceKind.Source);
        Edit(first, first.Update(changed), new AnalysisSession(changed));
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var session = new AnalysisSession(implementation: Emit(source, level));
            Check(session, EvidenceKind.IL);
            var image = Emit(changed, level);
            Edit(session, session.Update(implementation: image), new AnalysisSession(implementation: image));
        }
        CrossImage();
        Console.WriteLine("Passed terminal double read paths, null prefixes and value boundaries.");
    }

    private static void Check(AnalysisSession session, EvidenceKind kind)
    {
        foreach (var (key, field) in new[] { (Auto, Scale), (Direct, "X"), (Forward, "X") })
        {
            var s = session.AnalyzeHeap(key);
            var p = s.AnalyzeReadPaths();
            Require(s is { Complete: true, ResultType: "double" } && p.Complete && p.ReturnPath.Argument == 0 &&
                p.ReturnPath.Fields.SequenceEqual([new("Sample", field)]) && p.Reads is [var r] &&
                r.Method == (key == Auto ? Auto : Direct) &&
                s.Evaluate(Input, Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true },
                s.Reason ?? p.Reason ?? key);
            foreach (var fake in new[] { Int(0), Null, Ref(2) })
                Require(s.Evaluate(Input.Field(2, field, fake), Ref(2)) is
                    { Outcome: HeapOutcome.Unknown, ReturnValue: null }, "projected double as " + fake);
        }

        var read = session.AnalyzeHeap(Read);
        var paths = read.AnalyzeReadPaths();
        var effects = read.AnalyzeEffects();
        var prefix = new HeapField("Holder", "Child");
        Require(read.ResultType == "double" && paths.Complete &&
            paths.ReturnPath.Fields.SequenceEqual([prefix, new("Sample", "X")]) &&
            paths.Reads is [{ Method: Read } first, { Method: Direct }] && first.Path.Fields.SequenceEqual([prefix]) &&
            paths.Conditions is [{ ReadsBefore: 0, TargetType: null } root, { ReadsBefore: 1, TargetType: null } child] &&
            root.Path.Fields.IsEmpty && child.Path.Fields.SequenceEqual([prefix]) &&
            new[] { Read, Forward, Direct }.All(m => paths.Dependencies.Any(d => d.Kind == kind && d.Method == m)) &&
            effects is { Complete: true, NoExternalRead: Verdict.Unknown, NoExternalWrite: Verdict.Proved,
                NoEscape: Verdict.Proved }, paths.Reason ?? "terminal declaration and reads");
        var missing = read.Evaluate(Input.Field(1, "Child", Null), Ref(1));
        Require(read.Evaluate(Input, Null).FaultSite == paths.Conditions[0].Site &&
            missing.Exception == nameof(NullReferenceException) && missing.FaultSite == paths.Conditions[1].Site &&
            missing.Effects is [{ Write: false } prior] && prior.Location == Field(1, "Child") &&
            missing.ControlDependencies.Contains(prior.Location) &&
            read.Evaluate(Input, Ref(1)).Outcome == HeapOutcome.Unknown, "fault before scalar read");

        // Returning a scalar gives no guarantee about an earlier call.
        var after = session.AnalyzeHeap("Holder.After(this Holder)");
        var fault = after.Evaluate(Input.Field(1, "Child", Null), Ref(1));
        Require(after.Complete && !after.AnalyzeReadPaths().Complete &&
            after.AnalyzeEffects() is { Complete: true, NoExternalWrite: Verdict.Unknown } &&
            fault.Exception == nameof(NullReferenceException) &&
            fault.Effects is [{ Write: true } write, { Write: false } link] &&
            write.Location == Field(1, "Tag") && link.Location == Field(1, "Child"),
            after.Reason ?? fault.Reason ?? "lost earlier write");

        // A null receiver skips X, but cannot make X a quantified Int32 cell.
        var state = Input.Field(2, "X", Int(0));
        var cases = new HeapAlternatives(state, [[Null], [Ref(1)]]);
        Require(read.InferPrecondition(HeapProperty.NoException, new HeapDomain(state, [Null], Field(2, "X")))
                .Verdict == Verdict.Unknown &&
            read.InferPrecondition(HeapProperty.NoException, cases, Field(1, "Tag")).Verdict == Verdict.Unknown &&
            !read.EvaluateAlternatives(cases).Complete && read.CompareAt(read, state, [Ref(1)]).Verdict == Verdict.Unknown,
            "incomplete scalar case cannot establish a quantified or comparison result");

        foreach (string key in new[] { "Sample.Sum(this Sample)", "Sample.Equal(this Sample)",
            "Sample.Copy(this Sample)", "Sample.Ignore(double)", "Sample.Wrong(double)", "double.Touch(this double)" })
            Require(session.AnalyzeHeap(key) is { Complete: false, Reason.Length: > 0 }, "unexpected support " + key);
        Require(!session.BindHeapMethod("Sample.Wrong(double)").Complete, "class named @double");
    }

    private static void Edit(AnalysisSession original, AnalysisSession updated, AnalysisSession fresh)
    {
        foreach (var session in new[] { updated, fresh, original })
        {
            var p = session.AnalyzeHeap(Read).AnalyzeReadPaths();
            string expected = session == original ? "X" : "Y";
            Require(p.Complete && p.ReturnPath.Fields.SequenceEqual([new("Holder", "Child"), new("Sample", expected)]),
                p.Reason ?? "stale terminal field " + expected);
        }
    }

    private static void CrossImage()
    {
        const string library = """
            public class Meter
            {
                public double A, B;
                public double Get() => A;
            }
            """;
        byte[] Image(string code) => Emit(Compile(code), OptimizationLevel.Release);
        var original = Image(library);
        var client = CSharpCompilation.Create("Client", [CSharpSyntaxTree.ParseText("""
            public class Use { public static double Fetch(Meter m) => m.Get(); }
            """)], [MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromImage(original)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var mixed = new AnalysisSession(client, original);
        const string key = "Use.Fetch(Meter)", target = "Meter.Get(this Meter)";
        var path = mixed.AnalyzeHeap(key).AnalyzeReadPaths();
        Require(path is { Complete: true, Model: HeapModel.Mixed } &&
            path.ReturnPath.Fields.SequenceEqual([new("Meter", "A")]) &&
            path.Dependencies.Any(d => d.Method == target && d.Kind == EvidenceKind.IL),
            path.Reason ?? "mixed call");
        var switched = Image(library.Replace("=> A;", "=> B;"));
        var next = mixed.Update(client, switched).AnalyzeHeap(key).AnalyzeReadPaths();
        Require(next.Complete && next.ReturnPath.Fields.SequenceEqual([new("Meter", "B")]) &&
            path.ReturnPath.Fields.Single().Name == "A", "mixed rebinding");
        var sum = Image(library.Replace("=> A;", "=> A + B;"));
        Require(!mixed.Update(client, sum).AnalyzeHeap(key).Complete &&
            !new AnalysisSession(client, sum).AnalyzeHeap(key).Complete, "changed numeric operation");
        var initialized = Image(library.Replace("public double A", "static Meter() { } public double A"));
        var il = new AnalysisSession(implementation: initialized);
        var after = il.AnalyzeHeapAssumingInitializedTypes(target).AnalyzeReadPaths();
        Require(!mixed.Update(client, initialized).AnalyzeHeap(key).Complete && !il.AnalyzeHeap(target).Complete &&
            after.Complete && after.RequiredInitializations is [{ TypeName: "Meter" }], "lost initializer premise");
    }

    private static CSharpCompilation Compile(string text) =>
        CSharpCompilation.Create("Scalars", [CSharpSyntaxTree.ParseText(text)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));

    private static byte[] Emit(CSharpCompilation source, OptimizationLevel level)
    {
        using var stream = new MemoryStream();
        var result = source.WithOptions(source.Options.WithOptimizationLevel(level)).Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
