using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// The consumer has no calls. Only its signatures require the implementation type.
internal static class HeapSchemaChecks
{
    internal static void Run()
    {
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true);
        byte[] Image(string declaration)
        {
            var library = CSharpCompilation.Create("Library",
                [CSharpSyntaxTree.ParseText("namespace N { " + declaration + " }")], [core], options);
            using var bytes = new MemoryStream();
            var result = library.Emit(bytes);
            if (!result.Success) throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
            return bytes.ToArray();
        }

        var original = Image("public sealed class Cell { }");
        var caller = CSharpCompilation.Create("Caller", [CSharpSyntaxTree.ParseText("""
            public static class Use
            {
                public static int Ignore(N.Cell x) => 1;
                public static N.Cell Empty() => null;
                public static N.Cell Id(N.Cell x) => x;
            }
            """)], [core, MetadataReference.CreateFromImage(original)], options);
        string[] keys = ["Use.Ignore(N.Cell)", "Use.Empty()", "Use.Id(N.Cell)"];
        void Check(AnalysisSession session, byte[] image)
        {
            string version = Convert.ToHexStringLower(SHA256.HashData(image));
            foreach (string key in keys)
            {
                var summary = session.AnalyzeHeap(key);
                if (!summary.Complete || summary.Dependencies.Where(d => d.Kind == EvidenceKind.ImplementationType)
                    .SingleOrDefault() is not { Method: "N.Cell" } type || type.Version != version)
                    throw new InvalidOperationException(summary.Reason ?? key + " lost its implementation type");
            }
        }

        var first = new AnalysisSession(caller, original);
        Check(first, original);
        var compatible = Image("public sealed class Cell { public int Value; }");
        var second = first.Update(caller, compatible);
        Check(second, compatible);
        Check(second.Update(caller, original), original);
        foreach (string declaration in new[] { "", "internal class Cell { }", "public struct Cell { }",
            "public static class Cell { }",
            "public class Cell { static Cell() { } }" })
        {
            var changed = second.Update(caller, Image(declaration));
            foreach (string key in keys)
                if (changed.AnalyzeHeap(key) is not { Complete: false, Reason.Length: > 0 })
                    throw new InvalidOperationException(key + " accepted invalid replacement: " + declaration);
        }
        Check(first, original);
    }
}
