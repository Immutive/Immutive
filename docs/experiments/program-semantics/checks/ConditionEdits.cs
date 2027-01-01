using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// A client retaining the comparison target, parameter, observations, options
// and assumptions. Only the candidate's compilation or implementation changes.
internal static class ConditionEdits
{
    private const int Size = 64;
    private enum Edit { Source, Library }
    private static readonly MetadataReference Core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
    private static readonly CSharpCompilationOptions Settings = new(OutputKind.DynamicallyLinkedLibrary,
        optimizationLevel: OptimizationLevel.Release);

    private static byte[] Library(bool check)
    {
        var tree = CSharpSyntaxTree.ParseText("public static class External { public static uint Add(uint x) => x + 1; }");
        var c = CSharpCompilation.Create("Helper", [tree], [Core], Settings.WithOverflowChecks(check));
        using var image = new MemoryStream();
        var result = c.Emit(image);
        if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics));
        return image.ToArray();
    }

    private static CSharpCompilation Source(MetadataReference library, bool edit)
    {
        var methods = Enumerable.Range(0, Size).Select(i =>
        {
            string arg = $"(x ^ {i}U)";
            string rhs = i % 4 == 0 ? $"External.Add({arg})" :
                edit && i == 1 ? $"checked({arg} + 1)" : $"unchecked({arg} + 1)";
            return $"static uint F{i}(uint x) => {rhs};";
        });
        var tree = CSharpSyntaxTree.ParseText("static class Client {\n" + string.Join("\n", methods) + "\n}", path: "C.cs");
        return CSharpCompilation.Create("Client", [tree], [Core, library], Settings);
    }

    internal static void Run(bool warm)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var original = Library(false);
        var changed = Library(true);
        var reference = MetadataReference.CreateFromImage(original);
        var initial = new AnalysisSession(Source(reference, false), original);
        string[] keys = [.. Enumerable.Range(0, Size).Select(i => $"Client.F{i}")];
        var baseline = keys.Select(k => initial.AnalyzeWords(k)).ToArray();
        // A separate, immutable target. Keeping the same candidate alone would
        // be insufficient evidence if the comparison target changed as well.
        var spec = new AnalysisSession(Source(reference, false), original);
        var targets = keys.Select(k => spec.AnalyzeWords(k)).ToArray();
        var saved = baseline.Select((s, i) => s.SubstitutionCondition(targets[i], 0)).ToArray();
        if (saved.Any(c => c.Count != UInt128.One << 32)) throw new Exception("Pre-edit comparison failed");
        CSharpCompilation Prepare(Edit edit)
        {
            var compilation = Source(reference, edit == Edit.Source);
            if (warm) _ = compilation.GetDiagnostics();
            return compilation;
        }

        Console.WriteLine("round\tedit\tupdate\treused_rules\tms\tprocess_alloc_B\tmanaged_delta_B");
        for (int round = 0; round <= 10; round++)
        foreach (Edit edit in Enum.GetValues<Edit>())
        {
            var image = edit == Edit.Source ? original : changed;
            var first = Sample(round, edit, round % 2 == 0, Prepare(edit), image,
                keys, initial, targets, saved);
            var second = Sample(round, edit, round % 2 != 0, Prepare(edit), image,
                keys, initial, targets, saved);
            for (int i = 0; i < Size; i++)
            {
                var a = first[i];
                var b = second[i];
                if (!a.Evidence.Subject.Dependencies.SequenceEqual(b.Evidence.Subject.Dependencies) ||
                    a.Count != b.Count || a.Root != b.Root || !a.Nodes.SequenceEqual(b.Nodes))
                    throw new Exception("Different incremental result at " + keys[i]);
            }
        }
        GC.KeepAlive(initial);
        GC.KeepAlive(spec);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WordCondition[] Sample(int round, Edit edit, bool update, CSharpCompilation compilation,
        byte[] image, string[] keys, AnalysisSession initial, WordSummary[] targets, WordCondition[] saved)
    {
        long before = GC.GetTotalMemory(true);
        long allocated = GC.GetTotalAllocatedBytes(true);
        long start = Stopwatch.GetTimestamp();
        var session = update ? initial.Update(compilation, image) : new AnalysisSession(compilation, image);
        var rules = new WordCondition[Size];
        int reused = 0;
        for (int i = 0; i < Size; i++)
        {
            var candidate = session.AnalyzeWords(keys[i]);
            var old = saved[i];
            if (update && ReferenceEquals(old.Evidence.Subject, candidate) && ReferenceEquals(old.Evidence.Other, targets[i]))
            {
                rules[i] = old;
                reused++;
            }
            else rules[i] = candidate.SubstitutionCondition(targets[i], 0);
        }
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long allocation = GC.GetTotalAllocatedBytes(true) - allocated;
        long retained = GC.GetTotalMemory(true) - before;
        for (int i = 0; i < Size; i++)
        {
            bool affected = edit == Edit.Source ? i == 1 : i % 4 == 0;
            uint edge = uint.MaxValue ^ (uint)i;
            var condition = rules[i];
            if (ReferenceEquals(condition, saved[i]) != (update && !affected) ||
                condition.Count != (affected ? uint.MaxValue : 1UL << 32) ||
                condition.Accepts(edge) == affected || !condition.Accepts(edge ^ 1))
                throw new Exception("Wrong condition or reuse at " + keys[i]);
        }
        if (round > 0)
            Console.WriteLine($"{round}\t{edit}\t{update}\t{reused}\t{elapsed:F4}\t{allocation}\t{retained}");
        GC.KeepAlive(session);
        return rules;
    }
}
