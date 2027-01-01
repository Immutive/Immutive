using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.WordEvent;

internal static class WordProofChecks
{
    // Witness predicates below use the mathematical boundary or the stated order of
    // effects directly. They do not evaluate another copy of the derived relation.
    private static void Finding(WordFinding f, Verdict expected, Func<WordWitness, bool>? valid = null)
    {
        if (f.Verdict != expected || (expected == Verdict.Unknown && string.IsNullOrWhiteSpace(f.Reason)) ||
            (expected == Verdict.Refuted ? f.Counterexample == null || !valid!(f.Counterexample) : f.Counterexample != null))
            throw new InvalidOperationException($"Expected {expected} and matching evidence, got {f}");
    }

    private static void Occurs(WordOccurrence o, Frequency expected, Func<WordWitness, bool>? occurs = null,
        Func<WordWitness, bool>? valid = null)
    {
        bool Matches(WordWitness? w, bool yes, bool required) => required
            ? w != null && (valid == null || valid(w)) && (occurs == null || occurs(w) == yes)
            : w == null;
        if (o.Frequency != expected || (expected == Frequency.Unknown && string.IsNullOrWhiteSpace(o.Reason)) ||
            !Matches(o.Example, true, expected is Frequency.May or Frequency.Must) ||
            !Matches(o.NonExample, false, expected is Frequency.May or Frequency.Never))
            throw new InvalidOperationException($"Expected {expected} and matching evidence, got {o}");
    }

    private static void Invalid(Action call)
    {
        try { call(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Expected invalid query to be rejected");
    }

    internal static void Run()
    {
        var kinds = new[] {
            ("int", WordKind.Int32, 0x80000000UL, (ulong)int.MaxValue),
            ("uint", WordKind.UInt32, 0UL, (ulong)uint.MaxValue),
            ("long", WordKind.Int64, 1UL << 63, (ulong)long.MaxValue),
            ("ulong", WordKind.UInt64, 0UL, ulong.MaxValue)
        };
        string code = "static class P {\n" + string.Join("\n", kinds.Select(k => $$"""
                static {{k.Item1}} Inc({{k.Item1}} x) => checked(x + 1);
                static {{k.Item1}} Dec({{k.Item1}} x) => checked(x - 1);
                static {{k.Item1}} Wrap({{k.Item1}} x) => unchecked(x + 1);
                static {{k.Item1}} Id({{k.Item1}} x) => x;
                static {{k.Item1}} Floor({{k.Item1}} x) { if (x < 1) return 0; return x; }
                """)) + """

                static uint Before(ref uint a, ref uint b) { a = 1; return checked(b + 1); }
                static uint After(ref uint a, ref uint b) { uint c = checked(b + 1); a = 1; return c; }
                static uint Left(ref uint a, ref uint b) => a ^ b;
                static uint Right(ref uint a, ref uint b) => b ^ a;
                static long Sign(long x) => x | -2L;
                static ulong Extend(ulong x) => x | 0xffffffffUL;
                static uint Sum(uint x, uint y) => checked(x + y);
                static uint Modular(uint x, uint y) => unchecked(~(~x - y));
                static uint Read(ref uint x) => x;
                static uint Store(ref uint x) { x = 0; return 0; }
                static uint Identity(uint x, ref uint y) => x;
                static uint Gate(uint x, ref uint y) { if ((x & 1) != 0) y = checked(y + 1); return x; }
                static uint Dead(uint x, ref uint y)
                {
                    if ((x & 1) == 0 && (x & 3) == 1) y = checked(y + 1);
                    return x;
                }
                static uint Unsupported(uint x) => 1 / x;
            }
            """;
        var compilation = CSharpCompilation.Create("Proof", [CSharpSyntaxTree.ParseText(code, path: "Proof.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        if (!result.Success) throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
        var session = new AnalysisSession(compilation);
        WordSummary Get(string name) => session.AnalyzeWords("P." + name);
        foreach (var (type, kind, min, max) in kinds)
        {
            ulong mask = min | max;
            bool Valid(WordWitness w) => w.Kind == kind && w.InputBits.Length == 1 && w.InputBits[0] <= mask;
            var inc = Get($"Inc({type})");
            var wrap = Get($"Wrap({type})");
            foreach (var (s, boundary) in new[] { (inc, max), (Get($"Dec({type})"), min) })
            {
                bool Edge(WordWitness w) => w.InputBits[0] == boundary;
                Occurs(s.Classify(Overflow), Frequency.May, Edge, Valid);
                Occurs(s.Classify(Overflow, new([new(0, mask, boundary)])), Frequency.Must, Edge, Valid);
            }
            WordDomain even = new([new(0, 1, 0)]);
            Occurs(inc.Classify(Overflow, even), Frequency.Never, valid: w => Valid(w) && (w.InputBits[0] & 1) == 0);
            Finding(inc.Compare(wrap, Observe.Return), Verdict.Refuted, w => Valid(w) && w.InputBits[0] == max);
            Finding(inc.Compare(wrap, Observe.Exception), Verdict.Refuted, w => Valid(w) && w.InputBits[0] == max);
            Finding(inc.Compare(wrap, Observe.ExternalState | Observe.Accesses), Verdict.Proved);
            Finding(inc.Compare(wrap, domain: even), Verdict.Proved);
            var floor = Get($"Floor({type})").Compare(Get($"Id({type})"));
            if (min == 0) Finding(floor, Verdict.Proved);
            else Finding(floor, Verdict.Refuted, w => Valid(w) && (w.InputBits[0] & min) != 0);
        }
        // A mismatch in just bit 63 must be visible even if all lower bits agree.
        WordDomain least = new([new(0, ulong.MaxValue, 1UL << 63)]);
        Finding(Get("Floor(long)").Compare(Get("Id(long)"), Observe.Return, least), Verdict.Refuted,
            w => w.Kind == WordKind.Int64 && w.InputBits is [0x8000000000000000UL]);

        const ulong all = uint.MaxValue;
        WordDomain alias = new([], [8, 8]), separate = new([], [8, 5]);
        var before = Get("Before");
        var after = Get("After");
        bool Pair(WordWitness w) => w.Kind == WordKind.UInt32 && w.InputBits.Length == 2 &&
            w.InputBits.All(x => x <= all) && w.Cells.Length == 2;
        bool Same(WordWitness w) => w.Cells[0] == w.Cells[1];
        Finding(before.Compare(after, Observe.Return | Observe.Exception, separate), Verdict.Proved);
        var stores = before.Compare(after, Observe.ExternalState, separate);
        Finding(stores, Verdict.Refuted,
            w => Pair(w) && !Same(w) && w.InputBits[1] == all && w.InputBits[0] != 1);
        if (stores.Observations != Observe.ExternalState || stores.Evidence.Subject != before ||
            stores.Evidence.Other != after || stores.Evidence.Domain != separate || stores.Evidence.Work <= 0)
            throw new InvalidOperationException("Missing comparison evidence");
        var witness = stores.Counterexample!;
        var early = witness.Replay<uint>(before);
        var late = witness.Replay<uint>(after);
        if (!early.Overflow || !late.Overflow || early.After[0] != 1 || late.After[0] != witness.InputBits[0])
            throw new InvalidOperationException("Counterexample lost a write before overflow");
        Invalid(() => witness.Replay<int>(before));
        Invalid(() => (witness with { InputBits = [1UL << 32, 0] }).Replay<uint>(before));
        Invalid(() => (witness with { InputBits = default }).Replay<uint>(before));
        Invalid(() => (witness with { Cells = default }).Replay<uint>(before));
        Finding(before.Compare(after, Observe.Return), Verdict.Refuted,
            w => Pair(w) && Same(w) && w.InputBits[0] == w.InputBits[1] && w.InputBits[0] != 1);
        Occurs(before.Classify(Overflow, alias), Frequency.Never);
        WordDomain secondMax = new([new(1, all, all)], [8, 8]);
        Occurs(after.Classify(Overflow, secondMax), Frequency.Must, valid:
            w => Pair(w) && Same(w) && w.InputBits.All(x => x == all));
        Occurs(after.Classify(ExternalWrite, secondMax), Frequency.Never);
        Occurs(before.Classify(ExternalWrite, secondMax), Frequency.Must);

        // Contradictory only when the two masks constrain the same storage.
        WordMask[] opposite = [new(0, 1, 0), new(1, 1, 1)];
        WordDomain empty = new([.. opposite], [6, 6]);
        Finding(before.Compare(after, domain: empty), Verdict.Unknown);
        Occurs(before.Classify(ExternalRead, empty), Frequency.Unknown);
        Occurs(before.Classify(ExternalRead, new([.. opposite])), Frequency.Must, valid:
            w => Pair(w) && !Same(w) && (w.InputBits[0] & 1) == 0 && (w.InputBits[1] & 1) == 1);
        Occurs(before.Classify(Overflow, new([new(1, 3, 2), new(1, 2, 0)])), Frequency.Unknown);
        Invalid(() => before.Compare(after, 0));
        Invalid(() => before.Classify((WordEvent)999));
        foreach (var bad in new WordDomain[] { new([], [8]), new([new(2, 1, 1)]),
            new([new(0, 1UL << 32, 0)]), new([new(1, 1, 2)]) })
        {
            Invalid(() => before.Compare(after, domain: bad));
            Invalid(() => before.Classify(Overflow, bad));
        }

        var left = Get("Left");
        var right = Get("Right");
        Finding(left.Compare(right, Observe.Return | Observe.ExternalState | Observe.Exception), Verdict.Proved);
        Finding(left.Compare(right, Observe.Accesses), Verdict.Refuted, w => Pair(w) && !Same(w));
        Finding(left.Compare(right, domain: alias), Verdict.Proved);
        var il = new AnalysisSession(implementation: image.ToArray());
        foreach (string method in new[] { "Left", "Sign", "Extend" })
            Finding(Get(method).Compare(il.AnalyzeWords("P." + method)), Verdict.Proved);
        var sum = Get("Sum");
        var modular = Get("Modular");
        var offline = new AnalysisOptions(2_000_000);
        Finding(sum.Compare(modular, options: offline), Verdict.Refuted,
            w => Pair(w) && w.InputBits[0] + w.InputBits[1] > all);
        const ulong high = 1UL << 31;
        WordDomain small = new([new(0, high, 0), new(1, high, 0)]);
        Finding(sum.Compare(modular, domain: small, options: offline), Verdict.Proved);
        WordDomain zero = new([new(0, all, 0)]);
        Finding(Get("Read").Compare(Get("Store"), Observe.Return | Observe.ExternalState, zero), Verdict.Proved);
        Finding(Get("Read").Compare(Get("Store"), Observe.Accesses, zero), Verdict.Refuted,
            w => w.Kind == WordKind.UInt32 && w.InputBits is [0]);

        var dead = Get("Dead");
        var gate = Get("Gate");
        Finding(dead.Compare(Get("Identity")), Verdict.Proved);
        foreach (var property in new[] { Overflow, ExternalRead, ExternalWrite })
        {
            Occurs(dead.Classify(property), Frequency.Never);
            Occurs(gate.Classify(property), Frequency.May, w => (w.InputBits[0] & 1) == 1 &&
                (property == ExternalRead || (w.InputBits[1] == all) == (property == Overflow)), Pair);
        }
        // Cell IDs have no effect on a by-value argument.
        Occurs(gate.Classify(ExternalWrite, new([new(0, all, 1), new(1, all, 0)], [5, 5])), Frequency.Must,
            valid: w => Pair(w) && w.InputBits is [1, 0]);
        Finding(Get("Inc(uint)").Compare(Get("Inc(int)")), Verdict.Unknown);
        Finding(Get("Read").Compare(Get("Inc(uint)")), Verdict.Unknown);
        Finding(Get("Unsupported").Compare(Get("Inc(uint)")), Verdict.Unknown);
        Occurs(Get("Unsupported").Classify(Overflow), Frequency.Unknown);
        Finding(before.Compare(after, options: new(1)), Verdict.Unknown);
        Occurs(gate.Classify(Overflow, options: new(1)), Frequency.Unknown);
        Occurs(gate.Classify(Overflow, options: new(TimeLimit: TimeSpan.Zero)), Frequency.Unknown);
        var canceled = new CancellationToken(true);
        try { before.Compare(after, token: canceled); throw new Exception("Compare ignored cancellation"); }
        catch (OperationCanceledException e) when (e.CancellationToken == canceled) { }
        try { gate.Classify(Overflow, token: canceled); throw new Exception("Classify ignored cancellation"); }
        catch (OperationCanceledException e) when (e.CancellationToken == canceled) { }
        Console.WriteLine("Passed conditional equivalence, frequency, counterexample and budget checks.");
    }
}
