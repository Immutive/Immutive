using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

// Frozen at the previous full traversal with 2,000 units. Recompute each
// root at both limits. Expected declarations are never given to the lookup.
internal static class StorageDeclarations
{
    internal static void Run(string root, string path, bool deeper)
    {
        static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
        string pin = deeper ? "f79458f81f6f11180ef935747de16b0709e0dc69b7f4599937202c9e7a0254f7"
            : "cd51da1e53f85f9a3ab83ba70bdb6edc9a64a04500a5f1bf3961f1411730111c";
        if (Digest(File.ReadAllBytes(path)) != pin)
            throw new InvalidDataException("Different selection");
        var folder = Path.Combine(root, "shared/Microsoft.NETCore.App/10.0.16");
        var files = Directory.GetFiles(folder, "*.dll").Select(file => Path.GetFileName(file))
            .Where(n => n == "System.Collections.dll" || n.StartsWith("System.Collections.", StringComparison.Ordinal)
                || n.StartsWith("System.Text.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToDictionary(n => Path.GetFileNameWithoutExtension(n), n => File.ReadAllBytes(Path.Combine(folder, n)));
        string list = string.Concat(files.Select(f => $"{Digest(f.Value)}  {f.Key}.dll\n"));
        if (files.Count != 11 || Digest(Encoding.UTF8.GetBytes(list)) != "86eeed259ad6945002738a0e84847ac4b3a151411419af8f90a957f08f823f75")
            throw new InvalidDataException("Different runtime");
        if (deeper)
        {
            StorageResolution.Run(files, path);
            return;
        }
        Console.WriteLine("image\ttoken\tlimit\tcaller\toffset\toperand\tcandidate\tread\twrite\troot\tlookup\tbody\tjoin\tremaining\treason");
        var selected = File.ReadLines(path).Skip(1).Select(line => line.Split('\t')).Where(r =>
            r[2] == "2000" && r[3] == "full" && r[12].Contains(":ExternalCall:") && !r[12].Contains(',') &&
            (r[6] == "Unknown" && r[10] == "Proved" || r[7] == "Unknown" && r[11] == "Proved"));
        foreach (var group in selected.GroupBy(r => r[0]))
        foreach (int limit in new[] { 2000, 10_000_000 })
        {
            var session = new StoredILSession(files[group.Key]);
            foreach (var row in group)
            {
                var s = session.AnalyzeStorageEffects(Convert.ToInt32(row[1], 16), new(limit));
                var gap = s.Gaps.Single();
                if (row[12] != $"{gap.MethodToken:X8}:{gap.Offset}:{gap.Kind}:{gap.Operand:X8}" ||
                    s.Work != int.Parse(row[4]) || s.NoRead != Unknown || s.NoWrite != Unknown)
                    throw new InvalidDataException("Different root");
                long used = s.Work;
                var lookup = s.FindLocalTarget(gap, new(limit - (int)used));
                used += lookup.Work;
                var body = lookup.CandidateToken is int target ?
                    session.AnalyzeStorageEffects(target, new(limit - (int)used)) : null;
                used += body?.Work ?? 0;
                var join = body is { Complete: true } ? s.AssumingTargets(
                    new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>> { [gap] = [body] },
                    new(limit - (int)used)) : null;
                string reason = lookup.Reason ?? body?.Reason ?? join?.Reason ?? "complete";
                int? left = null;
                if (join is { Complete: true })
                {
                    if (join.NoRead != Unknown || join.NoWrite != Unknown || join.RequiredTargets.Count != 1 ||
                        join.RequiredTargets[gap].Single() != body || !join.RemainingGaps.ToHashSet().SetEquals(body!.Gaps))
                        throw new InvalidDataException("Missing coverage or contract");
                    left = join.RemainingGaps.Length;
                }
                else if (join != null && (join.NoReadWhenCovered != Unknown || join.NoWriteWhenCovered != Unknown))
                    throw new InvalidDataException("Partial join");
                string Classify(StorageAccess access, int col)
                {
                    if (row[col] != "Proved") return "-";
                    if (left == null) return reason == "Work limit" ? "budget" : "open";
                    bool candidate = body!.PossibleSites.Any(p => (p.Access & access) != 0);
                    var conditional = access == StorageAccess.Read ? join!.NoReadAssumingNoRemainingReads : join!.NoWriteAssumingNoRemainingWrites;
                    var covered = access == StorageAccess.Read ? join!.NoReadWhenCovered : join!.NoWriteWhenCovered;
                    if ((conditional == Proved) == candidate || (covered == Proved) != (!candidate && left == 0))
                        throw new InvalidDataException("Different conclusion");
                    return candidate ? "possible" : left == 0 ? "coverage" : "contract";
                }
                Console.WriteLine($"{row[0]}\t{row[1]}\t{limit}\t{gap.MethodToken:X8}\t{gap.Offset}\t{gap.Operand:X8}\t" +
                    $"{lookup.CandidateToken:X8}\t{Classify(StorageAccess.Read, 10)}\t{Classify(StorageAccess.Write, 11)}\t" +
                    $"{s.Work}\t{lookup.Work}\t{body?.Work}\t{join?.Work}\t{left}\t{reason}");
            }
        }
    }
}
