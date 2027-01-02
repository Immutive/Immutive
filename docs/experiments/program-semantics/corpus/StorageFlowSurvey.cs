using System.Reflection.PortableExecutable;
using System.Reflection.Metadata;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageFlowSurvey
{
    internal static IEnumerable<(string Group, string Name, byte[] Bytes)> Images(byte[] math, string sdk) =>
        StorageCalibration.KnownImages(math, sdk)
            .Concat(StorageHoldout.Images(sdk))
            .Concat(StorageHoldout.Families(Path.GetFullPath(Path.Combine(sdk, "..", ".."))));

    internal static void Report(byte[] math, string sdk, bool trace, bool prepare)
    {
        const string key = "group\timage\ttoken\tlimit\twork\textra\treason\t";
        Console.WriteLine(key + (trace ? "prior\tproperty\tfield\tpath" : "read\twrite") +
            (prepare ? "\tkind\treceiver\tpreparation" : ""));
        foreach (var (group, image, bytes) in Images(math, sdk))
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var md = pe.GetMetadataReader();
            StorageCalibration.CheckImplementation(md, image);
            int[] tokens = StorageDemandScope.Select(md);
            bool stored = group is "http" or "vstest";
            foreach (int limit in trace ? new[] { 256, 2000 } : new[] { 256, 2000, 10_000_000 })
            {
                var session = stored ? null : new AnalysisSession(implementation: bytes);
                var cil = stored ? new StoredILSession(bytes) : null;
                StorageReceiverIndex? index = null;
                if (prepare)
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    long allocated = GC.GetAllocatedBytesForCurrentThread();
                    index = stored ? cil!.PrepareStorageReceivers() : session!.PrepareStorageReceivers();
                    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                    watch.Stop();
                    if (!index.Complete || index.Work < 1) throw new InvalidDataException(index.Reason);
                    Console.Error.WriteLine($"index\t{group}\t{image}\t{limit}\t{index.Work}\t{allocated}\t{watch.Elapsed.TotalMilliseconds:F4}");
                }
                foreach (int id in tokens)
                {
                    var s = stored ? cil!.AnalyzeLocalStorageEffects(id, new(limit)) :
                        session!.AnalyzeLocalStorageEffects(id, new(limit));
                    if (s.CodeModel != (stored ? StorageCodeModel.StoredIL : StorageCodeModel.ImplementationIL))
                        throw new InvalidDataException("Model");
                    string prefix = $"{group}\t{image}\t{id:X8}\t{limit}\t{s.Work}";
                    if (trace)
                    {
                        Trace(prefix, s, limit, index);
                        continue;
                    }
                    var flow = s.Complete ? s.AnalyzeBodyFlow(new(limit - (int)s.Work)) : null;
                    if ((s.Work + (flow?.Work ?? 0) > limit) != ((s.Reason ?? flow?.Reason) == "Work limit"))
                        throw new InvalidDataException("Budget");
                    string reason = s.Reason ?? flow?.Reason ?? "complete";
                    string read = "-", write = "-";
                    if (flow is { Complete: true })
                    {
                        var calls = s.Gaps.ToHashSet();
                        read = Describe(flow.Read, calls);
                        write = Describe(flow.Write, calls);
                    }
                    else if (flow != null && (flow.Read.NoAccessBeforeCall != Unknown ||
                        flow.Write.NoAccessBeforeCall != Unknown || flow.Read.NoAccessInBody != Unknown ||
                        flow.Write.NoAccessInBody != Unknown))
                        throw new InvalidDataException("Unfinished proof");
                    Console.WriteLine($"{prefix}\t{flow?.Work ?? 0}\t{reason}\t{read}\t{write}");
                }
            }
        }
    }

    private static void Trace(string prefix, StorageEffectSummary s, int limit, StorageReceiverIndex? index)
    {
        var remaining = new AnalysisOptions(limit - (int)s.Work);
        var old = s.Complete ? s.CheckFirstAccess(remaining).Witness : null;
        var original = s.Complete ? s.CheckFirstAccessAcrossCalls(remaining) : null;
        var result = index != null && s.Complete ? index.CheckFirstAccessAcrossCalls(s, remaining) : original;
        var hit = result?.Witness;
        if (index != null && original?.Witness is { } prior &&
            (hit == null || prior.Site != hit.Site || prior.Receiver != hit.Receiver ||
             prior.FieldToken != hit.FieldToken || prior.ElementIndex != hit.ElementIndex ||
             prior.ArrayParameter != hit.ArrayParameter || !prior.Arguments.SequenceEqual(hit.Arguments) ||
             !hit.Path.SequenceEqual(prior.Path) || original.Work != result!.Work))
            throw new InvalidDataException("Changed trace after preparation");
        string reason = s.Reason ?? result?.Reason ?? "found";
        long extra = result?.Work ?? 0;
        if ((s.Work + extra > limit) != (reason == "Work limit") ||
            (reason == "found") != (hit != null) ||
            result != null && (result.NoRead != (hit?.Site.Access == StorageAccess.Read ? Refuted : s.NoRead) ||
                              result.NoWrite != (hit?.Site.Access == StorageAccess.Write ? Refuted : s.NoWrite)))
            throw new InvalidDataException("Trace verdict or budget");
        if (old != null && (hit == null || old.Site != hit.Site || old.Receiver != hit.Receiver ||
            old.FieldToken != hit.FieldToken || old.ElementIndex != hit.ElementIndex ||
            old.ArrayParameter != hit.ArrayParameter || !old.Arguments.SequenceEqual(hit.Arguments) ||
            !hit.Path.SequenceEqual(old.InstructionOffsets.Select(pc => new StorageInstruction(s.DefinitionToken, pc)))))
            throw new InvalidDataException("Changed local witness");
        string property = "-", path = "-";
        if (hit != null)
        {
            if (hit.Version != s.Version || hit.CodeModel != s.CodeModel ||
                hit.Path[0] != new StorageInstruction(s.DefinitionToken, 0) ||
                hit.Path[^1] != new StorageInstruction(hit.Site.MethodToken, hit.Site.Offset))
                throw new InvalidDataException("Trace identity");
            property = hit.Site.Access == StorageAccess.Read ? "read" : "write";
            path = string.Join(",", hit.Path.Select(p => $"{p.MethodToken:X8}:{p.Offset}"));
        }
        string suffix = index == null ? "" : $"\t{hit?.Receiver?.Kind}\t{hit?.ReceiverType:X8}\t{index.Work}";
        Console.WriteLine($"{prefix}\t{extra}\t{reason}\t{(old == null ? 0 : 1)}\t{property}\t{hit?.FieldToken:X8}\t{path}{suffix}");
    }

    private static string Describe(StorageReturnCondition fact, HashSet<StorageGap> calls)
    {
        if (fact.NoAccessBeforeCall == Unknown && fact.NoAccessInBody == Unknown) return "?";
        var sites = fact.FirstReturns;
        if (fact.NoAccessBeforeCall != Proved || fact.NoAccessInBody != (sites.IsEmpty ? Proved : Unknown)
            || sites.Any(site => !calls.Contains(site)) || sites.Distinct().Count() != sites.Length)
            throw new InvalidDataException("Invalid return condition");
        return sites.IsEmpty ? "absent" :
            string.Join(",", sites.OrderBy(s => s.Offset).Select(s => $"{s.Offset}:{s.Kind}:{s.Operand:X8}"));
    }
}
