using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageCompositionScope
{
    internal static void Report(string sdk, string[] paths)
    {
        var entries = new List<(string Image, int Token)>();
        HeapScope.Report(sdk, paths, bindings: true, instances: true, dispatch:
            (image, token, _, _, _, _, _) => entries.Add((image, token)));
        if (entries.Count != 2973 || entries.Distinct().Count() != entries.Count ||
            entries.Select(e => e.Image).Distinct().Count() != 7)
            throw new InvalidDataException("Review SDK instance selection");

        Console.WriteLine("image\ttoken\tlimit\tbaseline\tstatus\tread-absent\twrite-absent\tlinks\tremaining\twork\tns\tthread-bytes\texpand\tprojected-ns\tprojected-bytes");
        foreach (var group in entries.GroupBy(e => e.Image))
            Check(group.Key, group.Select(e => e.Token).ToArray(), File.ReadAllBytes(Path.Combine(sdk, group.Key)));
    }

    private static void Check(string image, int[] roots, byte[] bytes)
    {
        // A batch client can prepare a local summary once per definition.
        // Do not use the transitive analyzer to construct the graph.
        var local = new AnalysisSession(implementation: bytes);
        long start = Stopwatch.GetTimestamp(), allocated = GC.GetAllocatedBytesForCurrentThread();
        var facts = new Dictionary<int, StorageEffectSummary>();
        var pending = new Stack<int>(roots);
        var links = new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>();
        while (pending.TryPop(out int id))
        {
            if (facts.ContainsKey(id)) continue;
            var body = local.AnalyzeLocalStorageEffects(id);
            facts.Add(id, body);
            if (!body.Complete) continue;
            foreach (var gap in body.Gaps)
                if (gap.Kind == StorageGapKind.UnexpandedCall) pending.Push(gap.Operand);
        }
        foreach (var body in facts.Values)
            if (body.Complete)
                foreach (var gap in body.Gaps)
                    if (gap.Kind == StorageGapKind.UnexpandedCall && facts[gap.Operand].Complete)
                        links.Add(gap, [facts[gap.Operand]]);
        long prep = Nanos(start), prepBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (facts.Values.Any(s => !s.Complete)) throw new InvalidDataException("Incomplete local graph");
        Console.Error.WriteLine($"prepare\t{image}\t{facts.Count}\t{links.Count}\t{facts.Values.Count(s => !s.Complete)}" +
            $"\t{facts.Values.Sum(s => s.Work)}\t{prep}\t{prepBytes}");

        var reference = new AnalysisSession(implementation: bytes);
        using var pe = new PEReader(new MemoryStream(bytes, writable: false));
        var md = pe.GetMetadataReader();
        var uses = new List<(StorageGap Gap, StorageAccess Access)>();
        int questions = 0, finalOrSealed = 0, localSpecs = 0;
        // These two metadata tests characterize the remaining questions.
        // Neither is a proof of binding or of an implementation's effects.
        bool FinalOrSealed(StorageGap gap)
        {
            if (gap.Kind != StorageGapKind.VirtualCall) return false;
            var method = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(gap.Operand));
            return method.Attributes.HasFlag(MethodAttributes.Final) ||
                md.GetTypeDefinition(method.GetDeclaringType()).Attributes.HasFlag(TypeAttributes.Sealed);
        }
        bool LocalSpec(StorageGap gap) => gap.Kind == StorageGapKind.ExternalCall &&
            MetadataTokens.EntityHandle(gap.Operand) is { Kind: HandleKind.MethodSpecification } spec &&
            md.GetMethodSpecification((MethodSpecificationHandle)spec).Method.Kind == HandleKind.MethodDefinition;

        AnalysisOptions[] budgets = [new(256), AnalysisOptions.Offline];
        bool projectedFirst = false;
        foreach (int id in roots)
        {
            projectedFirst = !projectedFirst;
            var original = reference.AnalyzeStorageEffects(id);
            if (original.Complete && !original.Gaps.IsEmpty)
            {
                void Question(StorageAccess access, Verdict sufficient)
                {
                    if (sufficient != Proved) return;
                    questions++;
                    if (original.Gaps.All(FinalOrSealed)) finalOrSealed++;
                    if (original.Gaps.Any(LocalSpec)) localSpecs++;
                    foreach (var gap in original.Gaps) uses.Add((gap, access));
                }
                Question(StorageAccess.Read, original.NoReadAssumingNoGapReads);
                Question(StorageAccess.Write, original.NoWriteAssumingNoGapWrites);
            }

            StorageCase? small = null;
            var root = facts[id];
            foreach (var budget in budgets)
            {
                var projected = projectedFirst ? Project(root, links, budget) : default;
                allocated = GC.GetAllocatedBytesForCurrentThread();
                start = Stopwatch.GetTimestamp();
                var result = root.ComposeTargets(links, budget);
                long ns = Nanos(start), used = GC.GetAllocatedBytesForCurrentThread() - allocated;
                if (!projectedFirst) projected = Project(root, links, budget);
                if (projected.Read != result.NoRead || projected.Write != result.NoWrite)
                    throw new InvalidDataException($"Unsafe direct-call shortcut at {id:X8}");
                if (!result.Complete && (result.NoRead != Unknown || result.NoWrite != Unknown ||
                    result.NoReadAssumingNoRemainingReads != Unknown || result.NoWriteAssumingNoRemainingWrites != Unknown) ||
                    result.NoReadWhenCovered != result.NoRead || result.NoWriteWhenCovered != result.NoWrite)
                    throw new InvalidDataException($"Unexpected coverage at {id:X8}");
                if (small?.Complete == true && (!result.Complete || result.NoRead != small.NoRead ||
                    result.NoWrite != small.NoWrite || !SameGaps(small.RemainingGaps, result.RemainingGaps)))
                    throw new InvalidDataException($"Budget disagreement at {id:X8}");
                small ??= result;
                if (result.Complete && original.Complete &&
                    (result.NoRead != original.NoRead || result.NoWrite != original.NoWrite ||
                    result.NoReadAssumingNoRemainingReads != original.NoReadAssumingNoGapReads ||
                    result.NoWriteAssumingNoRemainingWrites != original.NoWriteAssumingNoGapWrites ||
                    !SameGaps(original.Gaps, result.RemainingGaps)))
                    throw new InvalidDataException($"Closure disagreement at {id:X8}");
                Console.WriteLine($"{image}\t{id:X8}\t{budget.WorkLimit}\t{original.Reason ?? "complete"}\t" +
                    $"{result.Reason ?? "complete"}\t{result.NoRead}\t{result.NoWrite}\t" +
                    $"{(result.Complete ? result.RequiredTargets.Count : -1)}\t{(result.Complete ? result.RemainingGaps.Length : -1)}" +
                    $"\t{result.Work}\t{ns}\t{used}\t{projected.Expand}\t{projected.Ns}\t{projected.Bytes}");
            }
        }
        Console.Error.WriteLine($"requirements\t{image}\t{questions}\t{uses.Count}\t{uses.Distinct().Count()}\t" +
            $"{uses.Select(t => t.Gap).Distinct().Count()}\t{finalOrSealed}\t{localSpecs}");
    }

    // A consumer asking only for both whole-execution verdicts. Direct
    // bindings cannot remove an opaque transfer or an access in the caller.
    // This rule does not preserve positions or conditional guarantees.
    private static (Verdict Read, Verdict Write, bool Expand, long Ns, long Bytes) Project(
        StorageEffectSummary root, Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>> links,
        AnalysisOptions options)
    {
        long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
        bool expand = !root.Gaps.IsEmpty && (root.NoReadInBody == Proved || root.NoWriteInBody == Proved) &&
            root.Gaps.All(gap => gap.Kind == StorageGapKind.UnexpandedCall);
        var linked = expand ? root.ComposeTargets(links, options) : null;
        return (linked?.NoRead ?? root.NoRead, linked?.NoWrite ?? root.NoWrite, expand, Nanos(start),
            GC.GetAllocatedBytesForCurrentThread() - allocated);
    }

    private static bool SameGaps(ImmutableArray<StorageGap> first, ImmutableArray<StorageGap> second) =>
        first.Length == second.Length && first.ToHashSet().SetEquals(second);

    private static long Nanos(long start) => (long)((Stopwatch.GetTimestamp() - start) * (1e9 / Stopwatch.Frequency));
}
