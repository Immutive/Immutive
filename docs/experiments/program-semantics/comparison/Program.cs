using System.Collections.Immutable;
using System.Security.Cryptography;
using Immutive.Purity;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

// Feed identical declarations to all analyzers. Targets are never loaded or called.
const string fixture = """
public static class Counter
{
    public static int Step(ref int a, ref int b) { a = checked(a + 1); return b; }
    public static int Wrap(ref int a, ref int b) { a = unchecked(a + 1); return b; }
    public static int Saved(ref int a, ref int b) { int old = b; a = checked(a + 1); return old; }
    public static int Distinct(int x, int y) => Step(ref x, ref y);
    public static int Checked(int x) => checked(x + 1);
    public static int Unchecked(int x) => unchecked(x + 1);
    public static int Guard(int x) => x == int.MaxValue ? x : checked(x + 1);
    public static int Clock(int x) => System.Environment.TickCount;
}
public static class Usage
{
    public static int F(int x) => Counter.Step(ref x, ref x);
    public static int FWrap(int x) => Counter.Wrap(ref x, ref x);
}
""";

const string policy = """
global using System;
global using System.Linq;
global using System.Threading;
global using System.Collections.Generic;
global using System.Collections.Immutable;
global using Immutive.Purity;
[assembly: PureByDefault]
""";
var root = args[0];
var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(file => Path.GetDirectoryName(file) == runtime)
    .Order(StringComparer.Ordinal).Select(file => MetadataReference.CreateFromFile(file)).ToArray();
Console.WriteLine($"Roslyn {typeof(CSharpCompilation).Assembly.GetName().Version}, runtime {Environment.Version}");
await Check("Synthetic", [CSharpSyntaxTree.ParseText(fixture, path: "Fixture.cs")],
    ["Counter.Step", "Counter.Wrap", "Counter.Saved", "Counter.Distinct", "Counter.Checked", "Counter.Unchecked",
     "Counter.Guard", "Counter.Clock", "Usage.F", "Usage.FWrap"]);
int split = fixture.IndexOf("public static class Usage", StringComparison.Ordinal);
var dependency = await Check("Counters", [CSharpSyntaxTree.ParseText(fixture[..split], path: "Counter.cs")], []);
await Check("Mixed", [CSharpSyntaxTree.ParseText(fixture[split..], path: "Usage.cs")], ["Usage.F", "Usage.FWrap"], dependency);
const string keyMethod = "Immutive.ValueCollections.Benchmarks.Inputs.Key";
await Check("ValueCollections", [Read("ValueCollections/benchmarks/Shared/Inputs.cs")], [keyMethod]);
// Use the same ordinary method body as Purity's project-reference tests.
const string prices = "Purity/tests/Contracts/References.cs";
var price = Read(prices).GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>()
    .Single(v => v.Identifier.ValueText == "ordinary").Initializer?.Value as LiteralExpressionSyntax
    ?? throw new Exception("Missing Purity Price fixture");
await Check("PurityPrice", [CSharpSyntaxTree.ParseText($"public static class Cost {{ {price.Token.ValueText} }}",
    path: "Cost.cs")], ["Cost.Price"]);
await Check("Interning", [Read("Interning/src/Immutive.Interning/Contract.cs"),
    Read("Interning/src/Immutive.Interning/InterningContext.cs")], ["Immutive.Interning.StructuralBits.Hash"]);
await Check("PurityExamples", [Read("Purity/examples/ReplayRules/Program.cs", "Sampling"),
    Read("Purity/examples/SnapshotRules/Program.cs", "Orders")], ["Sampling.Replay", "Orders.Limit"]);

if (args.Length == 2)
{
    // No redistribution of external sources. The fixture includes every public, all-int
    // overload returning int in the pinned Math.cs, including unsupported operations.
    var bytes = File.ReadAllBytes(args[1]);
    if (Convert.ToHexStringLower(SHA256.HashData(bytes)) !=
        "e035f085f2e5ad00ec17548420bcde3ae3a97c54da890b6399d15a2e4846de02")
        throw new ArgumentException("Use the pinned dotnet/runtime Math.cs");
    var methods = CSharpSyntaxTree.ParseText(System.Text.Encoding.UTF8.GetString(bytes)).GetRoot()
        .DescendantNodes().OfType<MethodDeclarationSyntax>()
        .Where(m => m.ReturnType.ToString() == "int" && m.Modifiers.Any(SyntaxKind.PublicKeyword)
            && m.Modifiers.Any(SyntaxKind.StaticKeyword) && m.ParameterList.Parameters.Count > 0
            && m.ParameterList.Parameters.All(p => p.Type?.ToString() == "int")).ToArray();
    var names = methods.Select(m => "Operations." + m.Identifier.ValueText).ToArray();
    if (!names.SequenceEqual(["Operations.Abs", "Operations.DivRem", "Operations.Clamp",
        "Operations.Max", "Operations.Min", "Operations.Sign"])) throw new Exception("Unexpected methods");
    var code = "public static class Operations {\n" +
        string.Join("\n", methods.Select(m => m.WithAttributeLists(default).ToString())) + """
        static void ThrowNegateTwosCompOverflow() => throw new OverflowException();
        static void ThrowMinMaxException(int min, int max) => throw new ArgumentException();
        }
        """;
    await Check("RuntimeMath", [CSharpSyntaxTree.ParseText(code, path: "Operations.cs")], names);
}

SyntaxTree Read(string path, string? type = null)
{
    var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "products", path)), path: path);
    if (type == null) return tree;
    var declaration = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == type);
    return CSharpSyntaxTree.ParseText(declaration.ToFullString(), path: path);
}

async Task<byte[]> Check(string name, SyntaxTree[] trees, string[] select, byte[]? dependency = null)
{
    var compilation = CSharpCompilation.Create(name, [.. trees, CSharpSyntaxTree.ParseText(policy, path: "Policy.cs")],
        references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release,
            deterministic: true, nullableContextOptions: NullableContextOptions.Enable));
    if (dependency != null) compilation = compilation.AddReferences(MetadataReference.CreateFromImage(dependency));
    CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics);
    if (!generatorDiagnostics.IsEmpty) throw new Exception(string.Join("\n", generatorDiagnostics));
    using var stream = new MemoryStream();
    var emission = output.Emit(stream);
    if (!emission.Success) throw new Exception(string.Join("\n", emission.Diagnostics));
    var image = stream.ToArray();
    Console.WriteLine($"{name} {Convert.ToHexStringLower(SHA256.HashData(image))}");
    if (select.Length == 0) return image;
    var bytes = ImmutableArray.CreateRange(image);
    var source = new AnalysisSession((CSharpCompilation)output, dependency);
    var il = new AnalysisSession(implementation: image);
    var diagnostics = await output.WithAnalyzers([new PurityAnalyzer()]).GetAnalyzerDiagnosticsAsync();
    if (diagnostics.Any(d => !d.Id.StartsWith("PURE", StringComparison.Ordinal))) throw new Exception(string.Join("\n", diagnostics));
    foreach (var key in select)
    {
        int dot = key.LastIndexOf('.');
        string type = key[..dot], method = key[(dot + 1)..];
        var declaration = output.Assembly.GetTypeByMetadataName(type)!.GetMembers(method).Single().DeclaringSyntaxReferences.Single();
        var matches = diagnostics.Where(d => d.Location.SourceTree == declaration.SyntaxTree &&
            declaration.Span.Contains(d.Location.SourceSpan)).OrderBy(d => d.Location.SourceSpan.Start).ToArray();
        var checkBody = LeafBody.Inspect(bytes, type, method);
        if (key == "Counter.Clock" && !matches.Any(d => d.Id == "PURE001") ||
            key == "Counter.Unchecked" && checkBody != "within-subset")
            throw new Exception($"Missing Purity control result for {key}");
        Console.WriteLine($"{key}  {checkBody}  " +
            (matches.Length == 0 ? "-" : string.Join(" | ", matches.Select(d => $"{d.Id} {d.Severity} {d.GetMessage()}"))));
        var s = source.Analyze(key);
        var i = il.Analyze(key);
        var comparison = s.Compare(i).Verdict;
        Console.WriteLine($"  {(dependency == null ? "source" : "mixed")} {Describe(s)} | IL {Describe(i)} | comparison {comparison}");
        if (key is keyMethod or "Cost.Price")
        {
            if (checkBody != "within-subset" || matches.Length != 0 || comparison != Verdict.Unknown ||
                s.Reason?.StartsWith("Non-translation arithmetic", StringComparison.Ordinal) != true ||
                i.Reason?.StartsWith("Non-translation arithmetic", StringComparison.Ordinal) != true)
                throw new Exception($"Review multiplication baseline for {key}");
            if (key == keyMethod) CheckMultiplier(key, source, il, 16777619, Verdict.Proved);
            else CheckMultiplier(key, source, il, 2, Verdict.Refuted);
        }
        if (key is "Counter.Checked" or "Counter.Clock")
        {
            // A wrapping formula cannot represent an exceptional exit or a clock read.
            var a = source.AnalyzeAffine(key);
            var b = il.AnalyzeAffine(key);
            if (a.Complete || b.Complete || a.CoversAllInt32 != Verdict.Unknown ||
                b.CoversAllInt32 != Verdict.Unknown || a.Compare(b).Verdict != Verdict.Unknown)
                throw new Exception($"Unexpected affine guarantee for {key}");
        }
        if (name is "Synthetic" or "Mixed")
        {
            Validate(key, s);
            if (dependency == null)
            {
                Validate(key, i);
                if (s.Complete && comparison != Verdict.Proved) throw new Exception($"Source/IL mismatch for {key}");
            }
        }
        if (name == "RuntimeMath")
        {
            if (method is "Min" or "Max")
            {
                if (comparison != Verdict.Proved) throw new Exception($"Differential failure for {key}");
                int[] edges = [int.MinValue, -1, 0, 1, int.MaxValue];
                foreach (int a in edges)
                foreach (int b in edges)
                {
                    int expected = (method == "Max") == (a > b) ? a : b;
                    if (s.Evaluate([a, b]).ReturnValue != expected || i.Evaluate([a, b]).ReturnValue != expected)
                        throw new Exception("Order oracle mismatch");
                }
            }
            else if (s.Complete || i.Complete) throw new Exception($"Review newly supported {key}");
        }
        if (key == "Orders.Limit")
        {
            if (s.Complete || i.Complete) throw new Exception("Unexpected implicit trust of an external call");
            CheckClamp((CSharpCompilation)output, image);
        }
    }
    return image;
}

static void CheckMultiplier(string key, AnalysisSession source, AnalysisSession il, int factor, Verdict coverage)
{
    var a = source.AnalyzeAffine(key);
    var b = il.AnalyzeAffine(key);
    var comparison = a.Compare(b).Verdict;
    if (comparison != Verdict.Proved)
        throw new Exception($"{key} affine comparison {comparison}, source {a.Reason}, IL {b.Reason}");

    // An odd multiplier is invertible modulo 2^32. Doubling instead maps both
    // zero and Int32.MinValue to zero. Samples below check signed evaluation.
    var inputs = new HashSet<int> { int.MinValue, int.MinValue + 1, -1, 0, 1, int.MaxValue - 1, int.MaxValue };
    for (long boundary = 1L << 31; boundary <= (1L << 31) * factor; boundary *= 2)
    {
        long first = (boundary + factor - 1) / factor;
        for (long x = first - 1; x <= first + 1; x++)
        {
            if (x <= int.MaxValue) inputs.Add((int)x);
            if (-x >= int.MinValue) inputs.Add((int)-x);
        }
    }
    foreach (var summary in new[] { a, b })
    {
        if (!summary.Complete || !summary.Coefficients.SequenceEqual([factor]) || summary.Constant != 0 ||
            summary.CoversAllInt32 != coverage)
            throw new Exception($"Unexpected affine relation or coverage for {key}");
        foreach (int input in inputs)
        {
            // Compute the full product in Int64 and choose its signed residue.
            const long modulus = 1L << 32;
            long residue = ((long)input * factor) % modulus;
            if (residue > int.MaxValue) residue -= modulus;
            if (residue < int.MinValue) residue += modulus;
            if (summary.Evaluate([input]) != checked((int)residue))
                throw new Exception($"Signed wrap mismatch for {key}({input})");
        }
    }
    Console.WriteLine($"  affine x * {factor}, source/IL {comparison}, covers Int32 {coverage}, {inputs.Count} samples per input path");
}

static void CheckClamp(CSharpCompilation compilation, byte[] image)
{
    const string key = "Orders.Limit";
    var options = new AnalysisOptions(TrustMathClamp: true);
    var source = new AnalysisSession(compilation, options: options).Analyze(key);
    var il = new AnalysisSession(implementation: image, options: options).Analyze(key);
    var comparison = source.Compare(il).Verdict;
    Console.WriteLine($"  TrustMathClamp source {Describe(source)} | IL {Describe(il)} | comparison {comparison}");
    if (comparison != Verdict.Proved) throw new Exception("Clamp model mismatch");

    // Derive the expected value directly from the order on Int32. Passing the
    // invalid interval to Math.Clamp would throw, but Orders.Limit returns 0.
    int[] edges = [int.MinValue, -1, 0, 1, int.MaxValue];
    foreach (var summary in new[] { source, il })
    {
        if (!summary.Dependencies.Any(d => d.Kind == EvidenceKind.TrustedContract))
            throw new Exception("Missing Clamp contract evidence");
        if (summary.Throws != Frequency.Never || summary.ExternalReads != Frequency.Never ||
            summary.ExternalWrites != Frequency.Never) throw new Exception("Unexpected Clamp effect");
        foreach (int value in edges)
        foreach (int min in edges)
        foreach (int max in edges)
        {
            int expected = min > max ? 0 : value < min ? min : value > max ? max : value;
            if (summary.Evaluate([value, min, max]).ReturnValue != expected)
                throw new Exception($"Wrong result for {key}({value}, {min}, {max})");
        }
    }
    Console.WriteLine("  Clamp boundary cases passed (125 source, 125 IL)");
}

static string Describe(Summary summary) => summary.Complete
    ? $"writes={summary.ExternalWrites} reads={summary.ExternalReads} throws={summary.Throws}"
    : "unknown " + summary.Reason;

// The checked store happens only after a successful addition. A caller's
// value parameters name private copies, even if both refs point at one copy.
static void Validate(string key, Summary summary)
{
    var expected = key switch
    {
        "Counter.Step" or "Counter.Saved" => (Frequency.May, Frequency.Must, Frequency.May),
        "Counter.Wrap" => (Frequency.Must, Frequency.Must, Frequency.Never),
        "Counter.Checked" or "Counter.Distinct" or "Usage.F" => (Frequency.Never, Frequency.Never, Frequency.May),
        "Counter.Unchecked" or "Counter.Guard" or "Usage.FWrap" => (Frequency.Never, Frequency.Never, Frequency.Never),
        "Counter.Clock" => (Frequency.Unknown, Frequency.Unknown, Frequency.Unknown),
        _ => throw new ArgumentOutOfRangeException(nameof(key))
    };
    if ((summary.ExternalWrites, summary.ExternalReads, summary.Throws) != expected)
        throw new Exception($"Unexpected effects for {key}");
    if (key is "Usage.F" or "Usage.FWrap" && (summary.Evaluate([41]).ReturnValue != 42 ||
        summary.Evaluate([int.MaxValue]).ReturnValue != (key == "Usage.F" ? (int?)null : int.MinValue)))
        throw new Exception($"Unexpected alias result for {key}");
}
