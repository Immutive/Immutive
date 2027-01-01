using System.Security.Cryptography;
using System.Text.Json;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.TerminationKind;

internal static class TerminationValidation
{
    private const string Method = "Microsoft.CodeAnalysis.Collections.Internal.SegmentedArrayHelper.CalculateSegmentShift(int)";
    private const string Fixture = """
        public static class Loops
        {
            public static int Shift(int x) { int n = 0; while (0 != (x >>= 1)) { n++; } return n; }
            public static int Negate(int x) { while (x != 0) x = checked(-x); return x; }
            public static int Rotate(int x) { while (x != 0) x = unchecked(x + 1073741824); return x; }
            public static int Bounded(int x) { while (x != 0) x = checked(x + 1073741824); return x; }
            public static int Limited(int x)
            {
                int y = x & 1;
                x &= 3;
                while (x != 0) x--;
                return checked(int.MaxValue + y);
            }
            public static int Nested(int x)
            {
                while (x != 0)
                {
                    while ((x & 1) == 0) x >>>= 1;
                    x >>= 1;
                }
                return x;
            }
        }
        """;

    private static CSharpCompilation Compile(string code) => CSharpCompilation.Create("Loops",
        [CSharpSyntaxTree.ParseText(code, path: "Loops.cs")],
        [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));

    private static byte[] Emit(CSharpCompilation code)
    {
        using var output = new MemoryStream();
        var result = code.Emit(output);
        if (!result.Success) throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
        return output.ToArray();
    }

    internal static void Check()
    {
        var first = Compile(Fixture);
        var edited = Compile(Fixture.Replace("x >>= 1", "x >>>= 1"));
        foreach (bool il in new[] { false, true })
        {
            string method = "Loops.Shift";
            var original = il ? Emit(first) : null;
            var session = new AnalysisSession(il ? null : first, original);
            // All reachable entries finish in three backward jumps or fewer.
            // Intermediate cuts also describe unreachable, much longer runs.
            var bounded = session.AnalyzeTermination("Loops.Limited");
            if (!bounded.Complete || bounded.BackwardJumpBound != 3 ||
                bounded.Count(Return) != 1UL << 31 || bounded.Count(Overflow) != 1UL << 31 ||
                bounded.Count(Diverge) != 0 || bounded.Classify(1) != Overflow)
                throw new Exception($"Incomplete entry coverage: {bounded.Reason}");
            var summary = session.AnalyzeTermination(method);
            if (!summary.Complete || summary.Count(Diverge) != 1UL << 31 ||
                summary.Dependencies.Single().Kind != (il ? EvidenceKind.IL : EvidenceKind.Source) ||
                session.AnalyzeWords(method).Complete)
                throw new Exception($"Initial summary: {summary.Reason}");
            var same = session.Update(il ? null : first, original);
            if (!ReferenceEquals(same.AnalyzeTermination(method), summary) || same.Reused != 1)
                throw new Exception("Failed to reuse stable summary");
            var copy = il ? Emit(edited) : null;
            var update = same.Update(il ? null : edited, copy);
            var now = update.AnalyzeTermination(method);
            var clean = new AnalysisSession(il ? null : edited, copy).AnalyzeTermination(method);
            if (!now.Complete || now.Count(Return) != 1UL << 32 || now.Count(Diverge) != 0 ||
                update.Reused != 0 || !now.Dependencies.SequenceEqual(clean.Dependencies) ||
                now.Dependencies.SequenceEqual(summary.Dependencies) || now.BackwardJumpBound != clean.BackwardJumpBound)
                throw new Exception($"Invalidated shift: {now.Reason}");
            if (update.Update(il ? null : edited, copy, new(1)).AnalyzeTermination(method).Complete ||
                update.Update(il ? null : edited, copy, new(TimeLimit: TimeSpan.Zero)).AnalyzeTermination(method).Complete)
                throw new Exception("New budget reused a previous proof");
            try { _ = update.AnalyzeTermination(method, new(canceled: true)); }
            catch (OperationCanceledException) { continue; }
            throw new Exception("Cancellation ignored");
        }
    }

    internal static void Export(string sdk)
    {
        void Write(string name, TerminationSummary result)
        {
            if (!result.Complete) throw new InvalidOperationException(name + ": " + result.Reason);
            var sets = Enum.GetValues<TerminationKind>().Select(kind =>
            {
                var condition = result.Condition(kind);
                bool present = condition.TryGetExample(out int input);
                if (present != (result.Count(kind) != 0) || (present && result.Classify(input) != kind))
                    throw new Exception("Invalid example");
                return new { kind = kind.ToString(), condition.Root, condition.Nodes, condition.Count,
                    sample = present ? (int?)input : null };
            }).ToArray();
            Console.Error.WriteLine($"{name} bound={result.BackwardJumpBound} work={result.Work} cuts={result.CutPoints.Length}");
            Console.WriteLine(JsonSerializer.Serialize(new { name, sets }));
        }

        foreach (var (file, hash) in new[]
        {
            ("Microsoft.CodeAnalysis", "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70"),
            ("Microsoft.Build", "b7e46fc7e1400fde40e849073e8ee0accf30cb4a7a09dd208f59c5e1124cb2bf")
        })
        {
            var image = File.ReadAllBytes(Path.Combine(sdk, "DotnetTools", "dotnet-format", file + ".dll"));
            if (Convert.ToHexStringLower(SHA256.HashData(image)) != hash) throw new InvalidDataException(file);
            var session = new AnalysisSession(implementation: image);
            var result = session.AnalyzeTermination(Method);
            if (!result.Complete || result.Count(Return) != 1UL << 31 || result.Count(Overflow) != 0 ||
                result.Count(Diverge) != 1UL << 31 || result.BackwardJumpBound != 30 ||
                !result.CutPoints.SequenceEqual([Method + " IL_0000", Method + " IL_0004"]) ||
                result.Dependencies.Single().Version != hash || session.AnalyzeWords(Method).Complete)
                throw new Exception($"{file}: {result.Reason}");
            Write(file + "-Shift", result);
        }

        var source = Compile(Fixture);
        var options = AnalysisOptions.Offline;
        var csharp = new AnalysisSession(source, options: options);
        var il = new AnalysisSession(implementation: Emit(source), options: options);
        foreach (string method in new[] { "Shift", "Negate", "Rotate", "Bounded", "Nested", "Limited" })
        {
            Write("Source-" + method, csharp.AnalyzeTermination("Loops." + method));
            Write("IL-" + method, il.AnalyzeTermination("Loops." + method));
        }
    }
}
