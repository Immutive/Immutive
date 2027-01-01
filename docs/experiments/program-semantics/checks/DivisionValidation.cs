using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class DivisionValidation
{
    internal static void Export(string sdk)
    {
        var json = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        void Write(string name, WordSummary s)
        {
            if (!s.Complete || s.RequiredInitialization != null) throw new Exception(name + " " + s.Reason);
            Console.WriteLine(JsonSerializer.Serialize(new { name, kind = s.Kind, nodes = s.Nodes, exits = s.Exits }, json));
        }
        AnalysisSession Read(string file, string expected)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(sdk, "DotnetTools", "dotnet-format", file));
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != expected) throw new InvalidDataException(file);
            return new(implementation: bytes);
        }
        const string roslyn = "Microsoft.CodeAnalysis.Collections.Internal.BitHelper.ToIntArrayLength(int)";
        const string build = "Microsoft.Build.Collections.BitHelper.ToIntArrayLength(int)";
        var compiler = Read("Microsoft.CodeAnalysis.dll", "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70");
        var msbuild = Read("Microsoft.Build.dll", "b7e46fc7e1400fde40e849073e8ee0accf30cb4a7a09dd208f59c5e1124cb2bf");
        var actual = compiler.AnalyzeWords(roslyn);
        Write("sdk-roslyn", actual);
        Write("sdk-build", msbuild.AnalyzeWords(build));
        Write("sdk-build-roslyn", msbuild.AnalyzeWords(roslyn));

        var cases = new List<(string Name, string Declaration)>();
        foreach (var (type, suffix, max) in new[] { ("int", "", 30), ("uint", "U", 31),
            ("long", "L", 62), ("ulong", "UL", 63) })
        foreach (var (operation, sign) in new[] { ("quotient", "/"), ("remainder", "%") })
        foreach (var (label, shift) in new[] { ("1", 1), ("5", 5), ("max", max) })
        {
            string method = $"static {type} M{cases.Count}({type} x) => x {sign} {1UL << shift}{suffix};";
            cases.Add(($"div-{type}-{operation}-{label}", method));
        }

        // A tempting replacement overflows in the last 31 positive positions.
        string code = "static class Divide {\n" + string.Join("\n", cases.Select(c => c.Declaration)) + """
                static int Short(int x) => x <= 0 ? 0 : unchecked(x + 31) / 32;
            }
            """;
        var source = CSharpCompilation.Create("Division", [CSharpSyntaxTree.ParseText(code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var session = new AnalysisSession(source);
        for (int i = 0; i < cases.Count; i++) Write(cases[i].Name, session.AnalyzeWords($"Divide.M{i}"));
        var alternative = session.AnalyzeWords("Divide.Short");
        var budget = AnalysisOptions.Offline;
        var condition = actual.SubstitutionCondition(alternative, 0, options: budget);
        var comparison = actual.Compare(alternative, options: budget);
        if (condition.Count != (1UL << 32) - 31 || !condition.Accepts(int.MaxValue - 31) ||
            Enumerable.Range(0, 31).Any(i => condition.Accepts(int.MaxValue - i)) ||
            comparison.Verdict != Verdict.Refuted ||
            comparison.Counterexample!.InputBits[0] <= int.MaxValue - 31 ||
            comparison.Counterexample.Replay<int>(actual).ReturnValue == comparison.Counterexample.Replay<int>(alternative).ReturnValue)
            throw new Exception("Invalid short replacement " + (condition.Reason ?? comparison.Reason));
        Console.Error.WriteLine($"short replacement: {condition.Count} valid, {condition.Nodes.Length} tests, " +
            $"{condition.Evidence.Work} work, witness {comparison.Counterexample.InputBits[0]}");
    }
}
