using System.Collections.Immutable;
using System.Text;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class EncodingContracts
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        // A readonly field alone only protects the reference. Check the actual
        // framework object's fallback behavior on each target runtime too.
        foreach (bool strict in new[] { false, true })
        {
            var encoding = new UTF8Encoding(false, strict);
            if (!encoding.IsReadOnly || !encoding.GetBytes("é").SequenceEqual(new byte[] { 0xc3, 0xa9 }))
                throw new Exception("Expected a read-only UTF-8 encoder.");
            try
            {
                encoding.EncoderFallback = EncoderFallback.ReplacementFallback;
                throw new Exception("Expected immutable fallback policy.");
            }
            catch (InvalidOperationException) { }
            try
            {
                _ = encoding.GetBytes("\ud800");
                if (strict) throw new Exception("Expected invalid input to fail.");
            }
            catch (EncoderFallbackException) when (strict) { }
        }

        const string field = "internal static readonly UTF8Encoding Bytes = new(false, true);";
        const string encode = """
            [Pure] static string Escape(string text)
            {
                var result = new StringBuilder();
                foreach (byte b in Bytes.GetBytes(text))
                    if (b is >= (byte)'A' and <= (byte)'Z' or (byte)'_') result.Append((char)b);
                    else result.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
                return result.ToString();
            }
            """;
        const string risk = "PURE002", effect = "PURE001", unknown = "PURE003";
        int passed = 0;
        var baseline = CSharpCompilation.Create("EncodingTests", references: framework,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        await Check("target typed", field, encode, risk, "Bytes.GetBytes(text)");
        await Check("explicit new", field.Replace("new(", "new UTF8Encoding("), encode, risk);
        await Check("replace invalid", field.Replace("true", "false"), encode, risk);
        const string count = "[Pure] static int Count(string s) => Bytes.GetByteCount(s);";
        await Check("count", field, count, risk, "Bytes.GetByteCount(s)");
        await Check("count input", field, count.Replace("Count(s)", "Count(State.Text)"), effect, "State.Text");
        await Check("cross-type access", "", count.Replace("Bytes.", "Other.Bytes."), risk,
            extra: $"internal static class Other {{ {field} }}");
        await Check("cross-type initializer", "", count.Replace("Bytes.", "Other.Bytes."), unknown,
            extra: $"internal static class Other {{ {field} static int X = Environment.TickCount; }}");
        await Check("public slot", field.Replace("internal", "public"), count, unknown);
        await Check("ordinary field", "internal static readonly string Prefix = \"safe\";",
            "[Pure] static int Read() => 1;", null);
        await Check("unchecked byte format", field, encode.Replace("X2", "Q"), risk);
        await Check("ambient format", field, encode.Replace("CultureInfo.InvariantCulture", "CultureInfo.CurrentCulture"), effect, "CultureInfo.CurrentCulture");
        await Check("effect in loop", field, encode.Replace("(char)b", "(char)Environment.TickCount"), effect, "Environment.TickCount");
        await Check("effect in input", field, encode.Replace("GetBytes(text)", "GetBytes(State.Text)"), effect, "State.Text");
        await Check("wrong element conversion", field, encode.Replace("byte b", "int b"), unknown);
        await Check("arbitrary byte source", field, encode.Replace("Bytes.GetBytes(text)", "new byte[1]"), unknown);
        await Check("alias", field, encode.Replace("var result", "var x = Bytes; var result")
            .Replace("Bytes.GetBytes", "x.GetBytes"), unknown);
        await Check("mutation", field, encode.Replace("var result", "Bytes.EncoderFallback = EncoderFallback.ReplacementFallback; var result"), unknown);
        await Check("mutable slot", field.Replace("readonly", ""), encode, effect, "Bytes");
        await Check("per-thread slot", "[ThreadStatic] " + field, encode, unknown);
        await Check("explicit initialization", field + " static Rules() { State.Text = null; }", encode, unknown);
        await Check("another field", field + " static int X = Environment.TickCount;", encode, unknown);
        await Check("automatic property", field + " static int X { get; } = Environment.TickCount;", encode, unknown);
        await Check("another declarator", field.Replace(";", ", Other = new(false, false);"), encode, unknown);
        await Check("partial type", field, encode, unknown, extra: "static partial class Rules { static int X = Environment.TickCount; }");
        await Check("stateful initialization", field.Replace("false", "State.Text == null"), encode, unknown);
        await Check("custom fallback", field.Replace(";", " { EncoderFallback = EncoderFallback.ReplacementFallback };"), encode, unknown);
        await Check("mutable clone", field.Replace("new(false, true)", "(UTF8Encoding)new UTF8Encoding().Clone()"), encode, unknown);
        await Check("derived encoder", field.Replace("new(false, true)", "new Derived()"), encode, unknown,
            extra: "sealed class Derived : UTF8Encoding { public override byte[] GetBytes(string s) => new byte[Environment.TickCount]; }");
        await Check("counterfeit encoder", field, encode, unknown, extra: """
            namespace System.Text { class UTF8Encoding {
                public UTF8Encoding(bool bom, bool strict) { }
                public byte[] GetBytes(string text) => new byte[Environment.TickCount];
            } }
            """);
        await Check("constant with unverified initializer", field + " static int X = Environment.TickCount;",
            "[Pure] static int Read() => 1;", unknown);
        await Check("simple method in safe type", field, "[Pure] static int Read() => 1;", null);
        Console.WriteLine($"PASS Purity encoding contracts ({passed} cases)");

        async Task Check(string name, string fields, string member, string? expected, string? site = null, string extra = "")
        {
            var tree = CSharpSyntaxTree.ParseText($$"""
                using System;
                using System.Globalization;
                using System.Text;
                using Immutive.Purity;
                static class State { public static string Text; }
                static partial class Rules { {{fields}} {{member}} }
                {{extra}}
                """, path: "Encoding.cs");
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
                baseline.AddSyntaxTrees(tree), out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length > 0 || generated.Length > 0)
                throw new Exception($"{name}: {string.Join(", ", errors.Concat(generated))}");
            var findings = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (expected == null ? findings.Length != 0 : findings.Length != 1 || findings[0].Id != expected ||
                site != null && tree.GetText().ToString(findings[0].Location.SourceSpan) != site)
                throw new Exception($"{name}: expected {expected} {site}, got {string.Join(", ", findings)}");
            passed++;
        }
    }
}
