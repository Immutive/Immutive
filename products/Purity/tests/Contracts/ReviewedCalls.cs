using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;

// A claim produced by the optional tool is an assumption, even if the
// analyzer sees an implementation DLL with exactly that module ID.
internal static class ReviewedCalls
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const string body = "public static long Cost(long n, long rate) => n * rate;";
        var original = Build(body);
        var changed = Build("public static long Cost(long n, long rate) => n + System.Environment.TickCount;");
        var reference = Build(body, reference: true);
        var declaration = Claim(original);
        await Check(original, "", "PURE003");
        await Check(original, declaration, "PURE005");
        await Check(changed, declaration, "PURE003", "PURE004");
        await Check(reference, declaration, "PURE003", "PURE004");
        await Check(original, declaration, "PURE005");
        const string forward = "public static long Cost(long n, long rate) => Multiply(n, rate);";
        var viaHelper = Build(forward + "static long Multiply(long n, long rate) => n * rate;");
        var edited = Build(forward + "static long Multiply(long n, long rate) => System.Environment.TickCount;");
        var reviewed = Claim(viaHelper);
        await Check(viaHelper, reviewed, "PURE005");
        await Check(edited, reviewed, "PURE003", "PURE004");
        Claim(edited, "operation");
        await Check(viaHelper, reviewed, "PURE005");
        Claim(changed, "operation");
        Claim(reference, "reference");
        Claim(Build(body + "static Rules() { }"), "initializer");
        Claim(Build(body + "public static int Cost(int x) => x;"), "method");
        Claim(Build("public static long Cost(long n, long rate) => checked(n * rate);"), "operation");
        Claim(Build("public static long Cost(long n, long rate) => n / rate;"), "operation");
        Claim(Build(body, owner: "見積"), "identifier", owner: "見積");
        var exact = Claim(Build("public static uint Cost(bool a, int b, uint c, long d, ulong e, string f) => c;"));
        if (!exact.Contains("typeof(bool), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(string),"))
            throw new Exception("Do not derive a parameter list from stack widths.");
        Console.WriteLine("PASS reviewed DLL assumptions, changed input, stale module and reference assembly");

        static string Claim(ImmutableArray<byte> image, string expected = "within-subset", string owner = "Rules")
        {
            var result = LeafBody.Review(image, "class." + owner, "Cost", out string? text);
            if (result != expected || (text != null) != (expected == "within-subset"))
                throw new Exception($"Expected {expected}, got {result} with declaration {text}");
            return text ?? "";
        }

        ImmutableArray<byte> Build(string member, bool reference = false, string owner = "Rules")
        {
            var tree = CSharpSyntaxTree.ParseText($"namespace @class; public static class {owner} {{ {member} }}");
            var producer = CSharpCompilation.Create("Supplier", [tree], framework, new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
            using var file = new MemoryStream();
            var emit = producer.Emit(file, options: new EmitOptions(metadataOnly: reference, includePrivateMembers: !reference));
            if (!emit.Success) throw new Exception(string.Join(", ", emit.Diagnostics));
            return ImmutableArray.Create(file.ToArray());
        }

        async Task Check(ImmutableArray<byte> image, string assumption, params string[] expected)
        {
            var source = CSharpSyntaxTree.ParseText(assumption + """

                static class Client
                {
                    [Immutive.Purity.Pure]
                    public static long Total(long n) => @class.Rules.Cost(n, 2);
                }
                """);
            var client = CSharpCompilation.Create("Client", [source], framework.Append(MetadataReference.CreateFromImage(image)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(client, out var test, out _);
            var errors = test.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length != 0) throw new Exception(string.Join(", ", errors.AsEnumerable()));
            var diagnostics = await test.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (!diagnostics.Select(d => d.Id).Order().SequenceEqual(expected))
                throw new Exception($"Expected {string.Join(", ", expected)}, got {string.Join(", ", diagnostics)}");
        }
    }
}
