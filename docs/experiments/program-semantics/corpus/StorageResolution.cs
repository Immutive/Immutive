using System.Collections.Immutable;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

// Follow only proposed declarations from an initially unresolved single
// position. Retain the original one-level condition in every outcome.
internal static class StorageResolution
{
    internal static void Run(Dictionary<string, byte[]> files, string path)
    {
        Console.WriteLine("image\ttoken\tlimit\tproperty\tfirst\twork\tlookups\tlinks\tbodies\treused\tsaved\tresult\tremaining\tstage");
        var selected = File.ReadLines(path).Skip(1).Select(line => line.Split('\t'))
            .Where(r => r[2] == "2000" && (r[7] == "contract" || r[8] == "contract"));
        foreach (var group in selected.GroupBy(r => r[0]))
        foreach (int limit in new[] { 2000, 10_000_000 })
        {
            var session = new StoredILSession(files[group.Key]);
            foreach (var row in group)
            {
                if (row[7] == "contract") Resolve(session, row, limit, StorageAccess.Read);
                if (row[8] == "contract") Resolve(session, row, limit, StorageAccess.Write);
            }
        }
    }

    private static void Resolve(StoredILSession session, string[] row, int limit, StorageAccess q)
    {
        long used = 0, saved = 0;
        AnalysisOptions Next() => new(limit - (int)used);
        var root = session.AnalyzeStorageEffects(Convert.ToInt32(row[1], 16), Next());
        used += root.Work;
        var firstGap = root.Gaps.Single();
        var lookup = root.FindLocalTarget(firstGap, Next());
        used += lookup.Work;
        if (lookup.CandidateToken != Convert.ToInt32(row[6], 16)) throw new InvalidDataException("Different candidate");
        var child = session.AnalyzeStorageEffects(lookup.CandidateToken.Value, Next());
        used += child.Work;
        var links = new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>> { [firstGap] = [child] };
        var first = root.AssumingTargets(links, Next());
        used += first.Work;
        long baseline = used;
        bool Conditional(StorageCase c) => (q == StorageAccess.Read ?
            c.NoReadAssumingNoRemainingReads : c.NoWriteAssumingNoRemainingWrites) == Proved;
        bool Covered(StorageCase c) => (q == StorageAccess.Read ? c.NoReadWhenCovered : c.NoWriteWhenCovered) == Proved;
        if (!first.Complete || first.RemainingGaps.Length != int.Parse(row[13]) || !Conditional(first) ||
            Covered(first) || used != row[9..13].Sum(long.Parse))
            throw new InvalidDataException("Different first layer");

        var bodies = new Dictionary<int, StorageEffectSummary> { [root.DefinitionToken] = root };
        var todo = new Queue<StorageEffectSummary>();
        if (bodies.TryAdd(child.DefinitionToken, child)) todo.Enqueue(child);
        var attempted = new HashSet<StorageGap> { firstGap };
        var pending = new Dictionary<StorageGap, string>();
        int lookups = 1, reused = 0;
        bool blocked = false;
        while (!blocked && todo.TryDequeue(out var node))
        {
            foreach (var gap in node.Gaps)
            {
                if (!attempted.Add(gap)) continue;
                if (gap.Kind != StorageGapKind.ExternalCall)
                {
                    pending[gap] = gap.Kind.ToString();
                    continue;
                }
                var suggestion = node.FindLocalTarget(gap, Next());
                used += suggestion.Work;
                lookups++;
                if (used > limit) { Row("budget", "lookup"); return; }
                if (suggestion.CandidateToken is not int token)
                {
                    pending[gap] = suggestion.Reason!;
                    continue;
                }
                if (!bodies.TryGetValue(token, out var body))
                {
                    body = session.AnalyzeStorageEffects(token, Next());
                    used += body.Work;
                    if (used > limit) { Row("budget", "body"); return; }
                    if (!body.Complete) throw new InvalidDataException(body.Reason);
                    bodies.Add(token, body);
                    todo.Enqueue(body);
                }
                else { reused++; saved += body.Work; }
                links.Add(gap, [body]);
                // A possible access suffices to stop this proof attempt.
                // It is never evidence of a concrete access.
                blocked = (q == StorageAccess.Read ? body.NoReadAssumingNoGapReads :
                    body.NoWriteAssumingNoGapWrites) != Proved;
                if (blocked) break;
            }
        }

        var joined = root.ComposeTargets(links, Next());
        used += joined.Work;
        if (used > limit)
        {
            if (joined.Complete || Conditional(joined) || Covered(joined)) throw new InvalidDataException("Cut");
            Row("budget", "composition");
            return;
        }
        // Check the reachable set against the union of the known effects and
        // the exact difference of positions, independently of worklist order.
        var remaining = bodies.Values.SelectMany(s => s.Gaps).Except(links.Keys).ToHashSet();
        bool possible = bodies.Values.SelectMany(s => s.PossibleSites).Any(x => (x.Access & q) != 0);
        if (!joined.Complete || joined.NoRead != Unknown || joined.NoWrite != Unknown ||
            joined.RequiredTargets.Count != links.Count ||
            links.Any(p => joined.RequiredTargets[p.Key].Single() != p.Value.Single()) ||
            !remaining.SetEquals(joined.RemainingGaps) || possible != blocked ||
            Conditional(joined) == possible || Covered(joined) != (!possible && remaining.Count == 0) ||
            !possible && !remaining.SetEquals(pending.Keys))
            throw new InvalidDataException("Incorrect composition");
        Row(possible ? "possible" : remaining.Count == 0 ? "coverage" : "contract", "complete");

        void Row(string result, string stage)
        {
            if (!Conditional(first) || Covered(first) || first.NoRead != Unknown || first.NoWrite != Unknown)
                throw new InvalidDataException("Lost first condition");
            string reasons = result == "contract" ? string.Join("|", pending.Values.Order(StringComparer.Ordinal)) : "-";
            Console.WriteLine($"{row[0]}\t{row[1]}\t{limit}\t{q}\t{baseline}\t{used}\t{lookups}\t{links.Count}\t" +
                $"{bodies.Count}\t{reused}\t{saved}\t{result}\t{reasons}\t{stage}");
        }
    }
}
