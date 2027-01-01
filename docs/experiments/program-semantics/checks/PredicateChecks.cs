using System.Numerics;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.PredicateOutcome;

internal static class PredicateChecks
{
    private static readonly PredicateOutcome[] Outcomes = [True, False, Overflow];

    internal static void Run()
    {
        const string generic = """
            static bool F(T x) => checked(x + 1) > 1;
            static bool Guarded(T x) => x != T.MaxValue && checked(x + 1) > 1;
            static bool First(T x) => checked(x + 1) > 1 && x != T.MaxValue;
            static bool Either(T x) => x == T.MaxValue || checked(x + 1) > 1;
            static bool Early(T x) { if (x == T.MinValue) return false; return checked(x - 1) < x; }
            static bool Default(T x) => x + 1 > x;
            static bool All(T x) => true;
            static bool None(T x) => false;
            static bool Fault(T x) { x = T.MaxValue; return checked(x + 1) > 0; }
            """;
        string text = $$"""
            [assembly: System.Reflection.AssemblyVersion("3.1.4.1")]
            namespace Probe
            {
                static class Ready
                {
                    static long state;
                    static Ready() { state = 7; }
                    static bool Test(long x) => x + 1 > 1;
                    static bool Read(long x) => x == state;
                    static long Id(long x) => x;
                    static bool Call(long x) => Id(x) > 0;
                }
            }
            enum E { Zero }
            static class D
            {
                {{string.Join("\n", new[] { "int", "uint", "long", "ulong" }.Select(t => generic.Replace("T", t)))}}
                static bool Raw(int x) => (x ^ 0x12345678) == 3;
                static int Numeric(int x) => x > 0 ? 1 : 0;
                static bool Loop(int x) { while (x < 0) x >>= 1; return x != 0; }
                static bool Call(int x) => Raw(x);
                static bool CallNumber(int x) => Numeric(x) != 0;
                static bool Ref(ref int x) => true;
                static bool Mixed(int x, long y) => true;
                static bool Pair(int x, int y) => true;
                static bool NoArgs() => true;
                static bool Byte(byte x) => true;
                static bool Enum(E x) => true;
                static E ReturnEnum(int x) => E.Zero;
                static bool? Maybe(int x) => true;
                static bool Nullable(int? x) => true;
                static bool Shape(long x) => true;
                static bool Tag(int x) => x > 0;
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(text, path: "D.cs");
        var source = CSharpCompilation.Create("Predicates", [tree],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var swapped = source.ReplaceSyntaxTree(tree, CSharpSyntaxTree.ParseText(
            text.Replace("Shape(long", "Shape(uint").Replace("static Ready()", "static void Reset()")
                .Replace("bool Tag(int x) => x > 0;", "int Tag(int x) => x > 0 ? 1 : 0;"), path: "D.cs"));

        foreach (var mode in new OptimizationLevel?[] { null, OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            (CSharpCompilation? Code, byte[]? Image) Snapshot(CSharpCompilation c)
            {
                if (mode == null) return (c, null);
                using var stream = new MemoryStream();
                var result = c.WithOptions(c.Options.WithOptimizationLevel(mode.Value)).Emit(stream);
                Require(result.Success, string.Join("\n", result.Diagnostics));
                return (null, stream.ToArray());
            }
            var original = Snapshot(source);
            var updated = Snapshot(source.WithOptions(source.Options.WithOverflowChecks(true)));
            var numeric = Snapshot(swapped);
            var session = new AnalysisSession(original.Code, original.Image);
            Check(session, false);
            var strict = session.Update(updated.Code, updated.Image);
            Check(strict, true);
            Check(strict.Update(original.Code, original.Image), false);
            var limited = session.Update(original.Code, original.Image, new(16));
            Unknown(limited, "D.F(int)");
            var expired = session.Update(original.Code, original.Image, new(TimeLimit: TimeSpan.Zero));
            Unknown(expired, "D.F(int)");
            Require(expired.AnalyzePredicate("D.F(int)").Reason == "Time limit", "predicate timeout");
            Throws<OperationCanceledException>(() => session.AnalyzePredicate("D.F(int)", new(true)));

            // The two signatures of Tag emit identical Release IL bytes.
            const string tag = "D.Tag(int)";
            var flag = session.AnalyzePredicate(tag);
            Require(flag.Complete && flag.Classify(1) == True && !session.AnalyzeWords(tag).Complete &&
                !session.AnalyzeTermination(tag).Complete && !session.TryPrepareMethod(tag, out _), "bool as int");
            var wide = session.AnalyzePredicate("D.Shape");
            var number = session.Update(numeric.Code, numeric.Image);
            var narrow = number.AnalyzePredicate("D.Shape");
            Require(wide.Kind == WordKind.Int64 && wide.Count(True) == UInt128.One << 64 &&
                narrow.Kind == WordKind.UInt32 && narrow.Count(True) == UInt128.One << 32, "changed input type");
            Require(number.AnalyzeWords(tag).Complete && number.AnalyzeTermination(tag).Complete &&
                number.TryPrepareMethod(tag, out _), "lost integer signature");
            Unknown(number, tag);
            Require(number.Update(original.Code, original.Image).AnalyzePredicate(tag).Classify(0) == False, "restored bool");
            foreach (string name in new[] { "F", "Numeric", "Numeric(int)", "Loop", "Call", "Ref", "Mixed", "Pair",
                "NoArgs", "Byte", "Enum", "ReturnEnum", "Maybe", "Nullable", "Raw(uint)" })
                Unknown(session, "D." + name);
            Require(session.AnalyzeWords("D.Numeric(int)").Complete && !session.AnalyzeWords("D.Raw").Complete,
                "signature isolation");
            Unknown(session, "D.CallNumber");
            var raw = session.AnalyzePredicate("D.Raw");
            Require(raw.Complete && raw.Count(True) == 1 && raw.Classify(0x1234567B) == True, "unqualified selector");
            if (original.Image != null && updated.Image != null && numeric.Image != null)
            {
                CheckIl(session, original.Image);
                Initialization(source, session, original.Image, updated.Image, numeric.Image);
            }
        }
        Console.WriteLine("Passed unary Boolean partitions, short-circuit order, signatures and checked settings.");
    }

    private static void Check(AnalysisSession session, bool strict)
    {
        Cases<int, uint>(session, "int", WordKind.Int32, 32, strict);
        Cases<uint, int>(session, "uint", WordKind.UInt32, 32, strict);
        Cases<long, ulong>(session, "long", WordKind.Int64, 64, strict);
        Cases<ulong, long>(session, "ulong", WordKind.UInt64, 64, strict);
    }

    private static void Cases<T, Other>(AnalysisSession session, string type, WordKind kind, int width, bool strict)
        where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
        where Other : unmanaged, IBinaryInteger<Other>
    {
        UInt128 size = UInt128.One << width, positive = UInt128.CreateChecked(T.MaxValue);
        Int128 min = Int128.CreateChecked(T.MinValue), max = Int128.CreateChecked(T.MaxValue);
        ulong high = 1UL << (width - 1);
        T[] samples = [T.MinValue, T.MinValue + T.One, T.MaxValue, T.MaxValue - T.One, T.Zero, T.One,
            T.CreateTruncating(-1), T.CreateTruncating(high), T.CreateTruncating(high - 1), T.CreateTruncating(high + 1)];

        PredicateOutcome Increment(Int128 x) => x == max ? Overflow : x > 0 ? True : False;
        Rule("F", positive - 1, 1, Increment);
        Rule("Guarded", positive - 1, 0, x => x > 0 && x < max ? True : False);
        Rule("First", positive - 1, 1, Increment);
        Rule("Either", positive, 0, x => x > 0 ? True : False);
        Rule("Early", size - 1, 0, x => x == min ? False : True);
        Rule("Default", size - 1, strict ? 1U : 0U, x => x != max ? True : strict ? Overflow : False);
        Rule("All", size, 0, _ => True);
        Rule("None", 0, 0, _ => False);
        Rule("Fault", 0, size, _ => Overflow);

        void Rule(string name, UInt128 yes, UInt128 faults, Func<Int128, PredicateOutcome> expected)
        {
            string key = $"D.{name}({type})";
            var s = session.AnalyzePredicate(key);
            Require(s.Complete && s.Kind == kind && s.RequiredInitialization == null &&
                !s.Dependencies.Any(d => d.Kind == EvidenceKind.AssumedInitialization), $"{key}: {s.Reason}");
            Require(s.Count(True) == yes && s.Count(Overflow) == faults && s.Count(False) == size - yes - faults,
                $"{key} counts (checked={strict})");
            Throws<ArgumentException>(() => s.Classify(Other.Zero));
            Throws<ArgumentException>(() => s.Classify(Int128.Zero));
            foreach (var x in samples) Require(s.Classify(x) == expected(Int128.CreateChecked(x)), $"{key}({x})");
            foreach (var outcome in Outcomes)
            {
                var set = s.Condition(outcome);
                bool any = set.TryGetExample<T>(out var sample);
                Require(set.Kind == kind && set.RequiredInitialization == null &&
                    any == (s.Count(outcome) > 0) && (!any || set.Contains(sample) &&
                    expected(Int128.CreateChecked(sample)) == outcome), $"{key} {outcome} example");
                Throws<ArgumentException>(() => set.Contains(Other.Zero));
                Throws<ArgumentException>(() => set.TryGetExample<Other>(out _));
                foreach (var x in samples)
                    Require(set.Contains(x) == (expected(Int128.CreateChecked(x)) == outcome), $"{key} {outcome}({x})");
                Require(Visit(set.Root, 0, high - 1) && Visit(set.Root, high, high - 1), $"{key} {outcome} condition");

                // Each half of the word range has a constant expectation except
                // possibly its endpoints. Check the extremes of every leaf and
                // one interior value whenever it represents more than two words.
                bool Visit(int id, ulong bits, ulong free)
                {
                    if (id > 1)
                    {
                        var test = set.Nodes[id - 2];
                        if ((uint)test.Bit >= width || test.Zero >= id || test.One >= id) return false;
                        ulong flag = 1UL << test.Bit;
                        if ((free & flag) == 0) return Visit((bits & flag) == 0 ? test.Zero : test.One, bits, free);
                        return Visit(test.Zero, bits, free ^ flag) && Visit(test.One, bits | flag, free ^ flag);
                    }
                    bool Matches(ulong raw) =>
                        (expected(Int128.CreateChecked(T.CreateTruncating(raw))) == outcome) == (id == 1);
                    return Matches(bits) && Matches(bits | free) && Matches(bits | (free & unchecked(0UL - free)));
                }
            }
        }
    }

    private static void Initialization(CSharpCompilation source, AnalysisSession session, byte[] image, byte[] strict,
        byte[] withoutInitializer)
    {
        const string key = "Probe.Ready.Test(long)";
        PredicateSummary Read(AnalysisSession s, byte[] bytes, PredicateOutcome atMax)
        {
            var premise = new TypeInitialization(source.Assembly.Identity.GetDisplayName(), "Probe.Ready",
                Convert.ToHexStringLower(SHA256.HashData(bytes)));
            Unknown(s, key);
            var p = s.AnalyzePredicateAfterInitialization(key);
            Require(p.Complete && p.RequiredInitialization == premise && p.Classify(long.MaxValue) == atMax &&
                p.Dependencies.Contains(new(key, premise.Version, EvidenceKind.IL)) &&
                p.Dependencies.Contains(new("Probe.Ready.cctor", premise.Version, EvidenceKind.AssumedInitialization)) &&
                Outcomes.All(o => p.Condition(o).RequiredInitialization == premise), p.Reason ?? "initializer evidence");
            Unknown(s, key);
            return p;
        }

        var before = Read(session, image, False);
        var after = Read(session.Update(implementation: strict), strict, Overflow);
        Require(before.RequiredInitialization != after.RequiredInitialization && before.Classify(long.MaxValue) == False,
            "replaced initializer snapshot");
        Unknown(session.Update(implementation: image), key);
        var plain = session.Update(implementation: withoutInitializer);
        Require(plain.AnalyzePredicate(key) is { Complete: true, RequiredInitialization: null } &&
            !plain.AnalyzePredicateAfterInitialization(key).Complete, "removed initializer");
        Read(plain.Update(implementation: image), image, False);
        foreach (var bad in new[] { new AnalysisSession(source), new AnalysisSession(source, image),
            session.Update(implementation: image, options: new(1)) })
            Require(!bad.AnalyzePredicateAfterInitialization(key).Complete, "invalid initialization context");
        foreach (string method in new[] { "D.Raw", "Probe.Ready.Read", "Probe.Ready.Call", "Probe.Ready.Id" })
            Require(!session.AnalyzePredicateAfterInitialization(method).Complete, method);
        Throws<OperationCanceledException>(() => session.AnalyzePredicateAfterInitialization(key, new(true)));
    }

    private static void CheckIl(AnalysisSession previous, byte[] image)
    {
        // Replace just Raw in private metadata copies.
        byte[] body = [2, 0x20, 0x78, 0x56, 0x34, 0x12, 0x61, 0x19, 0xFE, 1, 0x2A];
        int start = image.AsSpan().IndexOf(body);
        Require(start >= 0 && start == image.AsSpan().LastIndexOf(body), "unexpected Raw encoding");
        AnalysisSession Patch(byte[] replacement)
        {
            byte[] copy = (byte[])image.Clone();
            replacement.CopyTo(copy, start);
            return previous.Update(implementation: copy);
        }
        // (x == 17) duplicated and added: only 17 returns a noncanonical bool.
        Unknown(Patch([2, 0x1F, 17, 0xFE, 1, 0x25, 0x58, 0, 0, 0, 0x2A]), "D.Raw");
        // x & int.MinValue tests the highest I4 bit.
        Unknown(Patch([2, 0x20, 0, 0, 0, 0x80, 0x5F, 0, 0, 0, 0x2A]), "D.Raw");
        // Returning x directly is safe on the x == 0 path.
        var guarded = Patch([2, 0x2D, 2, 2, 0x2A, 0x17, 0, 0, 0, 0, 0x2A]).AnalyzePredicate("D.Raw");
        Require(guarded.Complete && guarded.Count(False) == 1 && guarded.Classify(0) == False, "guarded return");
        // brtrue and brfalse on the same argument both jump past ldc.i4.2; ret.
        var safe = Patch([2, 0x2D, 5, 2, 0x2C, 2, 0x18, 0x2A, 0x17, 0, 0x2A]).AnalyzePredicate("D.Raw");
        Require(safe.Complete && safe.Count(True) == UInt128.One << 32, $"unreachable bad return: {safe.Reason}");
    }

    private static void Unknown(AnalysisSession session, string key)
    {
        var s = session.AnalyzePredicate(key);
        Require(!s.Complete && !string.IsNullOrWhiteSpace(s.Reason), $"accepted {key}");
        Throws<InvalidOperationException>(() => s.Classify(0));
        foreach (var outcome in Outcomes)
        {
            Throws<InvalidOperationException>(() => s.Count(outcome));
            Throws<InvalidOperationException>(() => s.Condition(outcome));
        }
    }

    private static void Throws<E>(Action action) where E : Exception
    {
        try { action(); }
        catch (E) { return; }
        throw new InvalidOperationException($"Expected {typeof(E).Name}");
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
