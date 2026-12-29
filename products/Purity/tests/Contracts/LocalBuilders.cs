using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class LocalBuilders
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var baseline = CSharpCompilation.Create("Builders", references: framework,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        const string effect = "PURE001", risk = "PURE002", unknown = "PURE003";
        int passed = 0;

        const string builder = "[Pure] static string Build(string value) { var b = new StringBuilder(); ";
        await Check("fresh local", builder + "b.Append('A').Append(value); return b.ToString(); }");
        await Check("local initializer", "[Pure] static string Build(string s) { var b = new StringBuilder(s); return b.Append('!').ToString(); }");
        await Check("fixed capacity", "[Pure] static string Build() { StringBuilder b = new(5); return b.ToString(); }");
        await Check("unknown capacity", "[Pure] static string Build(int n) { var b = new StringBuilder(n); return b.ToString(); }", risk);
        await Check("lazy builder", "[Pure] static string Build(string s) { StringBuilder b = null; b ??= new StringBuilder(); return b is null ? s : b.Append(s).ToString(); }", risk);
        await Check("slice", builder + "b.Append(value,1,2); return b.ToString(); }", risk);
        await Check("culture", builder + "b.Append(1.23); return b.ToString(); }", unknown);
        await Check("ambient", builder + "b.Append((char)Environment.TickCount); return b.ToString(); }", effect, "Environment.TickCount");
        await Check("builder parameter", "[Pure] static string Build(StringBuilder b) => b.Append('x').ToString();", unknown);
        await Check("builder result", "[Pure] static StringBuilder Build() { var b = new StringBuilder(); return b; }", unknown);
        await Check("builder alias", builder + "var x = b; return x.Append('x').ToString(); }", unknown);
        await Check("builder reassignment", builder + "b = new StringBuilder(); return b.ToString(); }", unknown);
        await Check("builder stored in field", "static StringBuilder buffer; " + builder + "buffer = b; return b.ToString(); }", effect);
        await Check("passing builder", "static string Read(StringBuilder b) => b.ToString(); " + builder + "return Read(b); }", unknown);
        await Check("unknown formatter", builder + "b.Append((object)value); return b.ToString(); }", unknown);
        await Check("nested callback", builder + "return ((Func<string>)(() => b.Append('!').ToString()))(); }", unknown);
        await Check("unknown initialization", "static StringBuilder Get() => new StringBuilder();" + builder + "StringBuilder x = Get(); return x.Append(value).ToString(); }", unknown);
        await Check("culture format", builder + "b.AppendFormat(value, 1.23); return b.ToString(); }", unknown);
        await Check("literal search", "[Pure] static int Find(string s, int i) => s.IndexOfAny(['{', '}'], i);", risk);
        await Check("indexed search", "[Pure] static int Find(string s, int i) => s.IndexOf('}', i);", risk);
        await Check("slice range", "[Pure] static string Clip(string s, int i) => s.Substring(i,1);", risk);
        await Check("culture dependent search", "[Pure] static int Find(string s, int i) => s.IndexOf(\"x\",i);", unknown);
        await Check("unknown key", """
            [Pure] static string Key(string s) => s switch { "a" => "X", var token => throw new ArgumentException($"Unknown {token}") };
            """, risk);
        await Check("message reads clock", """
            [Pure] static string Key() => throw new ArgumentException($"Unknown {Environment.TickCount}");
            """, effect);
        await Check("numeric formatting", """
            [Pure] static string Key(int n) => $"Unknown {n}";
            """, unknown);
        await Check("implicit builder alias", builder + "StringBuilder x = b.Append(value); return x.ToString(); }", unknown);
        await Check("slice hidden source", builder + "return b.Append(value, Environment.TickCount, 1).ToString(); }", effect);
        await Check("builder shadow", "sealed class StringBuilder { public StringBuilder Append(string s) => this; public override string ToString() => \"x\"; } " +
            builder + "return b.Append(value).ToString(); }", unknown);

        Console.WriteLine($"PASS Purity builder contracts ({passed} cases)");

        async Task Check(string name, string rule, string? expected = null, string? site = null)
        {
            var tree = CSharpSyntaxTree.ParseText($$"""
                using System;
                using System.Text;
                using Immutive.Purity;
                static class Rules { {{rule}} }
                """, path: "Builder.cs");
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
