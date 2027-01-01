using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class WordValidation
{
    // Only this comparison fixes a particular SDK artifact. The library receives
    // the complete PE bytes and the normal source compilation without fixture hints.
    internal static void Export(string sdkImage, string sourceFile)
    {
        var json = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        foreach (var (name, s) in Read(sdkImage, sourceFile))
            Console.WriteLine(JsonSerializer.Serialize(new { name, kind = s.Kind, nodes = s.Nodes, exits = s.Exits }, json));
    }

    internal static Dictionary<string, WordSummary> Read(string sdkImage, string sourceFile)
    {
        var summaries = new Dictionary<string, WordSummary>();
        void Write(string name, WordSummary s)
        {
            if (!s.Complete) throw new InvalidOperationException(s.Reason);
            summaries.Add(name, s);
        }
        byte[] image = File.ReadAllBytes(sdkImage);
        if (Convert.ToHexStringLower(SHA256.HashData(image)) !=
            "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70")
            throw new InvalidDataException("Expected the SDK 10.0.405 dotnet-format implementation");
        var il = new AnalysisSession(implementation: image);
        const string align = "Roslyn.Utilities.BitArithmeticUtilities.Align";
        if (il.AnalyzeWords(align).Complete) throw new Exception("ambiguous target");
        Write("align-int", il.AnalyzeWords(align + "(int,int)"));
        Write("align-uint", il.AnalyzeWords(align + "(uint,uint)"));

        const string key = "Immutive.StructuralView.Engine.InspectionRuntime.TakeLowestBit(ref ulong)";
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(sourceFile), path: sourceFile);
        foreach (bool check in new[] { false, true })
        {
            var compilation = CSharpCompilation.Create("Fixture",
                [tree, CSharpSyntaxTree.ParseText("global using System.Collections.Generic;")],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                    optimizationLevel: OptimizationLevel.Release, checkOverflow: check));
            using var stream = new MemoryStream();
            var emit = compilation.Emit(stream);
            if (!emit.Success) throw new Exception(string.Join("\n", emit.Diagnostics));
            var name = check ? "bits-checked-" : "bits-";
            Write(name + "source", new AnalysisSession(compilation).AnalyzeWords(key));
            Write(name + "IL", new AnalysisSession(implementation: stream.ToArray()).AnalyzeWords(key));
        }
        return summaries;
    }
}
