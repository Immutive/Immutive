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

    internal static void Report(byte[] math, string sdk)
    {
        Console.WriteLine("group\timage\ttoken\tlimit\twork\textra\treason\tread\twrite");
        foreach (var (group, image, bytes) in Images(math, sdk))
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var md = pe.GetMetadataReader();
            StorageCalibration.CheckImplementation(md, image);
            int[] tokens = StorageDemandScope.Select(md);
            bool stored = group is "http" or "vstest";
            foreach (int limit in new[] { 256, 2000, 10_000_000 })
            {
                var session = stored ? null : new AnalysisSession(implementation: bytes);
                var cil = stored ? new StoredILSession(bytes) : null;
                foreach (int id in tokens)
                {
                    var s = stored ? cil!.AnalyzeLocalStorageEffects(id, new(limit)) :
                        session!.AnalyzeLocalStorageEffects(id, new(limit));
                    var flow = s.Complete ? s.AnalyzeBodyFlow(new(limit - (int)s.Work)) : null;
                    if (s.CodeModel != (stored ? StorageCodeModel.StoredIL : StorageCodeModel.ImplementationIL) ||
                        (s.Work + (flow?.Work ?? 0) > limit) != ((s.Reason ?? flow?.Reason) == "Work limit"))
                        throw new InvalidDataException("Model or budget");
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
                    Console.WriteLine($"{group}\t{image}\t{id:X8}\t{limit}\t{s.Work}\t{flow?.Work ?? 0}\t{reason}\t{read}\t{write}");
                }
            }
        }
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
