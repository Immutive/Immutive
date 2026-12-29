using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Flow
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var additional = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Linq.dll" or "System.Collections.Immutable.dll" or "System.Collections.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        var baseline = CSharpCompilation.Create("Flow", references: framework.Concat(additional),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        const string effect = "PURE001", risk = "PURE002", unknown = "PURE003";
        int passed = 0;
        foreach (var (shape, size, invalid) in new[]
        {
            ("ImmutableArray<int>", "Length", "a.IsDefault"),
            ("ImmutableList<int>", "Count", "a is null")
        })
        {
            string signature = $"[Pure] static int At({shape} a, {shape} b, int i, int j) ";
            string before = signature + "{ if (" + invalid + ") return 0; ";
            string length = "a." + size;
            await Check("guarded first " + shape, signature + $"=> {invalid} || {length} == 0 ? 0 : a[0];");
            await Check("minimum after size test " + shape, before + $"return {length} > 0 ? a.Min() : 0; }}");
            await Check("fold after size test " + shape, before + $"return {length} > 0 ? a.Aggregate((x,y) => x + y) : 0; }}");
            await Check("filter loses size " + shape, before + $"return {length} > 0 ? a.Where(x => x > 0).Max() : 0; }}", risk);
            await Check("switch by size " + shape, before + $"return {length} switch {{ 0 => 0, _ => a[0] }}; }}");
            await Check("size pattern " + shape, before + $"return {length} is > 1 ? a[1] : 0; }}");
            await Check("index pattern " + shape, before + $"return i is >= 0 && i < {length} ? a[i] : 0; }}");
            await Check("negative index pattern " + shape, before + $"return i is >= -1 && i < {length} ? a[i] : 0; }}", risk);
            await Check("count nonzero " + shape, before + $"return 0 != {length} ? a[0] : 0; }}");
            await Check("guarded second " + shape, before + $"return {length} >= 2 ? a[1] : 0; }}");
            await Check("guarded constant outside " + shape, before + $"return {length} >= 2 ? a[2] : 0; }}", risk);
            await Check("eager code " + shape, before + $"return {length} >= 0 ? a[0] : 0; }}", risk);
            await Check("dynamic " + shape, signature + $"{{ if ({invalid} || i < 0 || i >= {length}) return 0; return a[i]; }}");
            await Check("dynamic reversed " + shape, before + $"return 0 <= i && {length} > i ? a[i] : 0; }}");
            await Check("dynamic unsigned " + shape, before + $"return (uint)i < (uint){length} ? a[i] : 0; }}");
            await Check("checked unsigned " + shape, before + $"return checked((uint)i) < (uint){length} ? a[i] : 0; }}", risk);
            await Check("wrong lower bound " + shape, before + $"return i >= -1 && i < {length} ? a[i] : 0; }}", risk);
            await Check("wrong upper bound " + shape, before + $"return i >= 0 && i <= {length} ? a[i] : 0; }}", risk);
            await Check("wrong index " + shape, before + $"return i >= 0 && j < {length} ? a[i] : 0; }}", risk);
            await Check("wrong receiver " + shape, before + $"if ({invalid.Replace("a.", "b.").Replace("a is", "b is")}) return 0; return i >= 0 && i < b.{size} ? a[i] : 0; }}", risk);
            await Check("missing initialization " + shape, signature + $"=> i >= 0 && i < {length} ? a[i] : 0;", risk);
            await Check("off by one unsigned " + shape, before + $"return (uint)i <= (uint){length} ? a[i] : 0; }}", risk);
            await Check("alias index " + shape, before + $"var x = i; if (x < 0 || x >= {length}) return 0; return a[x]; }}");
            await Check("mutation index " + shape, before + $"var x = i; if (x < 0 || x >= {length}) return 0; x = -1; return a[x]; }}", risk);
            await Check("length local " + shape, before + $"var n = {length}; if (i < 0 || i >= n) return 0; return a[i]; }}");
            await Check("length mutation " + shape, before + $"var n = {length}; n = 999; if (i < 0 || i >= n) return 0; return a[i]; }}", risk);
            await Check("guarded set " + shape, before + $"return i >= 0 && i < {length} ? a.SetItem(i, j).{size} : 0; }}");
            await Check("unusable branch " + shape, before + $"if (i < 0 || i >= {length}) {{ if (j != 0) return 0; }} return a[i]; }}", risk);
            await Check("guarded exit " + shape, before + $"if (i < 0 || i >= {length}) throw new ArgumentOutOfRangeException(); return a[i]; }}", risk, "throw new ArgumentOutOfRangeException();");
        }

        const string divide = "[Pure] static int Divide(int n, int d) ";
        await Check("guard then local", divide + "{ if (d <= 0) return 0; var result = n / d; return result; }");
        await Check("guard later return", divide + "{ if (d <= 0) return 0; int x = n; return x / d; }");
        await Check("negative branch exits", divide + "{ if (d > 0) { } else return 0; return n / d; }");
        await Check("stable local divisor", divide + "{ var q = d + 1; if (q <= 0) return 0; return n / q; }");
        await Check("unstable local divisor", divide + "{ var q = d + 1; if (q <= 0) return 0; q = 0; return n / q; }", risk);
        await Check("early pattern", divide + "{ if (d is <= 0) return 0; return n / d; }");
        await Check("pattern alternatives", divide + "=> d is > 0 or < -1 ? n / d : 0;");
        await Check("pattern allows minus one", divide + "=> d is not 0 ? n / d : 0;", risk);
        await Check("unsigned division", "[Pure] static uint Divide(uint x, uint y) => y == 0 ? 0 : x / y;");
        await Check("unsigned long division", "[Pure] static ulong Divide(ulong x, ulong y) => y is > 0 ? x / y : 0;");
        await Check("unsigned zero", "[Pure] static uint Divide(uint x, uint y) => y < 2 ? x / y : 0;", risk);
        await Check("switch expression", divide + "=> d switch { > 0 => n / d, _ => 0 };");
        await Check("switch expression fallthrough", divide + "=> d switch { 0 or -1 => 0, _ => n / d };");
        await Check("switch guard", divide + "=> n switch { 0 when d > 0 => n / d, _ => 0 };");
        await Check("wrong switch subject", divide + "=> n switch { > 0 => n / d, _ => 0 };", risk);
        await Check("when not guaranteed", divide + "=> d switch { <= 0 when n > 0 => 0, _ => n / d };", risk);
        await Check("incomplete switch", divide + "=> d switch { > 0 => n / d };", risk);
        await Check("switch effect", divide + "=> d switch { > 0 => n / d, _ => Environment.TickCount };", effect);
        await Check("switch guard effect", divide + "=> d switch { > 0 when Environment.TickCount > 0 => n / d, _ => 0 };", effect);
        await Check("statement switch", divide + "{ switch (d) { case > 0: return n / d; default: return 0; } }");
        await Check("statement switch multiple labels", divide + "{ switch (d) { case > 0: case 0: return n / d; default: return 0; } }", risk);
        await Check("switch null", "[Pure] static int Count(string text) => text switch { null => 0, _ => text.Length };");
        await Check("switch no null exclusion", "[Pure] static int Count(string text) => text switch { \"a\" => 0, _ => text.Length };", risk);
        await Check("switch recursive property", "readonly record struct Box(int Length); [Pure] static int Count(Box text) => text switch { { Length: > 1 } => 1, _ => 0 };", unknown);

        const string map = "[Pure] static ImmutableArray<int> Map(ImmutableArray<int> a, int d) => a.IsDefault ? [] : a.";
        await Check("where to select", map + "Where(x => x > 0).Select(y => d / y).ToImmutableArray();");
        await Check("filter excludes separate values", map + "Where(x => x != 0 && x != -1).Select(y => d / y).ToImmutableArray();");
        await Check("filter allows minus one", map + "Where(x => x != 0).Select(y => d / y).ToImmutableArray();", risk);
        await Check("filtered constant division", map + "Where(x => x != 0).Select(y => 10 / y).ToImmutableArray();");
        await Check("different divisor", map + "Where(x => x > 0).Select(y => y / d).ToImmutableArray();", risk);
        await Check("changed projection", map + "Where(x => x > 0).Select(y => y - 1).Select(z => d / z).ToImmutableArray();", risk);
        await Check("unrelated filter", map + "Where(x => d > 0).Select(y => d / y).ToImmutableArray();", risk);
        await Check("predicate calls clock", map + "Where(x => x > 0 && Environment.TickCount > 0).Select(y => d / y).ToImmutableArray();", effect);
        await Check("where nonnull", "[Pure] static ImmutableArray<int> Map(ImmutableArray<string> a) => a.IsDefault ? [] : a.Where(x => x != null).Select(y => y.Length).ToImmutableArray();");
        const string price = "readonly record struct Line(int Quantity, int Amount); ";
        const string quantities = "[Pure] static ImmutableArray<int> UnitPrices(ImmutableArray<Line> a) => a.IsDefault ? [] : a.";
        await Check("where positive quantity", price + quantities +
            "Where(x => x.Quantity > 0).Select(y => y.Amount / y.Quantity).ToImmutableArray();");
        await Check("wrong projected member", price + quantities +
            "Where(x => x.Quantity > 0).Select(y => y.Quantity / y.Amount).ToImmutableArray();", risk);
        await Check("unknown computed quantity", "readonly record struct Line(int Amount) { public int Quantity => Amount; } " +
            quantities + "Where(x => x.Quantity > 0).Select(y => y.Amount / y.Quantity).ToImmutableArray();", risk);
        await Check("local member pattern", price +
            "[Pure] static int Price(Line x) => x.Quantity is > 0 ? x.Amount / x.Quantity : 0;");
        await Check("wrong instance", price +
            "[Pure] static int Price(Line x, Line y) => x.Quantity > 0 ? x.Amount / y.Quantity : 0;", risk);
        await Check("where allows null", "[Pure] static ImmutableArray<int> Map(ImmutableArray<string> a) => a.IsDefault ? [] : a.Where(x => x != \"\").Select(y => y.Length).ToImmutableArray();", risk);

        Console.WriteLine($"PASS Purity flow contracts ({passed} cases)");

        async Task Check(string name, string rule, string? expected = null, string? site = null)
        {
            var tree = CSharpSyntaxTree.ParseText($$"""
                using System;
                using System.Linq;
                using System.Collections.Immutable;
                using Immutive.Purity;
                static class Rules { {{rule}} }
                """, path: "Flow.cs");
            var input = baseline.AddSyntaxTrees(tree);
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
                input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length != 0 || generated.Length != 0)
                throw new Exception($"{name}: {string.Join(", ", errors.Concat(generated))}");
            var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (expected == null ? diagnostics.Length != 0 :
                diagnostics.Length != 1 || diagnostics[0].Id != expected ||
                diagnostics[0].Severity != (expected == risk ? DiagnosticSeverity.Info : DiagnosticSeverity.Warning) ||
                site != null && tree.GetText().ToString(diagnostics[0].Location.SourceSpan) != site)
                throw new Exception($"FAIL {name}: expected {expected} {site}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
