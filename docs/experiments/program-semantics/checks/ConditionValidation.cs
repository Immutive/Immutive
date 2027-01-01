using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class ConditionValidation
{
    internal static void Export(string image, string file)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var summaries = WordValidation.Read(image, file);
        const string source = """
            static class Replacement
            {
                static int Round(int x, int a) => (x + (a - 1)) & ~(a - 1);
                static uint Round(uint x, uint a) => (x + (a - 1)) & ~(a - 1);
            }
            """;
        var cases = new List<(string Name, WordSummary Left, WordSummary Right, int Parameter, Observe Observations, UInt128 Count)>();
        foreach (bool check in new[] { false, true })
        {
            var compilation = CSharpCompilation.Create("Replacement", [CSharpSyntaxTree.ParseText(source)],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: check));
            var session = new AnalysisSession(compilation);
            foreach (string type in new[] { "int", "uint" })
            {
                string name = "align-" + type;
                var target = session.AnalyzeWords($"Replacement.Round({type},{type})");
                cases.Add((name + (check ? "-checked" : ""), summaries[name], target, 1, Observe.All, check ? 1U : 33U));
            }
        }
        var take = summaries["bits-source"];
        var checkedTake = summaries["bits-checked-source"];
        UInt128 all = UInt128.One << 64;
        cases.Add(("bits-all", take, checkedTake, 0, Observe.All, all - 1));
        cases.Add(("bits-state", take, checkedTake, 0, Observe.ExternalState, all));

        var json = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var full = AnalysisOptions.Offline;
        foreach (var c in cases)
        {
            WordCondition Solve(AnalysisOptions options) =>
                c.Left.SubstitutionCondition(c.Right, c.Parameter, c.Observations, options);
            var condition = Solve(full);
            if (condition.Count != c.Count) throw new Exception($"{c.Name} {condition.Reason} {condition.Count}");
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                name = c.Name, kind = c.Left.Kind, parameter = c.Parameter, root = condition.Root,
                nodes = condition.Nodes, count = condition.Count
            }, json));
            // Query one below the actual work requirement. A partial traversal
            // cannot certify even a subset of a universal condition.
            int required = checked((int)condition.Evidence.Work);
            var shortfall = Solve(new(required - 1));
            if (shortfall.Complete || shortfall.Count != null || shortfall.Root != null ||
                !shortfall.Nodes.IsEmpty || shortfall.Reason != "Work limit") throw new Exception("Partial condition");
            double[] time = new double[15];
            long[] bytes = new long[time.Length];
            for (int i = 0; i < time.Length; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                var again = Solve(full);
                time[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                bytes[i] = GC.GetAllocatedBytesForCurrentThread() - before;
                if (again.Root != condition.Root || again.Count != c.Count || !again.Nodes.SequenceEqual(condition.Nodes))
                    throw new Exception("Unstable condition");
            }
            Array.Sort(time);
            Array.Sort(bytes);
            Console.Error.WriteLine($"{c.Name}\t{condition.Count}\t{required}\t{condition.Evidence.Nodes}\t" +
                $"{condition.Nodes.Length}\t{time[7]:F4} ms\t{bytes[7]} B");
        }
    }
}
