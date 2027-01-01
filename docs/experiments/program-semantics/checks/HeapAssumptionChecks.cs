using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

// Build metadata without loading the subject. Type readiness is a hypothesis
// even when the .cctor throws, or an input skips the only call to that type.
internal static class HeapAssumptionChecks
{
    private const string Code = """
        namespace Probe;
        class Root { static Root() {} public int Value; }
        class Box : Root { static Box() {} }
        class Ancestor { static Ancestor() {} }
        class Tag : Ancestor { static Tag() {} }
        static class auditLog { public static int Stamp = 11; }
        static class Inner
        {
            static Inner() {}
            public static int Id(int n) => n;
            public static int Read(Box value) => checked(value.Value + 1);
        }
        static class Plain
        {
            public static int Relay(Box item) => Inner.Read(item);
            public static int Zero() => 0;
            public static int Twice(int n) => Inner.Id(n) + Inner.Id(n);
            public static int Guard(int n) { if (n == 0) return 3; return Broken.Id(n); }
        }
        static class Broken
        {
            static Broken() => throw new System.Exception();
            public static int Id(int n) => n;
            public static int Unsupported() => throw new System.Exception();
        }
        static class Ready
        {
            static Ready() {}
            public static int Top(Box first, Box second, Tag unused, int n)
            {
                auditLog.Stamp = n;
                first.Value = n;
                return Plain.Relay(second);
            }
        }
        """;

    private const string Top = "Probe.Ready.Top";
    private const string Exact = Top + "(Probe.Box,Probe.Box,Probe.Tag,int)";
    private const string Value = "Probe.Root.Value";
    private const string Stamp = "Probe.auditLog.Stamp";

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var (source, image) = Emit(Code, level);
            var required = Premises(source, image);
            var session = new AnalysisSession(implementation: image);
            Unknown(session.AnalyzeHeap(Top));
            Unknown(session.AnalyzeHeapAfterInitialization(Exact));
            var root = session.AnalyzeHeapAssumingInitializedTypes(Top);
            Evidence(root, required);
            Evidence(session.AnalyzeHeapAssumingInitializedTypes(Exact), required);
            Behavior(root);

            // The transitive callee and signature base contribute to the root.
            // Asking for that callee later must not inherit the caller's premises.
            string[] readTypes = ["Box", "Inner", "Root"];
            Evidence(session.AnalyzeHeapAssumingInitializedTypes("Probe.Plain.Relay"), Pick(required, readTypes));
            Evidence(session.AnalyzeHeapAssumingInitializedTypes("Probe.Inner.Read"), Pick(required, readTypes));
            var single = Pick(required, "Inner");
            Evidence(session.AnalyzeHeapAssumingInitializedTypes("Probe.Plain.Twice"), single);
            Evidence(session.AnalyzeHeapAfterInitialization("Probe.Inner.Id"), single);
            Evidence(session.AnalyzeHeapAssumingInitializedTypes("Probe.Plain.Zero"), []);
            Evidence(session.AnalyzeHeap("Probe.Plain.Zero"), []);
            Require(((ISemanticSummary)session.AnalyzeWordsAfterInitialization("Probe.Inner.Id(int)"))
                .RequiredInitializations.SequenceEqual(single), "legacy scalar premise");

            var guard = session.AnalyzeHeapAssumingInitializedTypes("Probe.Plain.Guard");
            Evidence(guard, [new(source.Assembly.Identity.GetDisplayName(), "Probe.Broken", required[0].Version)]);
            Require(guard.Evaluate(new(), Int(0)).ReturnValue == Int(3), "untaken call");
            Unknown(session.AnalyzeHeapAssumingInitializedTypes("Probe.Broken.Unsupported"));
            Unknown(session.AnalyzeHeap("Probe.Plain.Guard"));
            Unknown(session.AnalyzeHeapAfterInitialization("Probe.Plain.Twice"));
            Unknown(session.AnalyzeHeapAfterInitialization("Probe.Inner.Read"));
            Unknown(session.AnalyzeHeap("Probe.Inner.Id(int)"));
            Unknown(session.AnalyzeHeap(Exact));
            Unknown(session.AnalyzeHeapAfterInitialization(Top));

            var reverse = new AnalysisSession(implementation: image);
            Evidence(reverse.AnalyzeHeapAssumingInitializedTypes("Probe.Plain.Relay(Probe.Box)"), Pick(required, readTypes));
            Evidence(reverse.AnalyzeHeapAssumingInitializedTypes(Exact), required);
            Unknown(reverse.AnalyzeHeap(Top));
            Unknown(reverse.AnalyzeHeapAfterInitialization(Top));

            // A change confined to the initializer changes all image evidence.
            var (updated, changed) = Emit(Code.Replace("Stamp = 11", "Stamp = 99"), level);
            var next = session.Update(implementation: changed);
            var fresh = Premises(updated, changed);
            Require(fresh[0].Version != required[0].Version, "unchanged test image");
            var replacement = next.AnalyzeHeapAssumingInitializedTypes(Top);
            Evidence(replacement, fresh);
            // The same supplied post-initialization state gives identical
            // observations even though the two initializers differ.
            var common = new HeapState().Object(1, "Probe.Box")
                .Field(1, Value, Int(3)).Static(Stamp, Int(54));
            var comparison = root.CompareAt(replacement, common, [Ref(1), Ref(1), Null, Int(41)]);
            Require(comparison.Verdict == Verdict.Proved &&
                comparison.Subject.RequiredInitializations.SequenceEqual(required) &&
                comparison.Other.RequiredInitializations.SequenceEqual(fresh), "two-sided premises");
            Evidence(new AnalysisSession(implementation: changed).AnalyzeHeapAssumingInitializedTypes(Exact), fresh);
            Evidence(root, required);
            Unknown(next.AnalyzeHeap(Top));
            Unknown(next.AnalyzeHeapAfterInitialization(Top));

            var (_, module) = Emit(Code + """

                static class Boot { [System.Runtime.CompilerServices.ModuleInitializer] internal static void Start() {} }
                """, level);
            foreach (var bad in new[] { new AnalysisSession(source), session.Update(source, image),
                new AnalysisSession(implementation: module), new AnalysisSession(implementation: image, options: new(1)) })
                Unknown(bad.AnalyzeHeapAssumingInitializedTypes(Top));
        }
        Console.WriteLine("Passed transitive type initialization, cache separation and image replacement.");
    }

    private static void Behavior(HeapSummary root)
    {
        var start = new HeapState().Object(1, "Probe.Box").Object(2, "Probe.Box")
            .Field(1, Value, Int(3)).Field(2, Value, Int(7)).Static(Stamp, Int(54));
        var same = root.Evaluate(start, Ref(1), Ref(1), Null, Int(41));
        var distinct = root.Evaluate(start, Ref(1), Ref(2), Null, Int(41));
        Require(same.ReturnValue == Int(42) && same.ReturnDependencies.SequenceEqual([HeapLocation.Argument(3)]) &&
            distinct.ReturnValue == Int(8) && distinct.ReturnDependencies.SequenceEqual([HeapLocation.Field(2, Value)]),
            "conditional alias or origin");
        foreach (var (second, count, error) in new[] { (Ref(1), 3, nameof(OverflowException)),
            (Null, 2, nameof(NullReferenceException)) })
        {
            var r = root.Evaluate(start, Ref(1), second, Null, Int(int.MaxValue));
            Require(r.Exception == error && r.Effects.Length == count &&
                r.Effects[0].Location == HeapLocation.Static(Stamp) && r.Effects[1].Location == HeapLocation.Field(1, Value) &&
                r.After.Static(Stamp) == Int(int.MaxValue) && r.After.Int32Field(1, Value) == int.MaxValue &&
                r.Subject.RequiredInitializations.SequenceEqual(root.RequiredInitializations), error);
        }
        var effects = root.AnalyzeEffects();
        Require(effects is { NoExternalWrite: Verdict.Unknown, NoEscape: Verdict.Proved } &&
            effects.PossibleExternalWrites.Length == 2, "post-initialization effects");
    }

    private static TypeInitialization[] Premises(CSharpCompilation source, byte[] image) =>
        new[] { "Ancestor", "Box", "Inner", "Ready", "Root", "Tag", "auditLog" }.Select(name => new TypeInitialization(
            source.Assembly.Identity.GetDisplayName(), "Probe." + name, Convert.ToHexStringLower(SHA256.HashData(image)))).ToArray();

    private static TypeInitialization[] Pick(TypeInitialization[] all, params string[] names) =>
        [.. all.Where(p => names.Contains(p.TypeName["Probe.".Length..]))];

    private static void Evidence(HeapSummary subject, TypeInitialization[] expected)
    {
        var effects = subject.AnalyzeEffects();
        Require(subject.RequiredInitializations.SequenceEqual(expected) &&
            effects.RequiredInitializations.SequenceEqual(expected), subject.Reason ?? subject.Method);
        foreach (ISemanticSummary s in new ISemanticSummary[] { subject, effects })
        {
            Require(s.Complete && s.RequiredInitializations.SequenceEqual(expected) &&
                s.Dependencies.Where(d => d.Kind == EvidenceKind.AssumedInitialization)
                    .OrderBy(d => d.Method, StringComparer.Ordinal)
                    .SequenceEqual(expected.Select(t => new Dependency(t.TypeName + ".cctor", t.Version,
                        EvidenceKind.AssumedInitialization))), s.Reason ?? "lost evidence " + s.Method);
            if (expected.Length < 2) Require(s.RequiredInitialization == expected.SingleOrDefault(), "legacy view");
            else
            {
                try { _ = s.RequiredInitialization; }
                catch (InvalidOperationException) { continue; }
                throw new InvalidOperationException("silently dropped initialization premises");
            }
        }
    }

    private static (CSharpCompilation, byte[]) Emit(string code, OptimizationLevel level)
    {
        var source = CSharpCompilation.Create("Requirements", [CSharpSyntaxTree.ParseText(code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, deterministic: true));
        using var stream = new MemoryStream();
        var emitted = source.Emit(stream);
        Require(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return (source, stream.ToArray());
    }

    private static void Unknown(HeapSummary s) => Require(s is { Complete: false, Reason.Length: > 0 } &&
        s.AnalyzeEffects().NoExternalWrite == Verdict.Unknown, "unexpected conditional answer " + s.Method);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
