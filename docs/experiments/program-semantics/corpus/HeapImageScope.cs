using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Immutive.SemanticsAnalysis;

// Supply one additional image for the C# compiler. Keep the other six
// images unchanged. Classify the same rows before and after linking.
internal sealed class HeapImageScope
{
    private const string Library = "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70";
    private int total, blocked, direct, gained, conditional, empty;
    internal void Check(AnalysisSession pair, int token, string version, string key, MethodBodyBlock body,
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
