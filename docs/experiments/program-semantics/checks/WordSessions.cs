using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class WordSessions
{
    private static void Require(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private static CSharpCompilation Compile(string text, bool check = false, byte[]? library = null)
    {
        var refs = new List<MetadataReference> { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) };
        if (library != null) refs.Add(MetadataReference.CreateFromImage(library));
        return CSharpCompilation.Create(library == null ? "Other" : "Consumer", [CSharpSyntaxTree.ParseText(text)],
            refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release, checkOverflow: check));
    }

    private static byte[] Image(string source)
    {
        using var stream = new MemoryStream();
        var result = Compile(source).Emit(stream);
        if (!result.Success) throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
        return stream.ToArray();
    }

    internal static void Run()
    {
        const string example = """
            static class Counter {
                public static ulong Take(ref ulong bits) {
                    ulong bit = bits & unchecked(0UL - bits);
                    bits &= bits - 1;
                    return bit;
                }
            }
            """;
        var compilation = Compile(example);
        var take = new AnalysisSession(compilation).AnalyzeWords("Counter.Take(ref ulong)");
        var sample = take.Evaluate<ulong>([12]);
        Require(sample.ReturnValue == 4 && sample.After[0] == 8, "README example");
        var checkedTake = new AnalysisSession(compilation.WithOptions(
            compilation.Options.WithOverflowChecks(true))).AnalyzeWords("Counter.Take(ref ulong)");
        var overflow = checkedTake.Classify(WordEvent.Overflow);
        var change = take.Compare(checkedTake);
        var odd = new WordDomain([new WordMask(0, 1, 1)]);
        Require(overflow.Frequency == Frequency.May && overflow.Example?.InputBits is [0] &&
            overflow.NonExample?.InputBits is [> 0] && change.Counterexample is { } input &&
            input.Replay<ulong>(checkedTake).Overflow && take.Compare(checkedTake, domain: odd).Verdict == Verdict.Proved,
            "README comparison");
        var allowed = take.SubstitutionCondition(checkedTake, parameter: 0);
        Require(allowed.Count == ulong.MaxValue && !allowed.Accepts(0UL) && allowed.Accepts(12UL),
            "README substitution condition");
        const string other = """
            public static class Helper {
                public static ulong Next(ref ulong a, ref ulong b) { a = 0; return checked(b - 1UL); }
                public static ulong Value() => 1;
            }
            """;
        const string consumer = """
            static class C {
                static ulong Next(ref ulong a, ref ulong b) => Helper.Next(ref a, ref b);
                static ulong Copy(ulong a) => Helper.Next(ref a, ref a);
                static ulong Nested(ref ulong x) { x &= Helper.Next(ref x, ref x); return x; }
                static ulong Value() => Helper.Value();
            }
            """;
        var image = Image(other);
        var c = Compile(consumer, library: image);
        var session = new AnalysisSession(c, image);
        var next = session.AnalyzeWords("C.Next");
        Require(next.Complete && next.Dependencies.Select(d => d.Kind).ToHashSet()
            .SetEquals([EvidenceKind.Source, EvidenceKind.IL]), next.Reason ?? "mixed dependencies");
        var same = next.Evaluate<ulong>([1, 1], [5, 5]);
        var distinct = next.Evaluate<ulong>([1, 1], [5, 7]);
        Require(same.Overflow && same.After.SequenceEqual([0UL, 0UL]) &&
            same.Accesses.Select(a => (a.Parameter, a.Write)).SequenceEqual([(0, true), (0, false)]) &&
            distinct.ReturnValue == 0 && distinct.After.SequenceEqual([0UL, 1UL]) &&
            distinct.Accesses.Select(a => (a.Parameter, a.Write)).SequenceEqual([(0, true), (1, false)]),
            "exception and aliased store across a DLL boundary");
        var local = session.AnalyzeWords("C.Copy").Evaluate<ulong>([1]);
        Require(local.Overflow && local.Accesses.IsEmpty && local.After.Single() == 1, "local write escaped");
        var nested = session.AnalyzeWords("C.Nested").Evaluate<ulong>([1]);
        Require(nested.Overflow && nested.After.Single() == 0 &&
            nested.Accesses.Select(a => a.Write).SequenceEqual([false, true, false]), "pending store after failure");
        Require(!session.Analyze("C.Next").Complete && !session.AnalyzeAffine("C.Value").Complete,
            "word body leaked into an Int32 query");
        Require(session.AnalyzeWords("C.Value").Evaluate<ulong>([]).ReturnValue == 1, "zero arity");
        var edit = session.Update(c, image);
        Require(ReferenceEquals(next, edit.AnalyzeWords("C.Next")) && edit.Reused == 1, "same dependencies");
        var changed = Image(other.Replace("a = 0", "a = 3"));
        Require(session.Update(c, changed).AnalyzeWords("C.Next").Evaluate<ulong>([1, 1], [5, 5]).ReturnValue == 2,
            "stale implementation");
        Require(!session.Update(c).AnalyzeWords("C.Next").Complete, "missing assembly");
        Require(!session.Update(c, Image(other.Replace("ulong Value", "long Value")))
            .AnalyzeWords("C.Value").Complete, "return type changed without parameters");
        Require(!session.Update(c, Image(other.Replace("public static ulong Next", "internal static ulong Next")))
            .AnalyzeWords("C.Next").Complete, "visibility changed");

        const string source = "static class C { static ulong Sub(ulong x) => x - 1UL; }";
        var basic = Compile(source);
        var cached = new AnalysisSession(basic);
        var wrap = cached.AnalyzeWords("C.Sub");
        Require(wrap.Evaluate<ulong>([0]).ReturnValue == ulong.MaxValue, "wrapping subtract");
        Require(cached.Update(Compile(source, true)).AnalyzeWords("C.Sub").Evaluate<ulong>([0]).Overflow,
            "checked setting ignored");
        var signed = cached.Update(Compile(source.Replace("ulong", "long").Replace("1UL", "1L")))
            .AnalyzeWords("C.Sub");
        Require(signed.Kind == WordKind.Int64 && signed.Evaluate<long>([0]).ReturnValue == -1, "signed edit");
        Require(cached.Update(Compile(source.Replace("1UL", "4294967297UL"))).AnalyzeWords("C.Sub")
            .Evaluate<ulong>([4294967297UL]).ReturnValue == 0, "high bits omitted from fingerprint");
        Require(!cached.Update(Compile(source.Replace("static ulong", "const decimal D = 1m; static ulong")))
            .AnalyzeWords("C.Sub").Complete, "synthesized initializer ignored");
        Require(cached.Update(basic, options: new(1)).AnalyzeWords("C.Sub").Reason == "Work limit", "work");
        Require(cached.Update(basic, options: new(TimeLimit: TimeSpan.Zero)).AnalyzeWords("C.Sub").Reason ==
            "Time limit", "time");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        try { cached.AnalyzeWords("C.Sub", stop.Token); throw new Exception("cached cancellation"); }
        catch (OperationCanceledException e) when (e.CancellationToken == stop.Token) { }
        try { wrap.Evaluate<long>([0]); throw new Exception("signed input mismatch"); }
        catch (ArgumentException) { }
        try { next.Evaluate<ulong>([1, 2], [3, 3]); throw new Exception("conflicting cell values"); }
        catch (ArgumentException) { }
        Console.WriteLine("Passed word composition, exceptional stores, rebinding and budget checks.");
    }
}
