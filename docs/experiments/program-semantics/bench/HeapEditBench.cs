using System.Diagnostics;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapEditBench
{
    internal static void Run()
    {
        const int n = 250;
        var text = "sealed class Box { public int Value; } static class Work {\n" +
            "static int Step(Box b) { b.Value = b.Value + 1; return b.Value; }\n" +
            string.Concat(Enumerable.Range(0, n).Select(i =>
                $"static int Leaf{i}(Box b) => b.Value + {1000 + i};\n" +
                $"static int Call{i}(Box b) => Step(b);\n")) + "}";
        string[] keys = ["Work.Step", .. Enumerable.Range(0, n).Select(i => $"Work.Leaf{i}"),
            .. Enumerable.Range(0, n).Select(i => $"Work.Call{i}")];
        var tree = CSharpSyntaxTree.ParseText(text);
        var source = CSharpCompilation.Create("Subject", [tree],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false));
        var original = new AnalysisSession(source);
        var baseline = keys.Select(key => original.AnalyzeHeap(key)).ToArray();
        var facts = baseline.Select(s => s.AnalyzeEffects()).ToArray();
        var input = new HeapState().Object(1, "Box").Field(1, "Value", Int(42));
        Console.WriteLine("edit\tround\tstrategy\tms\tallocated_B\tmanaged_delta_B\tretained\treused_subjects\tcomputed\teffect_queries");
        foreach (string edit in new[] { "same", "leaf", "step" })
        for (int round = 0; round <= 6; round++)
        {
            // Equal-length edits leave unrelated source coordinates intact.
            CSharpCompilation Snapshot()
            {
                if (edit == "same") return source;
                string before = edit == "leaf" ? "1000" : " + 1;";
                string after = edit == "leaf" ? "9000" : " + 2;";
                var span = new TextSpan(text.IndexOf(before, StringComparison.Ordinal), before.Length);
                return source.ReplaceSyntaxTree(tree, tree.WithChangedText(tree.GetText().WithChanges(new TextChange(span, after))));
            }

            HeapEffectSummary[] Measure(bool incremental)
            {
                var snapshot = Snapshot();
                long before = GC.GetTotalMemory(true);
                long start = GC.GetTotalAllocatedBytes(true);
                var watch = Stopwatch.StartNew();
                var session = incremental ? original.Update(snapshot) : new AnalysisSession(snapshot);
                var results = new HeapEffectSummary[keys.Length];
                int reused = 0;
                for (int i = 0; i < keys.Length; i++)
                {
                    var method = session.AnalyzeHeap(keys[i]);
                    if (ReferenceEquals(method, baseline[i]))
                    {
                        results[i] = facts[i];
                        reused++;
                    }
                    else results[i] = method.AnalyzeEffects();
                }
                watch.Stop();
                long bytes = GC.GetTotalAllocatedBytes(true) - start;
                long delta = GC.GetTotalMemory(true) - before;
                int expected = !incremental ? 0 : edit switch { "same" => keys.Length, "leaf" => 2 * n, _ => n };
                if (reused != expected || session.Computed != keys.Length - expected || session.Retained != keys.Length)
                    throw new InvalidOperationException($"Unexpected reuse for {edit} {reused} {session.Computed} {session.Retained}");
                string mode = incremental ? "update" : "fresh";
                Console.WriteLine($"{edit}\t{round}\t{mode}\t{watch.Elapsed.TotalMilliseconds:F3}\t{bytes}\t{delta}\t" +
                    $"{session.Retained}\t{reused}\t{session.Computed}\t{keys.Length - reused}");
                GC.KeepAlive(session);
                return results;
            }

            var first = Measure(round % 2 == 0);
            var second = Measure(round % 2 != 0);
            for (int i = 0; i < keys.Length; i++)
            {
                var a = first[i];
                var b = second[i];
                var x = a.Subject.Evaluate(input, Ref(1));
                var y = b.Subject.Evaluate(input, Ref(1));
                if (!a.Complete || !b.Complete || !a.Dependencies.ToHashSet().SetEquals(b.Dependencies) ||
                    !a.PossibleExternalReads.ToHashSet().SetEquals(b.PossibleExternalReads) ||
                    !a.PossibleExternalWrites.ToHashSet().SetEquals(b.PossibleExternalWrites) ||
                    !a.PossiblePublications.ToHashSet().SetEquals(b.PossiblePublications) ||
                    x.Outcome != HeapOutcome.Returned || y.Outcome != x.Outcome || x.ReturnValue != y.ReturnValue ||
                    x.After.Field(1, "Value") != y.After.Field(1, "Value"))
                    throw new InvalidOperationException($"Mismatched results for {edit} {keys[i]}");
            }
        }
    }
}
