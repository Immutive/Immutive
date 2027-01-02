using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using static Immutive.SemanticsAnalysis.StorageGapKind;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageBodyFlowChecks
{
    private const string Code = """
        static class Flow
        {
            static int value;
            static int Step() => 1;
            static int Split(bool take)
            {
                if (take) return Step() + value;
                value = Step();
                return 0;
            }
            static int Chain(Cell c, bool skip)
            {
                if (skip) return c.Open();
                value = Step() + c.Open() + c.Load();
                return value;
            }
            static int Many(Cell c, int n)
            {
                switch (n)
                {
                    case 0: return 10;
                    case 1: return c.Open() + value;
                    case 2: return 20;
                    case 3: return c.Load() + value;
                    case 4: throw null;
                    default: return System.Math.Abs(n) + value;
                }
            }
            static int Cycle(Cell c, int n)
            {
                while (n-- > 0) Step();
                return c.Open() + value;
            }
            static void Back() { while (Step() > 0) value++; }
            static int Again(int n) => n <= 0 ? 0 : Again(n - 1) + value;
            static int Fail() => throw null;
            static int Impossible() => Fail() + value;
            static int Construct() => new Pair(1).X;
            static string Generic<T>(T arg) => arg.ToString();
            static int Filter(Cell c)
            {
                try { return c.Open(); }
                catch (System.Exception) when (value > 0) { return 0; }
            }
            static int Outer(Cell c) => Filter(c) + value;
        }
        """;

    internal static void Run()
    {
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
            Check(level);
    }

    private static void Check(OptimizationLevel level)
    {
        var bytes = StorageInputs.Emit(StorageInputs.Code + Environment.NewLine + Code, level);
        using var pe = new PEReader(new MemoryStream(bytes));
        var md = pe.GetMetadataReader();
        int Id(string name) => MetadataTokens.GetToken(md.MethodDefinitions.Single(h =>
            md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name)));
        var session = new AnalysisSession(implementation: bytes);
        var stored = new StoredILSession(bytes);
        const StorageGapKind direct = UnexpandedCall;

        // Positions in increasing IL offset. Null marks a candidate before any call.
        // Empty excludes the access throughout this activation, even after calls.
        void Expect(string name, int[]? read, int[]? write, params StorageGapKind[] kinds)
        {
            string key = $"{level} {name}";
            int id = Id(name);
            var local = session.AnalyzeLocalStorageEffects(id);
            var calls = local.Gaps.OrderBy(g => g.Offset).ToArray();
            Require(calls.Select(g => g.Kind).Order().SequenceEqual(kinds.Order()), "transfers in " + key);
            if (name == "Split")
                Require(calls[0].Operand == calls[1].Operand && calls[0].Offset != calls[1].Offset, key);
            void Verify(StorageEffectSummary summary)
            {
                var retained = (session.RetainedStorageBodies, stored.RetainedStorageBodies);
                var flow = summary.AnalyzeBodyFlow();
                Require(flow.Complete && flow.Reason == null && ReferenceEquals(flow.Subject, summary) &&
                    flow.Work > 0 && retained == (session.RetainedStorageBodies, stored.RetainedStorageBodies),
                    flow.Reason ?? key);
                CheckAccess(flow.Read.NoAccessBeforeCall, flow.Read.NoAccessInBody,
                    () => flow.Read.FirstReturns, read, calls, key + " read");
                CheckAccess(flow.Write.NoAccessBeforeCall, flow.Write.NoAccessInBody,
                    () => flow.Write.FirstReturns, write, calls, key + " write");
                int cost = checked((int)flow.Work);
                Failed(summary.AnalyzeBodyFlow(new(cost - 1)), key);
                var retry = summary.AnalyzeBodyFlow(new(cost));
                Require(retry.Complete && retry.Work == cost, "retry in " + key);
            }
            Verify(local);
            Verify(session.AnalyzeStorageEffects(id));
            Verify(session.AnalyzeStorageAbsence(id));
            Verify(stored.AnalyzeStorageEffects(id));
        }

        Expect("Invoke", [], [], direct);
        Expect("Copy", [], [], direct);
        Expect("ReadFirst", null, [0], VirtualCall);
        Expect("WriteFirst", [0], null, VirtualCall);
        Expect("Bypass", null, null, VirtualCall);
        Expect("Split", [0], [1], direct, direct);
        Expect("Chain", [1], [1], VirtualCall, direct, VirtualCall, direct);
        Expect("Many", [0, 1, 2], [], VirtualCall, direct, ExternalCall);
        Expect("Cycle", [0, 1], [], direct, VirtualCall);
        Expect("Back", [0], [0], direct);
        Expect("Again", [0], [], direct);
        Expect("Impossible", [0], [], direct); // No assumption that Fail actually returns.
        Expect("Construct", [0], [], direct);
        Expect("Generic", null, null, ConstrainedCall);
        Expect("Outer", [0], [], direct); // Exception regions belong to Filter alone.
        foreach (string name in new[] { "Filter", "Handler" })
        {
            var subject = session.AnalyzeStorageEffects(Id(name));
            Require(subject.Complete, name);
            Failed(subject.AnalyzeBodyFlow(), name);
        }
        Failed(session.AnalyzeStorageEffects(Id("Chain"), new(0)).AnalyzeBodyFlow(), "incomplete subject");
        int chain = Id("Chain");
        var saved = session.AnalyzeStorageEffects(chain);
        var reused = session.Update(implementation: bytes).AnalyzeStorageEffects(chain);
        var first = saved.AnalyzeBodyFlow();
        Array.Clear(bytes);
        try
        {
            saved.AnalyzeBodyFlow(cancellationToken: new CancellationToken(true));
            throw new InvalidDataException("Cancelled flow returned");
        }
        catch (OperationCanceledException) { }
        var after = reused.AnalyzeBodyFlow();
        Require(reused.ScannedBodies == 0 && reused.ReusedBodies > 0 && after.Complete &&
            first.Work == after.Work && after.Read.FirstReturns.SequenceEqual(first.Read.FirstReturns) &&
            saved.AnalyzeBodyFlow().Write.FirstReturns.SequenceEqual(first.Write.FirstReturns),
            "retained snapshot and cancelled retry");
    }

    private static void Failed(StorageBodyFlow flow, string key)
    {
        Require(!flow.Complete && flow.Reason != null, key);
        CheckAccess(flow.Read.NoAccessBeforeCall, flow.Read.NoAccessInBody, () => flow.Read.FirstReturns, null, [], key);
        CheckAccess(flow.Write.NoAccessBeforeCall, flow.Write.NoAccessInBody, () => flow.Write.FirstReturns, null, [], key);
    }

    private static void CheckAccess(Verdict before, Verdict body, Func<ImmutableArray<StorageGap>> get,
        int[]? expected, StorageGap[] calls, string key)
    {
        if (expected == null)
        {
            Require(before == Unknown && body == Unknown, key);
            try { _ = get(); }
            catch (InvalidOperationException) { return; }
            throw new InvalidDataException("Published an unsupported return condition in " + key);
        }
        Require(before == Proved && body == (expected.Length == 0 ? Proved : Unknown) &&
            get().OrderBy(g => g.Offset).SequenceEqual(expected.Select(i => calls[i])), key);
    }

    private static void Require(bool ok, string key)
    {
        if (!ok) throw new InvalidDataException("Storage body flow " + key);
    }
}
