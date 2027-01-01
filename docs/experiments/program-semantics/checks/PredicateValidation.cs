using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.PredicateOutcome;

internal static class PredicateValidation
{
    private const string Attributes = """
        sealed class GenerateInvariantFactoryAttribute : System.Attribute { }
        sealed class InvariantAttribute : System.Attribute { public InvariantAttribute(params string[] names) { } }
        sealed class RangeAttribute : System.Attribute { public RangeAttribute(int min, int max) { } }
        """;

    // The two literal bodies of finite.py contain plain C# with no escapes.
    // Pin their concatenation independently of unrelated Python test changes.
    private static string ReadModels(string finite)
    {
        string file = File.ReadAllText(finite).ReplaceLineEndings("\n");
        string Literal(string prefix)
        {
            string opening = "\n" + prefix + "\"\"\"";
            int start = file.IndexOf(opening, StringComparison.Ordinal);
            if (start < 0 || start != file.LastIndexOf(opening, StringComparison.Ordinal))
                throw new InvalidDataException("Expected a single " + prefix + "literal");
            start += opening.Length;
            int end = file.IndexOf("\"\"\"", start, StringComparison.Ordinal);
            if (end < 0 || end + 3 >= file.Length || file[end + 3] != '\n')
                throw new InvalidDataException("Unexpected end of " + prefix + "literal");
            return file[start..end];
        }
        string models = Literal("QUOTE = ") + Literal("MODELS = QUOTE + ");
        if (Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(models))) !=
            "7ddc8e906d0f0d9598c502d4012eb4b467350ac3b52aeb9e69e959ac6c51ff2d")
            throw new InvalidDataException("Review the changed Invariants fixture");
        return models;
    }

    internal static void Export(string finite, string sdk)
    {
        var source = CSharpCompilation.Create("Finite",
            [CSharpSyntaxTree.ParseText(ReadModels(finite), path: "Models.cs"),
             CSharpSyntaxTree.ParseText(Attributes, path: "Attributes.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var rules = source.Assembly.GlobalNamespace.GetTypeMembers()
            .SelectMany(t => t.GetMembers().OfType<IMethodSymbol>())
            .Where(m => m.GetAttributes().Any(a => a.AttributeClass?.Name == "InvariantAttribute"))
            .Select(m => $"{m.ContainingType.Name}.{m.Name}").Order(StringComparer.Ordinal).ToArray();
        if (rules is not ["Access.Valid", "Meter.Edge", "Meter.Precision", "OptionalLimit.Valid", "Quote.Credit", "Quote.Registered"])
            throw new InvalidDataException("Expected six invariant methods");
        var lines = new List<string>();
        Check("Source", new(source));
        foreach (var mode in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            using var image = new MemoryStream();
            var result = source.WithOptions(source.Options.WithOptimizationLevel(mode)).Emit(image);
            if (!result.Success) throw new InvalidDataException(string.Join("\n", result.Diagnostics));
            Check(mode.ToString(), new(implementation: image.ToArray()));
        }
        var common = Image("Microsoft.CodeAnalysis", "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70");
        var csharp = Image("Microsoft.CodeAnalysis.CSharp", "2aa6967987b536528e2711f97d79e785123333176869d5d88296898ec712f7f2");
        Add(common, "CompilationOptions.IsValidFileAlignment");
        Add(common, "CodeGen.SwitchStringJumpTableEmitter.ShouldGenerateHashTableSwitch");
        Add(csharp, "CSharp.CSharpExtensions.IsCSharpKind");
        Add(csharp, "CSharp.Symbols.SymbolCompletionState.HasAtMostOneBitSet");

        Add(common, "PEModule.IsValidComInterfaceType", true);
        Add(common, "PEModule.IsArrayNull", conditional: true, unsigned: true);
        Add(common, "Emit.EmitOptions.IsValidFileAlignment", true);
        Add(csharp, "CSharp.Syntax.InternalSyntax.Lexer.MatchesProductionForXmlChar", conditional: true, unsigned: true);

        AnalysisSession Image(string assembly, string hash)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(sdk, "DotnetTools", "dotnet-format", assembly + ".dll"));
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != hash)
                throw new InvalidDataException("Review SDK assembly " + assembly);
            return new(implementation: bytes);
        }

        void Add(AnalysisSession session, string method, bool conditional = false, bool unsigned = false)
        {
            string key = "Microsoft.CodeAnalysis." + method + (unsigned ? "(uint)" : "(int)");
            var ordinary = session.AnalyzePredicate(key);
            var summary = conditional ? session.AnalyzePredicateAfterInitialization(key) : ordinary;
            if (!summary.Complete || summary.Kind != (unsigned ? WordKind.UInt32 : WordKind.Int32) ||
                ordinary.Complete == conditional || (summary.RequiredInitialization != null) != conditional)
                throw new InvalidDataException($"{method}: {summary.Reason}");
            string label = (conditional ? "Initialized-" : "SDK-") + method.Split('.')[^1];
            lines.Add(unsigned ? Serialize<uint>(label, summary) : Serialize<int>(label, summary));
        }

        foreach (string line in lines) Console.WriteLine(line);

        void Check(string route, AnalysisSession session)
        {
            // Select unsupported signatures by name so parsing a type selector
            // cannot by itself cause the expected rejection.
            foreach (string key in rules.Except(["Meter.Edge", "Quote.Registered"]))
            {
                var rejected = session.AnalyzePredicate(key);
                string reason = (route == "Source", key == "Quote.Credit") switch
                {
                    (true, true) => "expected bool with one by-value integer",
                    (true, false) => "unsupported method",
                    (false, true) => "expected bool with one integer parameter",
                    _ => "expected one by-value integer"
                };
                if (rejected.Complete || rejected.Reason?.EndsWith(": " + reason, StringComparison.Ordinal) != true)
                    throw new InvalidOperationException($"{route} unexpected result for {key}: {rejected.Reason}");
                try { _ = rejected.Condition(True); }
                catch (InvalidOperationException) { continue; }
                throw new InvalidOperationException($"{route} exposed a partial condition for {key}");
            }
            lines.Add(Validate(route + "-Registered", session.AnalyzePredicate("Quote.Registered(long)"), true));
            lines.Add(Validate(route + "-Edge", session.AnalyzePredicate("Meter.Edge(long)"), false));
        }
    }

    private static string Validate(string name, PredicateSummary result, bool registered)
    {
        if (!result.Complete || result.Kind != WordKind.Int64 ||
            result.Method != (registered ? "Quote.Registered(long)" : "Meter.Edge(long)"))
            throw new InvalidOperationException($"{name} failed: {result.Reason}");
        UInt128 all = UInt128.One << 64;
        UInt128 accepted = registered ? (UInt128)long.MaxValue : 2;
        long[] points = [long.MinValue, long.MinValue + 1, -4_000_000_001, -1, 0, 1,
            4_000_000_001, long.MaxValue - 1, long.MaxValue];
        PredicateOutcome Expected(long x) => (registered ? x >= 1 : x is long.MinValue or long.MaxValue) ? True : False;

        foreach (var kind in new[] { True, False, Overflow })
        {
            var set = result.Condition(kind);
            var count = result.Count(kind);
            UInt128 expected = kind == True ? accepted : kind == False ? all - accepted : 0;
            bool present = set.TryGetExample(out long input);
            if (set.Kind != result.Kind || set.Count != expected || count != expected || present != (count != 0) ||
                (present && (Expected(input) != kind || result.Classify(input) != kind || !set.Contains(input))) ||
                points.Any(x => result.Classify(x) != Expected(x) || set.Contains(x) != (Expected(x) == kind)))
                throw new InvalidOperationException($"{name} inconsistent {kind} set");
        }
        return Serialize<long>(name, result);
    }

    private static string Serialize<T>(string name, PredicateSummary result) where T : unmanaged, IBinaryInteger<T>
    {
        var sets = new[] { True, False, Overflow }.Select(kind =>
        {
            var set = result.Condition(kind);
            bool present = set.TryGetExample(out T input);
            return new { kind = kind.ToString(), set.Root, set.Nodes,
                Count = set.Count.ToString(CultureInfo.InvariantCulture), sample = present ? (T?)input : null };
        }).ToArray();
        return JsonSerializer.Serialize(new { name, result.RequiredInitialization, sets });
    }
}
