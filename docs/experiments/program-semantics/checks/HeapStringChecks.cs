using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapStringChecks
{
    private const string Code = """
        class @string { public int Touch() => 9; }
        class Label
        {
            public string Text;
            public string Value => Text;
            public void Put(string value) { Text = value; }
        }
        class Box
        {
            public string S;
            public Box(string s) { S = s; }
        }
        static class Ops
        {
            static Box Make(Box unused, string s) => new Box(s);
            static string Left(string a, string b) => a;
            static string Right(string a, string b) => b;
            static @string Wrong(@string value) => value;
            static string Echo(@string value) => null;
            static string Echo(string value) => value;
            static string Copy(Label target, Label source, string value)
            {
                target.Put(Echo(value));
                return source.Value;
            }
            static int Missing(string s) { if (s == null) return 7; return 2; }
            static int Present(string s) { if (s != null) return 7; return 2; }
            static int Equal(string a, string b) { if (a == b) return 7; return 2; }
            static int Different(string a, string b) { if (a != b) return 7; return 2; }
            static string Literal() => "text";
            static int Size(string s) => s.Length;
            static string Trim(string s) => s.Trim();
            static string Join(string a, string b) => a + b;
        }
        """;

    private static readonly HeapState Input = new HeapState().Object(1, "Label").Object(2, "Label")
        .String(3).String(4).Field(1, "Text", Ref(3)).Field(2, "Text", Ref(4));

    internal static void Run()
    {
        var source = CSharpCompilation.Create("Strings", [CSharpSyntaxTree.ParseText(Code)],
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
        CheckReplacement();
        Console.WriteLine("Passed opaque string references, field aliases, null guards and content boundaries.");
    }

    private static void Check(AnalysisSession session)
    {
        const string key = "Ops.Echo(string)";
        var echo = session.AnalyzeHeap(key);
        Require(echo.Complete && echo.Method == key && echo.Parameters.SequenceEqual(["string"]) &&
            echo.ResultType == "string" && echo.Evaluate(Input, Ref(3)).ReturnValue == Ref(3) &&
            echo.Evaluate(Input, Ref(1)).Outcome == HeapOutcome.Unknown, echo.Reason ?? "string signature");
        if (echo.Model == HeapModel.ImplementationIL)
            Require(echo.DefinitionToken.HasValue && session.BindHeapMethod(key).DefinitionToken == echo.DefinitionToken &&
                !session.BindHeapMethod("Ops.Wrong(string)").Complete &&
                !session.BindHeapMethod("string.Touch(this string)").Complete, "class named @string");

        var make = session.AnalyzeHeap("Ops.Make");
        var box = Input.Object(5, "Box").Field(5, "S", Null);
        var created = make.Evaluate(box, Ref(5), Ref(4));
        Require(created.Allocated is [var id] && created.Escaped.SequenceEqual([id]) &&
            created.After.ReferenceField(id, "S") == Ref(4), created.Reason ?? "stored string in fresh box");
        var domain = new HeapDomain(box.Field(5, "S", Int(0)), [Ref(5), Ref(4)], Field(5, "S"));
        Require(make.InferPrecondition(HeapProperty.NoException, domain).Verdict == Verdict.Unknown,
            "string declaration in a constructor must not be quantified as Int32");

        var left = session.AnalyzeHeap("Ops.Left");
        var right = session.AnalyzeHeap("Ops.Right");
        Require(left.CompareAt(right, Input, [Ref(3), Ref(3)]).Verdict == Verdict.Proved &&
            left.CompareAt(right, Input, [Ref(3), Ref(4)]) is { Verdict: Verdict.Refuted } difference &&
            difference.Left?.ReturnValue == Ref(3) && difference.Right?.ReturnValue == Ref(4),
            "entry string identities stay fixed even if their contents could agree");

        var copy = session.AnalyzeHeap("Ops.Copy(Label,Label,string)");
        Require(copy.AnalyzeEffects() is { Complete: true, NoExternalRead: Verdict.Unknown,
            NoExternalWrite: Verdict.Unknown, NoEscape: Verdict.Proved }, copy.Reason ?? "composed string effects");
        var missing = session.AnalyzeHeap("Ops.Missing");
        var present = session.AnalyzeHeap("Ops.Present");
        foreach (var value in new[] { Null, Ref(3), Ref(4) })
        {
            var guard = missing.Evaluate(Input, value);
            Require(guard.ReturnValue == Int(value == Null ? 7 : 2) &&
                guard.ControlDependencies.SequenceEqual([Argument(0)]) &&
                present.Evaluate(Input, value).ReturnValue == Int(value == Null ? 2 : 7), "string null guard");
            foreach (int source in new[] { 1, 2 })
            {
                // Even when both slots contain #4, only a receiver alias forwards the argument's origin.
                var result = copy.Evaluate(Input, Ref(1), Ref(source), value);
                Require(result.ReturnValue == (source == 1 ? value : Ref(4)) &&
                    result.ReturnDependencies.SequenceEqual([source == 1 ? Argument(2) : Field(2, "Text")]) &&
                    result.Effects.Select(e => (e.Location, e.Write)).SequenceEqual([
                        (Field(1, "Text"), true), (Field(source, "Text"), false)]) &&
                    result.After.ReferenceField(1, "Text") == value && result.After.ReferenceField(2, "Text") == Ref(4) &&
                    result.Allocated.IsEmpty && result.Escaped.IsEmpty, result.Reason ?? "string identity or origin");
            }
        }
        var fault = copy.Evaluate(Input, Ref(1), Null, Ref(4));
        Require(fault.Exception == nameof(NullReferenceException) && fault.After.ReferenceField(1, "Text") == Ref(4) &&
            fault.Effects is [{ Write: true } write] && write.DataDependencies.SequenceEqual([Argument(2)]) &&
            fault.ControlDependencies.Contains(Argument(1)), "string write before null getter");
        Require(copy.Evaluate(Input.Field(2, "Text", Ref(1)), Ref(1), Ref(2), Null).Outcome == HeapOutcome.Unknown,
            "ordinary object read as a string");

        // Distinct IDs may have identical text or different text. Neither answer follows from identity.
        foreach (var name in new[] { "Equal", "Different" })
        {
            var comparison = session.AnalyzeHeap("Ops." + name);
            Require(!comparison.Complete && comparison.Evaluate(Input, Ref(3), Ref(4)).Outcome == HeapOutcome.Unknown,
                "content comparison lowered to reference equality: " + name);
        }
        foreach (var name in new[] { "Ops.Literal", "Ops.Size", "Ops.Trim", "Ops.Join", "Ops.Wrong(string)",
            "string.Touch(this string)" })
            Require(session.AnalyzeHeap(name) is { Complete: false, Reason.Length: > 0 }, "unexpected support " + name);
    }

    // Same assembly identity, different return path. Retain the source or
    // caller IL, replace only the implementation of the callee.
    private static void CheckReplacement()
    {
        const string source = "public static class Lib { public static string Pick(string a, string b) => ";
        const string entry = "class Client { static string Use(string a, string b) => Lib.Pick(a, b); }";
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel: OptimizationLevel.Release, deterministic: true);
        byte[] Library(string operand) => Emit(CSharpCompilation.Create("Library",
            [CSharpSyntaxTree.ParseText(source + operand + "; }")], [core], options));
        byte[] first = Library("a"), second = Library("b");
        var caller = CSharpCompilation.Create("Caller", [CSharpSyntaxTree.ParseText(entry)],
            [core, MetadataReference.CreateFromImage(first)], options);
        var image = Emit(caller);
        const string key = "Client.Use(string,string)";
        foreach (bool mixed in new[] { false, true })
        {
            AnalysisSession Bind(byte[] lib) => mixed ? new(caller, lib)
                : new(implementation: image, heapDependency: lib);
            var session = Bind(first);
            var original = session.AnalyzeHeap(key);
            var changed = (mixed ? session.Update(caller, second)
                : session.Update(implementation: image, heapDependency: second)).AnalyzeHeap(key);
            var clean = Bind(second).AnalyzeHeap(key);
            Require(original.Model == (mixed ? HeapModel.Mixed : HeapModel.ImplementationIL) &&
                original.AnalyzeReadPaths() is { Complete: true, ReturnPath.Argument: 0 } &&
                changed.AnalyzeReadPaths() is { Complete: true, ReturnPath.Argument: 1 } &&
                original.CompareAt(changed, Input, [Ref(3), Ref(4)]).Verdict == Verdict.Refuted &&
                changed.CompareAt(clean, Input, [Ref(3), Ref(4)]).Verdict == Verdict.Proved,
                original.Reason ?? changed.Reason ?? "linked string path after callee replacement");
        }

        static byte[] Emit(CSharpCompilation compilation)
        {
            using var stream = new MemoryStream();
            var result = compilation.Emit(stream);
            Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            return stream.ToArray();
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
