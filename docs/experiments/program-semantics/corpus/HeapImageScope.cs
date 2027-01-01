using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Immutive.SemanticsAnalysis;

// Supply one additional image for the C# compiler. Keep the other six
// images unchanged. Classify the same rows before and after linking.
internal sealed class HeapImageScope
{
    private const string Library = "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70";
    private int total, blocked, direct, gained, conditional, empty;
    internal HeapSummary Check(AnalysisSession pair, int token, string version, string key, MethodBodyBlock body,
        HeapSummary baseline)
    {
        total++;
        var original = pair.AnalyzeHeap(key);
        var linked = original.Complete ? original : pair.AnalyzeHeapAssumingInitializedTypes(key);
        if (baseline.Complete && (!linked.Complete || !baseline.RequiredInitializations.SequenceEqual(linked.RequiredInitializations)))
            throw new InvalidOperationException("Lost baseline: " + key);
        bool cohort = baseline.Reason?.Split(": ").Last() is
            "unsupported class Microsoft.CodeAnalysis.CSharp.CSharpSyntaxNode" or
            "unsupported class Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax.CSharpSyntaxNode";
        bool getter = false;
        if (cohort)
        {
            blocked++;
            WordScope.Inventory(body.GetILReader(), onCall: handle => getter |= MetadataTokens.GetToken(handle) == 0x0600353A);
            if (getter) direct++;
        }
        if (linked.Complete && !baseline.Complete)
        {
            if (linked.DefinitionToken != token || linked.Method != key ||
                !linked.Dependencies.Contains(new(key, version, EvidenceKind.IL)) ||
                !linked.Dependencies.Any(d => d.Version == Library) ||
                original.Complete != linked.RequiredInitializations.IsEmpty)
                throw new InvalidOperationException("Missing paired evidence: " + key);
            if (original.Complete) gained++;
            else conditional++;
            if (body.GetILContent() is [0x2A]) empty++;
        }
        string status = original.Complete ? "complete" : linked.Reason ?? "conditional";
        Console.Error.WriteLine($"paired\t{token:X8}\t{cohort}\t{getter}\t{key}\t{status}");
        return linked;
    }

    // A separate denominator. Select by property metadata, without
    // filtering on the result type, body length or availability of a model.
    internal static void Getters(MetadataReader md, PEReader pe, AnalysisSession alone, AnalysisSession pair, string version)
    {
        const string ns = "Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax";
        var types = new HeapRuntimeScope(md, ns);
        int count = 0, single = 0, ordinary = 0, assumed = 0, green = 0;
        int reads = 0, writes = 0, escapes = 0, nested = 0;
        foreach (var handle in md.TypeDefinitions)
        {
            var type = md.GetTypeDefinition(handle);
            if (!md.StringComparer.Equals(type.Namespace, ns) || type.BaseType.IsNil ||
                HeapScope.ReferenceName(md, type) is not { } owner) continue;
            foreach (var property in type.GetProperties())
            {
                var getter = md.GetPropertyDefinition(property).GetAccessors().Getter;
                if (getter.IsNil) continue;
                var method = md.GetMethodDefinition(getter);
                if ((method.Attributes & (MethodAttributes.Static | MethodAttributes.Virtual)) != 0 ||
                    md.GetBlobContent(method.Signature) is not [0x20, 0, ..]) continue;
                count++;
                var key = $"{owner}.{md.GetString(method.Name)}(this {owner})";
                var token = MetadataTokens.GetToken(getter);
                if (alone.AnalyzeHeapAssumingInitializedTypes(key).Complete) single++;
                var first = pair.AnalyzeHeap(key);
                var result = first.Complete ? first : pair.AnalyzeHeapAssumingInitializedTypes(key);
                Console.Error.WriteLine($"getter\t{token:X8}\t{key}\t" +
                    (first.Complete ? "complete" : result.Reason ?? "conditional"));
                if (!result.Complete) continue;
                if (first.Complete) ordinary++;
                else assumed++;
                if (result.Dependencies.Contains(new("Microsoft.CodeAnalysis.GreenNode", Library,
                    EvidenceKind.ImplementationType))) green++;
                var fields = HeapReadScope.Getter(md, pe.GetMethodBody(method.RelativeVirtualAddress), result);
                if (fields.Count == 2) nested++;
                types.Check(pair, result, version, fields);
                var effects = result.AnalyzeEffects();
                if (result.DefinitionToken != token || !result.Dependencies.Contains(new(key, version, EvidenceKind.IL)) ||
                    first.Complete != result.RequiredInitializations.IsEmpty ||
                    !effects.RequiredInitializations.SequenceEqual(result.RequiredInitializations) ||
                    result.Evaluate(new(), HeapValue.Null) is not
                        { Exception: nameof(NullReferenceException), Effects.IsEmpty: true })
                    throw new InvalidOperationException("Review internal syntax getter: " + key);
                if (effects.NoExternalRead == Verdict.Proved) reads++;
                if (effects.NoExternalWrite == Verdict.Proved) writes++;
                if (effects.NoEscape == Verdict.Proved) escapes++;
            }
        }
        types.Report();
        Console.Error.WriteLine($"getters={count}\talone={single}\tdefault={ordinary}\tconditional={assumed}\t" +
            $"green={green}\tno-read={reads}\tno-write={writes}\tno-escape={escapes}\ttwo-reads={nested}");
        if (nested != 4 || (count, single, ordinary, assumed, green, reads, writes, escapes) != (701, 5, 0, 605, 599, 0, 605, 605))
            throw new InvalidOperationException("Review internal syntax getter coverage on SDK 10.0.405");
    }

    internal void Report(bool instances)
    {
        Console.Error.WriteLine($"paired={total}\tcohort={blocked}\tdirect-parent={direct}\tnew={gained}\t" +
            $"new-conditional={conditional}\tnew-ret={empty}");
        var expected = instances ? (1994, 966, 7, 0, 0, 0) : (548, 320, 9, 1, 2, 0);
        if ((total, blocked, direct, gained, conditional, empty) != expected)
            throw new InvalidOperationException("Review cross-image coverage on SDK 10.0.405");
    }
}
