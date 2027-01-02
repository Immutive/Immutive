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

    internal static void Report(byte[] math, string sdk, bool trace)
    {
        const string key = "group\timage\ttoken\tlimit\twork\textra\treason\t";
        Console.WriteLine(key + (trace ? "prior\tproperty\tfield\tpath" : "read\twrite"));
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
                foreach (int id in tokens)
                {
                    var s = stored ? cil!.AnalyzeLocalStorageEffects(id, new(limit)) :
                        session!.AnalyzeLocalStorageEffects(id, new(limit));
                    if (s.CodeModel != (stored ? StorageCodeModel.StoredIL : StorageCodeModel.ImplementationIL))
                        throw new InvalidDataException("Model");
                    string prefix = $"{group}\t{image}\t{id:X8}\t{limit}\t{s.Work}";
                    if (trace)
                    {
                        Trace(prefix, s, limit);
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

    private static void Trace(string prefix, StorageEffectSummary s, int limit)
    {
        var remaining = new AnalysisOptions(limit - (int)s.Work);
        var old = s.Complete ? s.CheckFirstAccess(remaining).Witness : null;
        var result = s.Complete ? s.CheckFirstAccessAcrossCalls(remaining) : null;
        var hit = result?.Witness;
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
        Console.WriteLine($"{prefix}\t{extra}\t{reason}\t{(old == null ? 0 : 1)}\t{property}\t{hit?.FieldToken:X8}\t{path}");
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
