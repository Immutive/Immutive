using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Immutive.SemanticsAnalysis;

// Same property-table rule for the narrow follow-up and the whole SDK panel.
internal sealed class HeapGetterScope
{
    private readonly List<(int Selected, int Default, int Conditional, int Paths)> counts = [];
    private int total, ordinary, conditional, noRead, noWrite, noEscape, paths;

    internal static IEnumerable<(MethodDefinitionHandle Getter, string Key)> Select(MetadataReader md, string? ns = null)
    {
        foreach (var handle in md.TypeDefinitions)
        {
            var type = md.GetTypeDefinition(handle);
            if ((ns != null && !md.StringComparer.Equals(type.Namespace, ns)) || type.BaseType.IsNil ||
                HeapScope.ReferenceName(md, type) is not { } owner) continue;
            foreach (var property in type.GetProperties())
            {
                var getter = md.GetPropertyDefinition(property).GetAccessors().Getter;
                if (getter.IsNil) continue;
                var method = md.GetMethodDefinition(getter);
                if ((method.Attributes & (MethodAttributes.Static | MethodAttributes.Virtual)) != 0 ||
                    md.GetBlobContent(method.Signature) is not [0x20, 0, ..]) continue;
                yield return (getter, $"{owner}.{md.GetString(method.Name)}(this {owner})");
            }
        }
    }

    internal void Scan(MetadataReader md, AnalysisSession session, string path, string version)
    {
        var seen = new HashSet<int>();
        var before = (ordinary, conditional, paths);
        if (counts.Count == 0) Console.WriteLine("image\ttoken\tmethod-access\tkey\tstatus\tno-read\tno-write\tno-escape\t" +
            "effect-work\tpath\tpath-work\teffects\tassumed-initializations");
        foreach (var (getter, key) in Select(md))
        {
            total++;
            int token = MetadataTokens.GetToken(getter);
            if (!seen.Add(token)) throw new InvalidOperationException("Duplicate getter: " + key);
            var visibility = md.GetMethodDefinition(getter).Attributes & MethodAttributes.MemberAccessMask;
            var first = session.AnalyzeHeap(key);
            var method = first.Complete ? first : session.AnalyzeHeapAssumingInitializedTypes(key);
            string status = first.Complete ? "default" : method.Reason ?? "conditional";
            string row = $"{path}\t{token:X8}\t{visibility}\t{key}\t{status}";
            if (!method.Complete)
            {
                Console.WriteLine(row + "\t-\t-\t-\t-\t-\t-\t-\t-");
                continue;
            }
            if (method.DefinitionToken != token || !method.Dependencies.Contains(new(key, version, EvidenceKind.IL)) ||
                first.Complete != method.RequiredInitializations.IsEmpty)
                throw new InvalidOperationException("Missing getter evidence: " + key);
            if (first.Complete) ordinary++;
            else conditional++;
            var effects = method.AnalyzeEffects();
            if (effects.NoExternalRead == Verdict.Proved) noRead++;
            if (effects.NoExternalWrite == Verdict.Proved) noWrite++;
            if (effects.NoEscape == Verdict.Proved) noEscape++;
            var reads = method.AnalyzeReadPaths();
            if (reads.Complete) paths++;
            var types = string.Join(",", method.RequiredInitializations.Select(t => t.TypeName + "@" + t.Version));
            Console.WriteLine(row + $"\t{effects.NoExternalRead}\t{effects.NoExternalWrite}\t{effects.NoEscape}\t" +
                $"{effects.Work}\t{reads.Reason ?? "complete"}\t{reads.Work}\t{effects.Reason ?? "complete"}\t{types}");
        }
        counts.Add((seen.Count, ordinary - before.ordinary, conditional - before.conditional, paths - before.paths));
    }

    internal void Report()
    {
        Console.Error.WriteLine($"getters={total}\tdefault={ordinary}\tconditional={conditional}" +
            $"\tno-read={noRead}\tno-write={noWrite}\tno-escape={noEscape}\tpaths={paths}");
        if (!counts.SequenceEqual([(795, 153, 145, 271), (2904, 378, 1034, 1357), (1242, 332, 147, 468),
                (265, 100, 60, 158), (389, 99, 26, 124), (523, 140, 16, 156), (376, 76, 31, 104)]) ||
            (total, ordinary, conditional, noRead, noWrite, noEscape, paths) != (6494, 1278, 1459, 20, 2737, 2737, 2638))
            throw new InvalidOperationException("Review SDK getter coverage and guarantees");
    }
}
