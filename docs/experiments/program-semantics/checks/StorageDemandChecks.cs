using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageDemandChecks
{
    private const string Code = """
        class C
        {
            static int value;
            public virtual int M() => 0;
            static int Constant() => 7;
            static int Direct() => Constant();
            static int Load() => value;
            static int Store(int n) { value = n; return checked(n + 1); }
            static int WriteOnly(int n) { value = n; return Constant(); }
            static int Loop(int n) => n <= 0 ? value : Loop(n - 1);
            static int Both(int n) { value++; return n <= 0 ? Constant() : Both(n - 1); }
            static int Branch(int n) { if (n == 0) return value; value = n; return Constant(); }
            static int Open(C c, int n) => Store(n) + c.M() + Load();
            static int Through(C c, int n) => Open(c, n);
            static int Back(C c, int n) { c.M(); return n <= 0 ? 0 : Back(c, n - 1); }
            int Again(int n) { value = n; int m = M(); return n <= 0 ? m : Again(n - 1) + Again(n - 1); }
            int Twice() => value + Store(0) + M() + Store(1);
            int Between() { value = Constant(); return M(); }
        }
        """;

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
            Check(level);
    }

    private static void Check(OptimizationLevel level)
    {
        var compilation = CSharpCompilation.Create("Demand", [CSharpSyntaxTree.ParseText(Code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level));
        using var stream = new MemoryStream();
        Require(compilation.Emit(stream).Success, "compile demand fixture");
        byte[] bytes = stream.ToArray();
        using var pe = new PEReader(new MemoryStream(bytes));
        var md = pe.GetMetadataReader();
        int Id(string method) => MetadataTokens.GetToken(md.MethodDefinitions.Single(h =>
            md.StringComparer.Equals(md.GetMethodDefinition(h).Name, method)));
        var session = new AnalysisSession(implementation: bytes);
        var examples = new (string Name, Verdict Read, Verdict Write, string[] Cuts)[]
        {
            ("Direct", Proved, Proved, []), ("WriteOnly", Proved, Unknown, []),
            ("Loop", Unknown, Proved, []), ("Both", Unknown, Unknown, ["Both", "Constant"]),
            ("Branch", Unknown, Unknown, ["Constant"]), ("Open", Unknown, Unknown, ["Store", "Load"]),
            ("Again", Unknown, Unknown, ["Again", "Again"]), ("Twice", Unknown, Unknown, ["Store", "Store"]),
            ("Between", Unknown, Unknown, ["Constant"]),
            ("Through", Unknown, Unknown, ["Store", "Load"]), ("Back", Unknown, Unknown, ["Back"])
        };
        foreach (var (name, read, write, targets) in examples)
        {
            string key = $"{level} {name}";
            int id = Id(name);
            var demand = session.AnalyzeStorageAbsence(id);
            var full = session.AnalyzeStorageEffects(id);
            Require(demand.Complete && full.Complete && (demand.NoRead, demand.NoWrite) == (read, write) &&
                (full.NoRead, full.NoWrite) == (read, write), key);
            var cuts = demand.Gaps.Where(g => g.Kind == StorageGapKind.UnexpandedCall).ToArray();
            Require(demand.Work + cuts.Length <= full.Work, "cost of retaining cuts in " + key);
            Require(cuts.Select(g => g.Operand).Order().SequenceEqual(targets.Select(Id).Order()) &&
                cuts.All(g => g.MethodToken == (name == "Through" ? Id("Open") : id)), "wrong cut in " + key);

            // Even at the exact boundary a second local pass would lose a valid guarantee.
            for (int limit = 0; limit <= Math.Max(full.Work, demand.Work); limit++)
            {
                var a = session.AnalyzeStorageEffects(id, new(limit));
                var b = session.AnalyzeStorageAbsence(id, new(limit));
                Require((a.NoRead, a.NoWrite) == (b.NoRead, b.NoWrite) &&
                    a.Complete == (limit >= full.Work) && b.Complete == (limit >= demand.Work),
                    $"{key} at {limit}");
                if (a.Complete)
                    Require(b.Complete && a.NoReadInBody == b.NoReadInBody && a.NoWriteInBody == b.NoWriteInBody,
                        $"lost direct evidence in {key} at {limit}");
            }
            if (name == "Direct")
            {
                var cold = new AnalysisSession(implementation: bytes);
                int budget = checked((int)full.Work);
                int first = checked((int)cold.AnalyzeLocalStorageEffects(id).Work);
                Require(first > 0 && first < budget && !cold.AnalyzeStorageEffects(id, new(budget - first)).Complete &&
                    cold.AnalyzeStorageAbsence(id, new(budget)) is { NoRead: Proved, NoWrite: Proved },
                    "two passes should fail where a single pass fits");
            }
            if (name == "Back")
            {
                // One retained location replaces one push/pop on the cycle.
                Require(demand.Work + 1 == full.Work && demand.Gaps is
                    [{ Kind: StorageGapKind.VirtualCall }, { Kind: StorageGapKind.UnexpandedCall }],
                    "back edge must fit at the old boundary");
            }
            if (name == "Between")
            {
                // The write follows a direct call but precedes the first opaque transfer.
                Require(full.NoWriteBeforeGap == Unknown && demand.NoWriteBeforeGap == Proved &&
                    demand.NoWriteInBody == Unknown && demand.NoWriteAssumingNoGapWrites == Unknown &&
                    demand.PossibleSites.SequenceEqual(full.PossibleSites), "first transfer in " + key);
            }
            if (name is "Open" or "Through")
            {
                // Store(MaxValue) writes and throws before M. Load follows M on normal return.
                var cold = new AnalysisSession(implementation: bytes);
                int known = name == "Open" ? 1 : 2;
                Require(full is { NoWriteBeforeGap: Unknown, NoReadBeforeGap: Proved,
                    NoWriteAssumingNoGapWrites: Unknown, NoReadAssumingNoGapReads: Unknown } &&
                    demand is { NoWriteBeforeGap: Proved, NoReadBeforeGap: Proved,
                    NoWriteAssumingNoGapWrites: Proved, NoReadAssumingNoGapReads: Proved } &&
                    full.Gaps is [{ Kind: StorageGapKind.VirtualCall }] && demand.Work < full.Work &&
                    demand.PossibleSites.IsEmpty && full.PossibleSites.Length == 2 &&
                    cold.AnalyzeStorageAbsence(id, new((int)demand.Work)).Complete &&
                    cold.RetainedStorageBodies == known && cold.AnalyzeStorageEffects(id).ReusedBodies == known &&
                    !session.AnalyzeStorageEffects(id, new((int)demand.Work)).Complete, "scope difference in " + key);
            }
            var map = cuts.ToDictionary(g => g, g => ImmutableArray.Create(session.AnalyzeStorageEffects(g.Operand)));
            if (name is "Again" or "Twice")
            {
                var body = name == "Again" ? (Proved, Unknown) : (Unknown, Proved);
                var answer = name == "Again" ? (Unknown, Refuted) : (Refuted, Unknown);
                var first = full.CheckFirstAccess();
                int total = checked((int)(full.Work + first.Work));
                var reduced = new AnalysisSession(implementation: bytes).AnalyzeStorageAbsence(id, new(total));
                Require(reduced.Complete && reduced.Work <= full.Work &&
                    (full.NoReadInBody, full.NoWriteInBody) == body &&
                    (reduced.NoReadInBody, reduced.NoWriteInBody) == body &&
                    (reduced.NoReadBeforeGap, reduced.NoWriteBeforeGap) == body &&
                    (full.NoReadBeforeGap, full.NoWriteBeforeGap) == (body.Item1, Unknown), "scope in " + key);
                var kept = reduced.CheckFirstAccess(new(checked(total - (int)reduced.Work)));
                Require((first.NoRead, first.NoWrite) == answer && (kept.NoRead, kept.NoWrite) == answer &&
                    reduced.Work + kept.Work <= total && first.Witness is { } a && kept.Witness is { } b &&
                    a.Site == b.Site && a.InstructionOffsets.SequenceEqual(b.InstructionOffsets), "witness in " + key);

                // Even the same direct target must be covered independently at each offset.
                var one = demand.ComposeTargets(new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>
                    { [cuts[0]] = map[cuts[0]] });
                Require(cuts[0].Offset != cuts[1].Offset && full.Gaps is [{ Kind: StorageGapKind.VirtualCall }] &&
                    one.Complete && one.RequiredTargets.Count == 1 && one.RemainingGaps.Length == 2 &&
                    one.RemainingGaps.Contains(cuts[1]) && one.RemainingGaps.Contains(full.Gaps[0]) &&
                    one.NoWriteAssumingNoRemainingWrites == Unknown, "one direct target site in " + key);
            }
            var joined = demand.ComposeTargets(map);
            Require(joined.Complete && joined.RemainingGaps.ToHashSet().SetEquals(full.Gaps) &&
                (joined.NoRead, joined.NoWrite) == (read, write) &&
                joined.NoReadAssumingNoRemainingReads == full.NoReadAssumingNoGapReads &&
                joined.NoWriteAssumingNoRemainingWrites == full.NoWriteAssumingNoGapWrites,
                "direct recomposition in " + key);
        }
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }
}
