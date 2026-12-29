using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

const string effect = "PURE001", partial = "PURE002", unknown = "PURE003";
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll")
    .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new PurityAnalyzer());
var passed = 0;

// Only the product's marker opts in. Use the same analyzer for every compilation,
// including corrections where method names and call sites remain unchanged.
await Check("opt in", """
    static int Unmarked() => State.Rate;
    [System.Diagnostics.Contracts.Pure] static int OtherMarker() => State.Rate;
    [Other.Pure] static int Lookalike() => State.Rate;
    """, helpers: "namespace Other { sealed class PureAttribute : System.Attribute { } }");
await Check("alias", "[Marker] static int Tax(int price) => price * State.Rate;",
    effect, "State.Rate", ["Tax", "reads", "State.Rate"]);
await Check("explicit input", "[Pure] static int Tax(int price, int rate) => price * rate;");
await Check("static write", "[Pure] static int Set(int rate) { State.Rate = rate; return rate; }",
    effect, "State.Rate", ["Set", "writes", "State.Rate"]);
await Check("mutable property", "[Pure] static int Tax(int price) => price * Settings.Rate;",
    effect, "Settings.Rate", helpers: "static class Settings { public static int Rate { get; set; } }");
await Check("static initializer and read", "static int rate = 3; [Pure] static int Tax() => rate;",
    effect, "rate");
await Check("clock", "[Pure] static long Elapsed(long start) => DateTime.Now.Ticks - start;",
    effect, "DateTime.Now");
await Check("clock input", "[Pure] static long Elapsed(long start, long now) => now - start;");
await Check("ticks", "[Pure] static int Tick() => Environment.TickCount;", effect, "Environment.TickCount");

const string total = "[Pure] static int Total(Line line) => Price.Cost(line);";
const string pricing = """
    static class Price { internal static int Cost(Line line) => line.Amount; }
    readonly record struct Line(int Price, int Quantity) { public int Amount => Price * Quantity; }
    """;
await Check("hidden getter", total, effect, "State.Rate", ["Total", "Cost", "Amount", "Rate"],
    helpers: pricing.Replace("Price * Quantity", "Price * Quantity * State.Rate"));
await Check("independent getter", total, helpers: pricing);
await Check("generated helper", "[Pure] static int Read() => Generated.Input();",
    effect, "State.Rate", ["Read", "Input", "Rate"],
    helpers: "static class Generated { public static int Input() => State.Rate; }", helperPath: "Model.g.cs");
await Check("constant in another type", "[Pure] static int Limit() => Settings.Maximum;",
    helpers: "static class Settings { public const int Maximum = 100; }");
await Check("locals", """
    [Pure] static int Limit(int x) { int n = x; if (n < 0) n = 0; return n; }
    [Pure] static bool Within(int min, int max) => min <= max && min > 0;
    """);
// Same integer rules as the inventory and shift examples, without their runtime dependencies.
await Check("stock and breaks", """
    [Pure] static bool Fits(int reserved, int quantity, int onHand) => reserved + quantity <= onHand;
    [Pure] static bool FitsShift(int start, int end, int breakMinutes) => breakMinutes <= end - start;
    """);

await Check("checked product", "[Pure] static int Cost(int p, int q) => checked(p * q);",
    partial, "p * q");
await Check("late widening", "[Pure] static long Cost(int p, int q) => checked((long)(p * q));",
    partial, "p * q");
await Check("early widening", "[Pure] static long Cost(int p, int q) => checked((long)p * q);");
await Check("decimal widening", "[Pure] static decimal Cost(int p, int q) => (decimal)p * q;");
await Check("checked by project", "[Pure] static int Add(int x, int y) => x + y;",
    partial, "x + y", checkOverflow: true);
await Check("unchecked", "[Pure] static int Add(int x, int y) => unchecked(x + y);", checkOverflow: true);
await Check("decimal", "[Pure] static decimal Cost(decimal price, int qty) => price * qty;",
    partial, "price * qty");
await Check("helper division", """
    [Pure] static int Price(int amount, int qty) => Divide(amount, qty);
    static int Divide(int p, int q) => p / q;
    """, partial, "p / q", ["Price", "Divide"]);
// Excluding zero still admits int.MinValue / -1.
await Check("exclude zero", "[Pure] static int Unit(int p, int q) => q == 0 ? 0 : p / q;",
    partial, "p / q");
await Check("positive divisor", "[Pure] static int Unit(int p, int q) => q > 0 ? p / q : 0;");
await Check("positive in else", "[Pure] static long Unit(long p, long q) => q <= 0 ? 0 : p / q;");
await Check("wrong branch", "[Pure] static int Unit(int p, int q) => q > 0 ? 0 : p / q;",
    partial, "p / q");
await Check("different divisor", "[Pure] static int Unit(int p, int q) => p > 0 ? p / q : 0;",
    partial, "p / q");
await Check("positive quantity and upper bound", """
    [Pure] static bool Within(int p, int q) => q <= 0 || p / q <= 100;
    [Pure] static int Limit(int x) => Math.Max(x, 0);
    """);
foreach (var expression in new[] { "q > 0 && p / q <= 10", "q >= 1 && p % q == 0",
                                   "q < 1 || p / q <= 10", "0 < q && p / q <= 10" })
    await Check(expression, $"[Pure] static bool Within(long p, long q) => {expression};");
foreach (var expression in new[] { "q > 0 & p / q <= 10", "q <= 0 | p / q <= 10",
                                   "q != 0 && p / q <= 10", "q >= 0 && p / q <= 10",
                                   "q > 0 || p / q <= 10", "p > 0 && p / q <= 10", "p / q <= 10 && q > 0" })
    await Check(expression, $"[Pure] static bool Within(int p, int q) => {expression};", partial, "p / q");
await Check("early return", """
    [Pure] static bool Within(int p, int q) { if (q <= 0) return false; return p / q <= 10; }
    [Pure] static bool Even(long p, long q) { if (q < 1) { return false; } return p % q == 0; }
    """);
foreach (var guard in new[] { "q == 0", "p <= 0", "q > 0", "q <= 0 && p > 0" })
    await Check(guard, $"[Pure] static bool Within(int p, int q) {{ if ({guard}) return false; return p / q <= 10; }}",
        partial, "p / q");
await Check("conditional exit", """
    [Pure] static bool Within(int p, int q) { if (q <= 0) { if (p > 0) return false; } return p / q <= 10; }
    """, partial, "p / q");
await Check("overwritten divisor", """
    [Pure] static int Unit(int p, int q) { if (q > 0) { q = 0; return p / q; } return 0; }
    """, unknown);
await Check("unguarded remainder", "[Pure] static long Rest(long p, long q) => p % q;", partial, "p % q");

await Check("integer limits", """
    [Pure] static int Clamp(int x) => Math.Max(0, Math.Min(x, 10));
    [Pure] static long Clamp(long x) => Math.Min(10L, Math.Max(0L, x));
    """);
await Check("decimal overload", "[Pure] static decimal Limit(decimal x) => Math.Min(x, 0m);", unknown);
await Check("effect in argument", "[Pure] static int Limit(int x) => Math.Max(x, State.Rate);", effect, "State.Rate");
await Check("partial argument", "[Pure] static long Limit(long x, long y) => Math.Min(x / y, 0L);", partial, "x / y");
const string shadow = """
    namespace System { public static class Math { public static int Max(int x, int y) => Environment.TickCount; } }
    """;
await Check("source namesake", "[Pure] static int Limit(int x) => System.Math.Max(x, 0);",
    effect, "Environment.TickCount", helpers: shadow);
using var image = new MemoryStream();
var emitted = CSharpCompilation.Create("Outside", [CSharpSyntaxTree.ParseText(shadow)], references,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(image);
if (!emitted.Success) throw new Exception(string.Join(", ", emitted.Diagnostics));
await Check("metadata namesake", "[Pure] static int Limit(int x) => Outside::System.Math.Max(x, 0);",
    unknown, external: MetadataReference.CreateFromImage(image.ToArray(), new MetadataReferenceProperties(aliases: ["Outside"])));

await Check("intercepted call", "[Pure] static int Use(int x) => Id(x); static int Id(int x) => x;",
    unknown, "Id(x)", intercept: true);
await Check("intercepted bound", "[Pure] static int Use(int x) => Math.Max(x, 0);",
    unknown, "Math.Max(x, 0)", intercept: true);

await Check("throw expression", """
    [Pure] static int Require(int x) => x > 0 ? x : throw new InvalidOperationException("positive only");
    """, partial);
await Check("throw statement", """
    [Pure] static int Require(int x) { if (x < 0) throw new ArgumentOutOfRangeException(nameof(x)); return x; }
    """, partial);
await Check("throwing helper", """
    [Pure] static int Require(int x) => x > 0 ? x : Fail();
    static int Fail() => throw new InvalidOperationException();
    """, partial, path: ["Require", "Fail"]);
await Check("name only", "[Pure] static int Fail() => throw new InvalidOperationException(nameof(State.Rate));",
    partial);
await Check("message reads state", "[Pure] static int Fail() => throw new InvalidOperationException(State.Rate.ToString());",
    effect, "State.Rate");
await Check("lookalike exception", "[Pure] static int Fail() => throw new Custom.InvalidOperationException();",
    unknown, helpers: "namespace Custom { sealed class InvalidOperationException : System.Exception { } }");
await Check("offset clock", "[Pure] static long Now() => DateTimeOffset.UtcNow.Ticks;",
    effect, "DateTimeOffset.UtcNow");
await Check("synchronized", """
    [Pure, System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]
    static int Id(int x) => x;
    """, unknown);

await Check("external", "[Pure] static int Magnitude(int x) => Math.Abs(x);", unknown);
await Check("recursion", """
    [Pure] static int A(int x) => B(x);
    static int B(int x) => A(x);
    """, unknown);
var chain = string.Concat(Enumerable.Range(0, 128).Select(i => $"static int F{i}() => F{i + 1}();"));
await Check("depth limit", "[Pure] static int Start() => F0();" + chain + "static int F128() => 1;",
    unknown, path: ["Start", "limit"]);
await Check("type initializer", "static Rules() { State.Rate = 3; } [Pure] static int Id(int x) => x;",
    unknown);
await Check("instance", "[Pure] int Id(int x) => x;", unknown);
await Check("local function", "static int Run() { [Pure] static int F() => 1; return F(); }", unknown);
await Check("unsupported parameter", "[Pure] static int Length(int[] xs) => xs.Length;", unknown);
await Check("unknown outranks partial", "[Pure] static int Price(int p, int q) => p / q + Math.Abs(p);",
    unknown);
await Check("effect outranks unknown", "[Pure] static int Price(int p, int q) => p / q + Math.Abs(p) + State.Rate;",
    effect, "State.Rate");
await Check("selective suppression", """
    #pragma warning disable PURE001
    [Pure] static int Legacy() => State.Rate;
    #pragma warning restore PURE001
    [Pure] static int CheckedAgain() => Environment.TickCount;
    """, effect, "Environment.TickCount");

Console.WriteLine($"PASS Purity analyzer contracts ({passed} cases)");

async Task Check(string name, string members, string? id = null, string? cause = null,
    string[]? path = null, string helpers = "", string helperPath = "Helpers.cs", bool checkOverflow = false,
    bool intercept = false, MetadataReference? external = null)
{
    var rules = $$"""
        using System;
        using Immutive.Purity;
        using Marker = Immutive.Purity.PureAttribute;
        class Rules
        {
            {{members}}
        }
        """;
    if (external != null) rules = "extern alias Outside;\n" + rules;
    var other = "static class State { public static int Rate; }\n" + helpers;
    var options = CSharpParseOptions.Default;
    if (intercept) options = options.WithFeatures([new("InterceptorsNamespaces", "Replaced")]);
    var input = CSharpCompilation.Create("Consumer",
        [CSharpSyntaxTree.ParseText(rules, options, "Rules.cs"), CSharpSyntaxTree.ParseText(other, options, helperPath)],
        references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: checkOverflow));
    if (external != null) input = input.AddReferences(external);
    if (intercept) input = Intercept(input, options);
    var driver = CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator()], parseOptions: options)
        .RunGeneratorsAndUpdateCompilation(input, out var output, out var generated);
    if (generated.Length != 0 || driver.GetRunResult().Results.Any(r => r.Exception != null) ||
        output.Assembly.GetTypeByMetadataName("Immutive.Purity.PureAttribute") is not
            { DeclaredAccessibility: Accessibility.Internal, IsSealed: true })
        throw new Exception($"{name}: marker generation failed. {string.Join(", ", generated)}");

    // Compiler errors or analyzer failures (e.g. AD0001) must never count as a successful refusal.
    var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length != 0) throw new Exception($"{name}: {string.Join(", ", errors.AsEnumerable())}");
    var actual = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
    var severity = id == partial ? DiagnosticSeverity.Info : DiagnosticSeverity.Warning;
    if (id == null ? actual.Length != 0 :
        actual.Length != 1 || actual[0].Id != id || actual[0].Severity != severity || !actual[0].Location.IsInSource)
        throw new Exception($"{name}: expected {id ?? "no diagnostic"}, got [{string.Join(", ", actual)}]");
    if (id != null)
    {
        var diagnostic = actual[0];
        var location = diagnostic.Location;
        var text = location.SourceTree!.GetText().ToString(location.SourceSpan);
        if (cause != null && text != cause)
            throw new Exception($"{name}: expected location '{cause}', got '{text}' from {diagnostic}");
        if (location.SourceTree.FilePath == helperPath && path is [var entry, ..] &&
            !diagnostic.AdditionalLocations.Any(l => l.SourceTree!.GetText().ToString(l.SourceSpan) == entry))
            throw new Exception($"{name}: missing related location for '{entry}'");
        var message = diagnostic.GetMessage();
        var offset = 0;
        foreach (var part in path ?? [])
        {
            var index = message.IndexOf(part, offset, StringComparison.Ordinal);
            if (index < 0) throw new Exception($"{name}: missing '{part}' in path. {diagnostic}");
            offset = index + part.Length;
        }
    }
    passed++;
}

// The compiler can replace a method with a different implementation after binding.
// Compute the location from the actual syntax, including line endings.
static CSharpCompilation Intercept(CSharpCompilation input, CSharpParseOptions options)
{
    var rules = input.SyntaxTrees.First();
    var call = rules.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Single();
    var location = input.GetSemanticModel(rules).GetInterceptableLocation(call)!;
    var parameters = string.Join(", ", call.ArgumentList.Arguments.Select((_, i) => $"int x{i}"));
    var source = $$"""
        namespace System.Runtime.CompilerServices {
            sealed class InterceptsLocationAttribute(int version, string data) : System.Attribute { }
        }
        namespace Replaced {
            static class Replacement {
                {{location.GetInterceptsLocationAttributeSyntax()}}
                public static int Substitute({{parameters}}) => System.Environment.TickCount;
            }
        }
        """;
    var result = input.AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, options, path: "Interceptor.cs"));
    if (result.GetSemanticModel(rules).GetInterceptorMethod(call)?.Name != "Substitute")
        throw new Exception("Interceptor did not bind. " + string.Join(", ", result.GetDiagnostics()));
    return result;
}
