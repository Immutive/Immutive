using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

// Apply the single-candidate question to the existing 44 images.
// An unselected, incomplete or rejected entry still has a row.
internal static class StorageDeclarationSurvey
{
    internal static void Report(byte[] math, string sdk, string mathBytes)
    {
        const int limit = 2000;
        Console.WriteLine("group\timage\ttoken\tmodel\troot\tread\twrite\tcount\tcaller\toffset\toperand\tcandidate\tlookup\tbody\tjoin\tremaining\treason");
        foreach (var (group, name, bytes) in StorageFlowSurvey.Images(math, sdk))
        {
            if (name == "MathNet.Numerics")
            {
                // Only in the local working directory, for the independent PE check.
                using var output = File.Open(mathBytes, FileMode.CreateNew, FileAccess.Write);
                output.Write(bytes);
            }
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var md = pe.GetMetadataReader();
            StorageCalibration.CheckImplementation(md, name);
            var ids = StorageDemandScope.Select(md);
            bool stored = group is "http" or "vstest";
            var il = stored ? new StoredILSession(bytes) : null;
            var session = stored ? null : new AnalysisSession(implementation: bytes);
            StorageEffectSummary Query(int id, long used) => stored ?
                il!.AnalyzeStorageEffects(id, new(limit - (int)used)) :
                session!.AnalyzeStorageEffects(id, new(limit - (int)used));
            Console.Error.WriteLine($"image\t{group}\t{name}\t{ids.Length}");
            foreach (int id in ids)
            {
                var root = Query(id, 0);
                if (root.CodeModel != (stored ? StorageCodeModel.StoredIL : StorageCodeModel.ImplementationIL))
                    throw new InvalidDataException("Changed model");
                int? count = root.Complete ? root.Gaps.Length : null;
                StorageGap? site = null;
                StorageTargetLookup? lookup = null;
                StorageEffectSummary? body = null;
                StorageCase? join = null;
                int? remaining = null;
                long work = root.Work;
                if (count == 1 && root.Gaps[0].Kind == StorageGapKind.ExternalCall &&
                    (root.NoReadAssumingNoGapReads == Proved || root.NoWriteAssumingNoGapWrites == Proved))
                {
                    var gap = root.Gaps[0];
                    site = gap;
                    lookup = root.FindLocalTarget(gap, new(limit - (int)work));
                    work += lookup.Work;
                    if (lookup.CandidateToken is int target)
                    {
                        body = Query(target, work);
                        work += body.Work;
                        if (body.Complete)
                        {
                            join = root.AssumingTargets(new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>
                                { [gap] = [body] }, new(limit - (int)work));
                            work += join.Work;
                            if (join.Complete)
                            {
                                remaining = join.RemainingGaps.Length;
                                if (join.RequiredTargets.Count != 1 || join.RequiredTargets[gap].Single() != body ||
                                    join.NoRead != Unknown || join.NoWrite != Unknown ||
                                    !join.RemainingGaps.ToHashSet().SetEquals(body.Gaps))
                                    throw new InvalidDataException("Lost obligations");
                            }
                        }
                    }
                }
                string reason = root.Reason ?? lookup?.Reason ?? body?.Reason ?? join?.Reason ?? "complete";
                if ((work > limit) != (reason == "Work limit")) throw new InvalidDataException("Budget");

                string Answer(StorageAccess q)
                {
                    if (!root.Complete) return "incomplete";
                    bool read = q == StorageAccess.Read;
                    if ((read ? root.NoRead : root.NoWrite) == Proved) return "excluded";
                    if ((read ? root.NoReadAssumingNoGapReads : root.NoWriteAssumingNoGapWrites) != Proved)
                        return "site";
                    if (site == null) return "other";
                    if (remaining == null) return work > limit ? "budget" : "open";
                    bool possible = body!.PossibleSites.Any(x => (x.Access & q) != 0);
                    var condition = read ? join!.NoReadAssumingNoRemainingReads : join!.NoWriteAssumingNoRemainingWrites;
                    var covered = read ? join!.NoReadWhenCovered : join!.NoWriteWhenCovered;
                    if ((condition == Proved) == possible || (covered == Proved) != (!possible && remaining == 0))
                        throw new InvalidDataException("Wrong conditional answer");
                    return possible ? "possible" : remaining == 0 ? "coverage" : "contract";
                }
                Console.WriteLine($"{group}\t{name}\t{id:X8}\t{root.CodeModel}\t{root.Work}\t{Answer(StorageAccess.Read)}\t" +
                    $"{Answer(StorageAccess.Write)}\t{count}\t{site?.MethodToken:X8}\t{site?.Offset}\t{site?.Operand:X8}\t" +
                    $"{lookup?.CandidateToken:X8}\t{lookup?.Work}\t{body?.Work}\t{join?.Work}\t{remaining}\t{reason}");
            }
        }
    }
}
