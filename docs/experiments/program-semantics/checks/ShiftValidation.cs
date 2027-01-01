using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Compare one dynamic shift with each possible constant shift. Quantifying
// over the other parameter yields two different, independently known sets.
internal static class ShiftValidation
{
    internal static void Run()
    {
        string[] operators = ["<<", ">>", ">>>"];
        string text = "static class C {" + string.Join("\n", operators.SelectMany((op, i) =>
            Enumerable.Range(0, 33).Select(k =>
                $"static int M{i}_{k}(int x, int n) => x {op} {(k == 32 ? "n" : k.ToString())};"))) + "}";
        var source = CSharpCompilation.Create("ShiftConditions", [CSharpSyntaxTree.ParseText(text)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var session = new AnalysisSession(source);
        for (int i = 0; i < operators.Length; i++)
        {
            var variable = session.AnalyzeWords($"C.M{i}_32");
            long work = 0, max = 0;
            int completed = 0;
            for (int k = 0; k < 32; k++)
            {
                var fixedCount = session.AnalyzeWords($"C.M{i}_{k}");
                Verify(variable.SubstitutionCondition(fixedCount, 1), 1u << 27, k);
                // Shifting by both 0 and 1 must give the same answer. Only
                // the all-zero word works, plus all ones for arithmetic >>.
                Verify(variable.SubstitutionCondition(fixedCount, 0), i == 1 ? 2u : 1u, 0);
            }
            Console.WriteLine($"{operators[i]} {completed}/64, total work {work}, maximum {max}");
            if (completed != 64) throw new Exception($"Incomplete conditions for {operators[i]}");

            void Verify(WordCondition rule, uint count, int representative)
            {
                work += rule.Evidence.Work;
                max = Math.Max(max, rule.Evidence.Work);
                if (!rule.Complete) return;
                completed++;
                if (rule.Count != count || !rule.Accepts(representative) || rule.Accepts(representative + 1) ||
                    (rule.Parameter == 1 ? !rule.Accepts(representative - 32) : rule.Accepts(-1) != (i == 1)))
                    throw new Exception($"Wrong {operators[i]} condition on argument {rule.Parameter}");
            }
        }
    }
}
