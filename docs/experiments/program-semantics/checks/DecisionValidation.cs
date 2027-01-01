using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class DecisionValidation
{
    private sealed record Pair(string Name, WordSummary Left, WordSummary Right, WordDomain Domain, Verdict Expected)
    {
        internal WordFinding Compare(AnalysisOptions options) => Left.Compare(Right, domain: Domain, options: options);
    }

    private static List<Pair> Cases(Dictionary<string, WordSummary> inputs)
    {
        const string code = """
            static class Other
            {
                static int Round(int x, int a) => unchecked((x + (a - 1)) & ~(a - 1));
                static uint Round(uint x, uint a) => unchecked((x + (a - 1)) & ~(a - 1));
                static ulong Keep(ref ulong x) => x & unchecked(0UL - x);
                static ulong Later(ref ulong x)
                {
                    var bit = x & unchecked(0UL - x);
                    x = x ^ bit;
                    var ignored = x;
                    return bit;
                }
                static long Min(long x, long y) => x < y ? x : y;
                static long Same(long x, long y) => y <= x ? y : x;
                static ulong Low(ulong x, ulong y) => x < y ? x : y;
                static ulong High(ulong x, ulong y) => y < x ? x : y;
                static uint A(uint x, uint y, uint z) => (x + y) + z;
                static uint B(uint x, uint y, uint z) => x + (y + z);
                static ulong C(ulong x, ulong y, ulong z) => (x + y) + z;
                static ulong D(ulong x, ulong y, ulong z) => x + (y + z);
            }
            """;
        var compilation = CSharpCompilation.Create("Spec", [CSharpSyntaxTree.ParseText(code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var session = new AnalysisSession(compilation);
        WordSummary Get(string name) => session.AnalyzeWords("Other." + name);
        var cases = new List<Pair>();
        void Add(string name, WordSummary x, WordSummary y, Verdict expected, params WordMask[] masks)
        {
            if (!x.Complete || !y.Complete) throw new Exception(name + " " + (x.Reason ?? y.Reason));
            cases.Add(new(name, x, y, new([.. masks]), expected));
        }
        foreach (string type in new[] { "int", "uint" })
        {
            string name = "align-" + type;
            var actual = inputs[name];
            var replacement = Get($"Round({type},{type})");
            Add(name + "-all", actual, replacement, Verdict.Refuted);
            for (int k = 0; k < (type == "int" ? 31 : 32); k++)
                Add(name + "-" + k, actual, replacement, Verdict.Proved, new WordMask(1, uint.MaxValue, 1UL << k));
        }
        var take = inputs["bits-source"];
        var check = inputs["bits-checked-source"];
        Add("bits-default", take, inputs["bits-IL"], Verdict.Proved);
        Add("bits-checked", check, inputs["bits-checked-IL"], Verdict.Proved);
        Add("bits-contrast", take, check, Verdict.Refuted);
        Add("bits-odd", take, check, Verdict.Proved, new WordMask(0, 1, 1));
        Add("bits-write", take, Get("Keep"), Verdict.Refuted);
        Add("bits-order", take, Get("Later"), Verdict.Refuted);
        Add("signed-less", Get("Min"), Get("Same"), Verdict.Proved);
        Add("unsigned-less", Get("Low"), Get("High"), Verdict.Refuted);
        Add("ripple-32", Get("A"), Get("B"), Verdict.Proved);
        Add("ripple-64", Get("C"), Get("D"), Verdict.Proved);
        return cases;
    }

    internal static void Export(string image, string file)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var cases = Cases(WordValidation.Read(image, file));
        var json = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        static object Graph(WordSummary s) => new { kind = s.Kind, nodes = s.Nodes, exits = s.Exits };
        var full = new AnalysisOptions(2_000_000);
        foreach (var pair in cases)
        {
            var f = pair.Compare(full);
            Console.Error.WriteLine($"{pair.Name}\t{f.Verdict}\t{f.Evidence.Work}\t{f.Evidence.Nodes}\t{f.Reason}");
            if (!f.Evidence.RequiredInitializations.IsEmpty) throw new Exception("Unexpected initialization premise");
            if (f.Verdict != pair.Expected) throw new Exception(pair.Name + " " + f.Reason);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                name = pair.Name, left = Graph(pair.Left), right = Graph(pair.Right), masks = pair.Domain.Masks,
                verdict = f.Verdict, witness = f.Counterexample is { } w ? new { w.Kind, w.InputBits, w.Cells } : null
            }, json));
        }
        Console.Error.WriteLine("round\tlimit\tms\tallocated_B\tproved\trefuted\tunknown\twork\tnodes");
        AnalysisOptions[] budgets = [new(2_000), AnalysisOptions.Offline, full];
        var results = new WordFinding[cases.Count];
        for (int round = 0; round <= 12; round++)
        for (int position = 0; position < budgets.Length; position++)
        {
            int index = (round + (round % 2 == 0 ? position : -position) + budgets.Length) % budgets.Length;
            var options = budgets[index];
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < results.Length; i++) results[i] = cases[i].Compare(options);
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long delta = GC.GetAllocatedBytesForCurrentThread() - allocated;
            int proved = 0, refuted = 0;
            for (int i = 0; i < results.Length; i++)
            {
                var finding = results[i];
                if (finding.Verdict == Verdict.Unknown && finding.Reason == "Work limit" && options != full) continue;
                if (finding.Verdict != cases[i].Expected) throw new Exception(cases[i].Name);
                if (finding.Verdict == Verdict.Proved) proved++; else refuted++;
            }
            if (round == 0) continue;
            Console.Error.WriteLine($"{round}\t{options.WorkLimit}\t{ms:F3}\t{delta}\t{proved}\t{refuted}\t" +
                $"{cases.Count - proved - refuted}\t{results.Sum(x => x.Evidence.Work)}\t{results.Sum(x => x.Evidence.Nodes)}");
        }
    }
}
