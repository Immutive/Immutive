using System.Diagnostics;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static partial class OssSurvey
{
    // Only bodies or trivia change here. The signature-based candidate set
    // remains the same. Do not use an old candidate set after a declaration edit.
    private static void CompareEdits(CSharpCompilation source, AnalysisSession warm,
        Dictionary<string, HeapSummary> previous)
    {
        const string key = "MathNet.Numerics.Generate.LinearRangeInt32(int,int)";
        var original = previous[key];
        if (previous.Count != 99 || !original.Complete) throw new InvalidDataException("Unexpected baseline");
        var tree = source.SyntaxTrees.Single(t => t.FilePath == "src/Numerics/Generate.cs");
        var range = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m =>
            m.Identifier.ValueText == "LinearRangeInt32" && m.ParameterList.Parameters.Count == 2);
        var add = range.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Select(a => a.Right).OfType<BinaryExpressionSyntax>()
            .Single(b => b.IsKind(SyntaxKind.AddExpression));
        foreach (bool mutate in new[] { false, true })
        {
            var text = tree.GetText();
            var edit = mutate ? new TextChange(add.OperatorToken.Span, "-") :
                new TextChange(new TextSpan(text.Length, 0), "\n");
            string label = mutate ? "change-add" : "append-trivia";

            Dictionary<string, HeapSummary> Run(bool update)
            {
                var changed = source.ReplaceSyntaxTree(tree, tree.WithChangedText(text.WithChanges(edit)));
                long bytes = GC.GetTotalAllocatedBytes(true);
                var watch = Stopwatch.StartNew();
                var session = update ? warm.Update(changed) : new AnalysisSession(changed);
                var results = previous.Keys.ToDictionary(k => k, k => session.AnalyzeHeap(k));
                watch.Stop();
                bytes = GC.GetTotalAllocatedBytes(true) - bytes;
                int same = results.Count(pair => ReferenceEquals(pair.Value, previous[pair.Key]));
                Console.Error.WriteLine($"heap-edit={label} update={update} queries={results.Count} same={same} " +
                    $"retained={session.Retained} ms={watch.Elapsed.TotalMilliseconds:F2} allocated_B={bytes}");
                return results;
            }

            // Order control for #626. The baseline runs the opposite order for each edit.
            var first = Run(!mutate);
            var second = Run(mutate);
            foreach (var (name, a) in first)
            {
                var b = second[name];
                if (a.Complete != b.Complete || a.Reason != b.Reason || a.Method != b.Method ||
                    a.Model != b.Model || a.RequiredInitialization != b.RequiredInitialization ||
                    !a.Dependencies.ToHashSet().SetEquals(b.Dependencies))
                    throw new InvalidDataException("Different guarantee for " + name);
            }

            if (ReferenceEquals(original, (mutate ? second : first)[key]) == mutate)
                throw new InvalidDataException("Unexpected reuse for " + label);
            foreach (var summary in new[] { original, first[key], second[key] })
            {
                var effects = summary.AnalyzeEffects();
                var replay = summary.Evaluate(new(), Int(3), Int(5));
                int expected = mutate && !ReferenceEquals(summary, original) ? 1 : 5;
                if (effects is not { NoExternalRead: Verdict.Proved, NoExternalWrite: Verdict.Proved,
                        NoEscape: Verdict.Unknown } || replay.Outcome != HeapOutcome.Returned ||
                    replay.ReturnValue != Ref(1) || replay.After.Element(1, 2) != expected)
                    throw new InvalidDataException("Effect or range mismatch for " + label);
            }
        }
    }
}
