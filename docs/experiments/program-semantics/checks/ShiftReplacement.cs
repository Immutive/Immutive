using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class ShiftReplacement
{
    private static readonly AnalysisSession Source = new(CSharpCompilation.Create("Join",
        [CSharpSyntaxTree.ParseText("""
            static class C
            {
                static int Add(int low, int high) => unchecked((low - 0xdc00) + (((high - 0xd800) << 10) + 0x10000));
                static int Sum(int x, int y) => unchecked(x + y);
                static int Either(int x, int y) => y | x;
                static int Different(int x, int y) => y | (x + 1);
                static int Safe(int x, int y) => (x & y) == 0 ? x | y : 0;
                static int SafeSum(int x, int y) => (x & y) == 0 ? unchecked(y + x) : 0;
                static int Signed(int x, int y) => checked(x + y);
                static int Store(ref int x, ref int y) { x = x | y; return 0; }
                static int Write(ref int x, ref int y) { x = unchecked(x + y); return 0; }
                static int AliasOr(ref int x, ref int y) { int p = y; x = 0; y = 1; return x | p; }
                static int AliasSum(ref int x, ref int y) { int p = y; x = 0; y = 1; return unchecked(x + p); }
                static int GuardOr(int x, int y) => (y & 1) == 0 ? (x & 1) | (y & 1) : 0;
                static int GuardSum(int x, int y) => (y & 1) == 0 ? (x & 1) + (y & 1) : 0;
                static int Left(int x, int n) => x << (n >>> 27);
                static int Arithmetic(int x, int n) => x >> (n >> 27);
                static int Logical(int x, int n) => x >>> (n >>> 27);
                static int LeftMasked(int x, int n) => x << ((n >> 27) & 31);
                static int ArithmeticMasked(int x, int n) => x >> (31 & (n >>> 27));
                static int LogicalMasked(int x, int n) => x >>> ((n >> 27) & 31);
            }
            """)], [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));

    private static WordSummary Read(string name)
    {
        var summary = Source.AnalyzeWords("C." + name);
        if (!summary.Complete) throw new Exception($"{name} failed: {summary.Reason}");
        return summary;
    }

    internal static void Check()
    {
        var sum = Read("Sum");
        var either = Read("Either");
        WordDomain sign = new([new(0, uint.MaxValue, 1u << 31), new(1, uint.MaxValue, 1u << 31)]);
        WordDomain zeros = new([new(0, uint.MaxValue, 0), new(1, uint.MaxValue, 0)]);
        var guarded = Read("Safe");
        var store = Read("Store");
        var write = Read("Write");
        if (either.Compare(sum, domain: sign).Verdict != Verdict.Refuted ||
            sum.Compare(Read("Different"), domain: zeros).Verdict != Verdict.Refuted ||
            Read("Signed").Compare(either, Observe.Exception, sign).Verdict != Verdict.Refuted ||
            guarded.Compare(Read("SafeSum")).Verdict != Verdict.Proved ||
            guarded.SubstitutionCondition(Read("SafeSum"), 0).Count != 1UL << 32 ||
            sum.SubstitutionCondition(either, 0).Count != 1 ||
            !either.SubstitutionCondition(sum, 1).Accepts(0) ||
            store.SubstitutionCondition(write, 1, Observe.ExternalState).Count != 1 ||
            store.SubstitutionCondition(write, 1, Observe.Return).Count != 1UL << 32)
            throw new Exception("Incorrect observation, joint guard, alias or carry");
        // A guard and a conflict may each be satisfiable, but never
        // for the same y. Keep the same witness until both have been tested.
        if (Read("GuardOr").SubstitutionCondition(Read("GuardSum"), 0).Count != 1UL << 32)
            throw new Exception("Projection lost the path guard");
        for (int i = 0; i < 2; i++)
        {
            // Only aliased calls differ. Each parameter must refer to
            // the same initial cell when projecting that partition.
            var rule = Read("AliasOr").SubstitutionCondition(Read("AliasSum"), i);
            if (rule.Count != 1UL << 31 || !rule.Accepts(-2) || rule.Accepts(1))
                throw new Exception("Projection lost the alias representative");
        }
        foreach (string method in new[] { "Left", "Arithmetic", "Logical" })
        {
            var s = Read(method);
            if (s.Compare(Read(method + "Masked")).Verdict != Verdict.Proved)
                throw new Exception($"High selector order: {method}");
        }
    }

    internal static void Xml(string roslyn)
    {
        const string method = "Microsoft.CodeAnalysis.XmlCharType.CombineSurrogateChar(int,int)";
        var implementation = new AnalysisSession(implementation: File.ReadAllBytes(roslyn));
        var actual = implementation.AnalyzeWordsAfterInitialization(method);
        var sum = Read("Add");
        var unconditional = actual.Compare(sum);
        var masked = actual.Compare(sum, domain: new([new(0, 0xfffffc00, 0xdc00)]));
        var low = actual.SubstitutionCondition(sum, 0);
        var high = sum.SubstitutionCondition(actual, 1);
        if (actual.RequiredInitialization is not { } premise || implementation.AnalyzeWords(method).Complete ||
            unconditional is not { Verdict: Verdict.Refuted, Counterexample: { } w } ||
            w.Replay<int>(sum).ReturnValue == w.Replay<int>(actual).ReturnValue ||
            masked.Verdict != Verdict.Proved || low.Count != 1024 || high.Count != 1024 ||
            new[] { low.Evidence, high.Evidence, masked.Evidence, unconditional.Evidence }.Any(e =>
                !e.RequiredInitializations.SequenceEqual([premise])))
            throw new Exception($"Invalid UTF-16 replacement: {actual.Reason} {low.Reason} {high.Reason}");
        // The low displacement fits 10 bits, or the displaced high part
        // vanishes modulo 2^32. Counts plus membership prove exact sets.
        for (int i = 0; i < 1024; i++)
            if (!low.Accepts(0xdc00 + i) || !high.Accepts(0xd7c0 + (i << 22)))
                throw new Exception("Wrong projected values");
        Console.WriteLine($"XML overlap: {low.Count} low, {high.Count} high, " +
            $"work {low.Evidence.Work}/{high.Evidence.Work}/{unconditional.Evidence.Work}/{masked.Evidence.Work}");
    }
}
