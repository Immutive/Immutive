using System.Diagnostics;
using System.Reflection.Metadata;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

// Keep the original instance denominator, including entries with no full heap translation.
internal static class StorageScope
{
    private sealed record Entry(string Image, int Token, string Key, bool Paired, string? HeapReason, string Probe,
        bool Load, bool Store);
    private sealed record Sample(Entry Entry, bool Local, int Limit, bool Warm, string? Reason, Verdict[] Answers,
        string Gaps, long Work, int Scanned, int Reused, long Nanoseconds, long Bytes)
    {
        public bool Whole => Answers[0] == Proved || Answers[1] == Proved;
        public bool PartialOnly => !Whole && Answers.Skip(2).Take(4).Contains(Proved);
    }

    internal static void Report(string sdk, string[] paths)
    {
        AnalysisOptions[] budgets = [new(256), AnalysisOptions.Offline];
        var entries = new List<Entry>();
        HeapScope.Report(sdk, paths, bindings: true, instances: true, dispatch: Inspect);
        if (entries.Count != 2973 || entries.Select(e => e.Image).Distinct().Count() != 7 ||
            entries.DistinctBy(e => (e.Image, e.Token)).Count() != entries.Count)
            throw new InvalidDataException("Review SDK instance selection");

        void Inspect(string image, int token, string key, string receiver, MethodBodyBlock body,
            AnalysisSession session, AnalysisSession? pair)
        {
            var client = pair ?? session;
            var heap = client.AnalyzeHeapAssumingInitializedTypes(key);
            if (heap.Complete && heap.DefinitionToken != token) throw new InvalidDataException(key);
            string probe = body.GetILContent().AsSpan() switch
            {
                [0x2a] => "ret",
                [2, 0x7b, ..] => "ldfld",
                [2, 3, 0x7d, ..] => "stfld",
                _ => "-"
            };
            // The existing inventory uses a different operand walk. Classify
            // by mnemonic independently of the analyzer's numeric ranges.
            bool load = false, store = false;
            WordScope.Inventory(body.GetILReader(), onInstruction: op =>
            {
                string name = op.Name!.Split('.')[0];
                load |= name is "ldfld" or "ldsfld" or "ldind" or "ldobj" or "ldelem" or "ldlen" or
                    "ldflda" or "ldsflda" or "ldelema" or "unbox" or "cpblk" or "cpobj" or "box" or "constrained";
                store |= name is "stfld" or "stsfld" or "stind" or "stobj" or "stelem" or "initobj" or
                    "initblk" or "cpblk" or "cpobj" or "box" or "constrained";
            });
            var entry = new Entry(image, token, key, pair != null, heap.Reason, probe, load, store);
            entries.Add(entry);
            // Warm up both query paths on separate, unmeasured sessions.
            if (entries.Count <= 64)
                foreach (bool local in new[] { true, false }) Measure(client, entry, budgets[0], false, local);
        }

        var rows = new List<Sample>();
        foreach (bool local in new[] { true, false })
        foreach (var image in entries.GroupBy(e => e.Image))
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(sdk, image.Key));
            byte[]? dependency = image.First().Paired
                ? File.ReadAllBytes(Path.Combine(sdk, "DotnetTools/dotnet-format/Microsoft.CodeAnalysis.dll")) : null;
            // Cold is the first sweep in metadata order, allowing reuse between
            // entries. No session, file, formatting or validation costs are timed.
            var low = new Dictionary<int, Sample>();
            foreach (var options in budgets)
            {
                var client = new AnalysisSession(implementation: bytes, heapDependency: dependency);
                var cold = new Dictionary<int, Sample>();
                foreach (bool warm in new[] { false, true })
                foreach (var entry in image)
                {
                    var row = Measure(client, entry, options, warm, local);
                    if (warm)
                    {
                        var first = cold[entry.Token];
                        if (!first.Answers.SequenceEqual(row.Answers) || first.Reason != row.Reason || first.Gaps != row.Gaps)
                            throw new InvalidDataException("Storage answers changed on reuse: " + entry.Key);
                    }
                    else
                    {
                        cold.Add(entry.Token, row);
                        if (options == budgets[0]) low.Add(entry.Token, row);
                        else if (low[entry.Token] is { Reason: null } small &&
                            (row.Reason != null || !small.Answers.SequenceEqual(row.Answers)))
                            throw new InvalidDataException("Storage answers changed with budget: " + entry.Key);
                    }
                    rows.Add(row);
                }
                Console.Error.WriteLine($"retained\t{image.Key}\t{local}\t{options.WorkLimit}\t{client.RetainedStorageBodies}");
            }
        }

        Console.WriteLine("image\ttoken\tkey\theap-status\tprobe\tlimit\tpass\tstorage-status\tgap-kinds\t" +
            "no-read\tno-write\tno-read-before-gap\tno-write-before-gap\tno-read-in-body\tno-write-in-body\t" +
            "no-read-assuming-no-gap-reads\tno-write-assuming-no-gap-writes\tpartial-only\twork\tscanned\treused\tns\tthread-bytes\tmode");
        foreach (var r in rows)
            Console.WriteLine($"{r.Entry.Image}\t{r.Entry.Token:X8}\t{r.Entry.Key}\t{r.Entry.HeapReason ?? "complete"}\t" +
                $"{r.Entry.Probe}\t{r.Limit}\t{(r.Warm ? "warm" : "cold")}\t{r.Reason ?? "complete"}\t{r.Gaps}\t" +
                $"{string.Join('\t', r.Answers)}\t{r.PartialOnly}\t{r.Work}\t{r.Scanned}\t{r.Reused}\t{r.Nanoseconds}\t{r.Bytes}\t{(r.Local ? "local" : "transitive")}");
        Console.Error.WriteLine($"instances={entries.Count}\theap={entries.Count(e => e.HeapReason == null)}");
        foreach (var g in rows.GroupBy(r => (r.Local, r.Limit, r.Warm)))
        {
            var counts = Enumerable.Range(0, 8).Select(i => g.Count(r => r.Answers[i] == Proved));
            Console.Error.WriteLine($"local={g.Key.Local}\tlimit={g.Key.Limit}\twarm={g.Key.Warm}\tcomplete={g.Count(r => r.Reason == null)}" +
                $"\tproved={string.Join(',', counts)}\twhole={g.Count(r => r.Whole)}\tpartial-only={g.Count(r => r.PartialOnly)}" +
                $"\twork={g.Sum(r => r.Work)}\tscanned={g.Sum(r => r.Scanned)}\treused={g.Sum(r => r.Reused)}" +
                $"\tns={g.Sum(r => r.Nanoseconds)}\tthread-bytes={g.Sum(r => r.Bytes)}");
        }
    }

    private static Sample Measure(AnalysisSession client, Entry entry, AnalysisOptions options, bool warm, bool local)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        var s = local ? client.AnalyzeLocalStorageEffects(entry.Token, options) :
            client.AnalyzeStorageEffects(entry.Token, options);
        long ticks = Stopwatch.GetTimestamp() - start;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Verdict[] answers = [s.NoRead, s.NoWrite, s.NoReadBeforeGap, s.NoWriteBeforeGap, s.NoReadInBody, s.NoWriteInBody,
            s.NoReadAssumingNoGapReads, s.NoWriteAssumingNoGapWrites];
        bool Contradiction(StorageAccess access, int index)
        {
            if (!s.Complete) return false;
            var possible = s.PossibleSites.Where(site => (site.Access & access) != 0);
            bool absent = s.Complete && !possible.Any();
            return (answers[index] == Proved) != (absent && s.Gaps.IsEmpty) ||
                (answers[index + 6] == Proved) != absent || absent && answers[index + 2] != Proved ||
                (answers[index + 4] == Proved) != (s.Complete && !possible.Any(site => site.MethodToken == entry.Token));
        }
        if (s.DefinitionToken != entry.Token || answers.Contains(Refuted) || !s.Complete && answers.Any(v => v != Unknown) ||
            Contradiction(StorageAccess.Read, 0) || Contradiction(StorageAccess.Write, 1) ||
            s.Complete && ((s.NoReadInBody == Proved) == entry.Load || (s.NoWriteInBody == Proved) == entry.Store) ||
            entry.Probe == "ret" && s.Complete && answers.Any(v => v != Proved) ||
            entry.Probe == "ldfld" && (s.NoReadBeforeGap == Proved || s.NoReadInBody == Proved) ||
            entry.Probe == "stfld" && (s.NoWriteBeforeGap == Proved || s.NoWriteInBody == Proved))
            throw new InvalidDataException("Contradictory storage evidence: " + entry.Key);
        string gaps = !s.Complete || s.Gaps.IsDefaultOrEmpty ? "-" : string.Join(',', s.Gaps.Select(g => g.Kind).Distinct().Order());
        return new(entry, local, options.WorkLimit, warm, s.Reason, answers, gaps, s.Work, s.ScannedBodies,
            s.ReusedBodies, (long)(ticks * (1e9 / Stopwatch.Frequency)), bytes);
    }
}
