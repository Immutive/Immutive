using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Emit and inspect only. Neither the subject nor its initializers are loaded.
internal static class InitializationChecks
{
    private const string Code = """
        [assembly: System.Reflection.AssemblyVersion("1.2.3.4")]
        namespace Probe
        {
            public static class Ready
            {
                static int state;
                static Ready() { state = 7; }
                public static int Id(int x) => x;
                public static int Zero(int x) => 0;
                public static int Step(ref int x) { x = unchecked(x + 1); return checked(x + 1); }
                public static int Read(int x) => state;
                public static int Write(int x) { state = x; return x; }
                public static int Call(int x) => Plain.Id(x);
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]
                public static int Locked(int x) => x;
            }
            public static class Lazy { public static int Field = 2; public static int Id(int x) => x; }
            public static class Money { public const decimal Rate = 1m; public static int Id(int x) => x; }
            public static class Broken
            {
                static Broken() => throw new System.Exception();
                public static int Id(int x) => x;
            }
            public static class Plain
            {
                public static int Id(int x) => x;
                public static int Relay(int x) => Ready.Id(x);
            }
        }
        """;

    private static (CSharpCompilation Source, byte[] Image) Emit(string code)
    {
        var c = CSharpCompilation.Create("InitFixture", [CSharpSyntaxTree.ParseText(code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release, deterministic: true));
        using var stream = new MemoryStream();
        var emitted = c.Emit(stream);
        if (!emitted.Success) throw new InvalidOperationException(string.Join("\n", emitted.Diagnostics));
        return (c, stream.ToArray());
    }

    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException("Initialization: " + what);
    }

    private static void Requires(WordEvidence evidence, params TypeInitialization[] expected)
    {
        var actual = evidence.RequiredInitializations.ToArray();
        Check(actual.Length == expected.Length && actual.ToHashSet().SetEquals(expected), "lost or duplicate premise");
    }

    internal static void Run()
    {
        const string key = "Probe.Ready.Id(int)";
        var (source, image) = Emit(Code);
        var session = new AnalysisSession(implementation: image);
        TypeInitialization Premise(string type, byte[] bytes) => new(source.Assembly.Identity.GetDisplayName(),
            "Probe." + type, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var ready = Premise("Ready", image);

        Check(!session.AnalyzeWords(key).Complete, "default accepted an initializer");
        var id = session.AnalyzeWordsAfterInitialization(key);
        Check(id.Complete && id.RequiredInitialization == ready &&
            id.Dependencies.Any(d => d.Kind == EvidenceKind.AssumedInitialization && d.Version == ready.Version),
            id.Reason ?? "missing assumption");
        Check(!session.AnalyzeWords(key).Complete && !session.Analyze(key).Complete &&
            !session.AnalyzeAffine(key).Complete && !session.TryPrepareMethod(key, out _) &&
            !session.AnalyzeWords("Probe.Plain.Relay").Complete, "conditional body escaped into ordinary analysis");
        var plain = session.AnalyzeWords("Probe.Plain.Id");
        Check(plain.Complete && plain.RequiredInitialization == null, "ordinary leaf");
        Requires(plain.Compare(plain).Evidence);
        Requires(plain.Compare(id).Evidence, ready);
        Requires(id.Compare(plain).Evidence, ready);
        foreach (string type in new[] { "Lazy", "Money", "Broken" })
        {
            // Even the unconditionally throwing .cctor only permits a hypothetical
            // result. No conclusion here establishes that the premise holds.
            string method = $"Probe.{type}.Id";
            var leaf = session.AnalyzeWordsAfterInitialization(method);
            var premise = Premise(type, image);
            Check(leaf.Complete && leaf.RequiredInitialization == premise &&
                !session.AnalyzeWords(method).Complete, type);
            var comparison = id.Compare(leaf);
            Check(comparison.Verdict == Verdict.Proved, type + " conditional identity");
            Requires(comparison.Evidence, ready, premise);
        }

        var zero = session.AnalyzeWordsAfterInitialization("Probe.Ready.Zero");
        var finding = id.Compare(zero);
        Check(finding.Verdict == Verdict.Refuted &&
            finding.Counterexample?.RequiredInitializations is [var premiseId] && premiseId == ready &&
            finding.Counterexample.Replay<int>(id).RequiredInitialization == ready, "witness premise");
        Requires(finding.Evidence, ready);
        var rule = id.SubstitutionCondition(zero, 0);
        Check(rule.Count == 1 && rule.Accepts(0), "conditional substitution");
        Requires(rule.Evidence, ready);
        var step = session.AnalyzeWordsAfterInitialization("Probe.Ready.Step");
        var sample = step.Evaluate<int>([int.MaxValue - 1]);
        Check(sample.RequiredInitialization == ready && sample.Overflow && sample.After is [int.MaxValue] &&
            sample.Accesses.Select(a => (a.Parameter, a.Write)).SequenceEqual([(0, false), (0, true), (0, false)]),
            "body effects before overflow");
        var occurrence = step.Classify(WordEvent.Overflow);
        Check(occurrence.Frequency == Frequency.May && step.Evaluate<int>([0]).ReturnValue == 2, "body exception");
        Requires(occurrence.Evidence, ready);
        Check(occurrence.Example!.RequiredInitializations.SequenceEqual([ready]) &&
            occurrence.NonExample!.RequiredInitializations.SequenceEqual([ready]), "event premises");

        foreach (string name in new[] { "Plain.Id", "Ready.Read", "Ready.Write", "Ready.Call", "Ready.Locked" })
            Check(!session.AnalyzeWordsAfterInitialization("Probe." + name).Complete, name);
        var module = Emit(Code + """

            static class Boot { [System.Runtime.CompilerServices.ModuleInitializer] internal static void Start() {} }
            """).Image;
        foreach (var bad in new[] { new AnalysisSession(source), session.Update(source, image),
            session.Update(), session.Update(implementation: module),
            session.Update(implementation: image, options: new(1)),
            session.Update(implementation: image, options: new(TimeLimit: TimeSpan.Zero)) })
            Check(!bad.AnalyzeWordsAfterInitialization(key).Complete, "unsupported input or exhausted budget");

        // Same identity, type and leaf. Changing only the initializer changes the premise.
        var changed = Emit(Code.Replace("state = 7", "state = 9")).Image;
        var next = session.Update(implementation: changed);
        var fresh = next.AnalyzeWordsAfterInitialization(key);
        var updated = Premise("Ready", changed);
        Check(updated != ready && fresh.RequiredInitialization == updated &&
            !next.AnalyzeWords(key).Complete && id.RequiredInitialization == ready, "stale premise");
        Requires(id.Compare(fresh).Evidence, ready, updated);
        var stop = new CancellationToken(true);
        try { session.AnalyzeWordsAfterInitialization(key, stop); throw new InvalidOperationException("Ignored cancellation"); }
        catch (OperationCanceledException e) when (e.CancellationToken == stop) { }
    }
}
