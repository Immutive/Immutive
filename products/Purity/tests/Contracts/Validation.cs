using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Validation
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers,
        Func<CSharpCompilation, CSharpParseOptions, CSharpCompilation> replace)
    {
        const string unknown = "PURE003", effect = "PURE001", risk = "PURE002";
        var baseline = CSharpCompilation.Create("Validation", references: framework,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        int passed = 0;

        await Check("enum membership", "[Pure] static bool Known(Kind kind) => Enum.IsDefined(kind);");
        await Check("enum membership with rejection", """
            [Pure] static Kind Known(Kind kind) =>
                Enum.IsDefined(kind) ? kind : throw new ArgumentOutOfRangeException(nameof(kind));
            """, risk, "throw new ArgumentOutOfRangeException(nameof(kind))");
        await Check("enum hidden input", "[Pure] static bool Known() => Enum.IsDefined((Kind)State.Rate);",
            effect, "State.Rate");
        await Check("enum interception", "[Pure] static bool Known(Kind kind) => Enum.IsDefined(kind);",
            unknown, "Enum.IsDefined(kind)", intercept: true);
        await Check("enum lookalike", "[Pure] static bool Known(Kind kind) => Enum.IsDefined(kind);",
            effect, "State.Rate", extra: "static class Enum { public static bool IsDefined<T>(T kind) => State.Rate > 0; }");
        await Check("char predicates", """
            [Pure] static bool Validate(char c) => !char.IsControl(c) && !char.IsSurrogate(c);
            """);
        await Check("pair hidden offset", "[Pure] static bool Pair(string s) => char.IsSurrogatePair(s, State.Rate);",
            effect, "State.Rate");
        await Check("possible invalid pair", "[Pure] static bool Pair(string s, int i) => char.IsSurrogatePair(s, i);",
            risk, "char.IsSurrogatePair(s, i)");
        await Check("first from literal", """[Pure] static char First() => "abc"[0];""");
        await Check("last from literal", """[Pure] static char Last() => "abc"[^1];""");
        await Check("first from empty", """[Pure] static char First() => ""[0];""", risk);
        await Check("past end", """[Pure] static char Last() => "abc"[^0];""", risk);
        await Check("first and last", """
            [Pure] static bool Match(string s) => !string.IsNullOrEmpty(s) && s[0] == s[^1];
            """);
        await Check("length guard", """
            [Pure] static bool Match(string s)
            {
                if (s is not { Length: >= 1 and <= 40 }) return false;
                return s[0] == s[^1] && s.Length < 20;
            }
            """);
        await Check("another text", """
            [Pure] static bool Match(string a, string b) => a is { Length: > 0 } && a[0] == b[^1];
            """, risk, "b[^1]");
        await Check("nonempty does not guarantee a second character", """
            [Pure] static bool Match(string s) => !string.IsNullOrWhiteSpace(s) && s[0] == s[^2];
            """, risk, "s[^2]");
        await Check("empty permitted by pattern", """
            [Pure] static bool Match(string s) => s is { Length: > 0 or 0 } && s[0] == s[^1];
            """, risk);
        await Check("wrong polarity", """
            [Pure] static bool Match(string s) => string.IsNullOrEmpty(s) && s[0] == s[^1];
            """, risk);
        await Check("shadowed index type", """[Pure] static char Last() => "abc"[^1];""", unknown, extra: """
            namespace System
            {
                public readonly struct Index
                {
                    public Index(int value, bool fromEnd) { State.Rate++; }
                    public int GetOffset(int length) => length - 1;
                }
            }
            """);
        await Check("string offset effect", "[Pure] static char Last(string s) => s[^State.Rate];",
            effect, "State.Rate");
        await Check("unsupported range", "[Pure] static string Drop(string s) => s[1..];", unknown);
        await Check("string length pattern", "[Pure] static bool Valid(string s) => s is { Length: >= 1 and <= 4 };");
        await Check("do not admit other recursive patterns", """
            [Pure] static bool Valid(Thing value) => value is { Length: > 0 };
            """, unknown, extra: "readonly record struct Thing(int Length);");
        const string scan = """
            [Pure] static bool Check(string text)
            {
                if (text is not { Length: >= 1 and <= 40 } || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))
                    return false;
                for (int i = 0; i < text.Length; i++)
                {
                    if (char.IsControl(text[i])) return false;
                    if (!char.IsSurrogate(text[i])) continue;
                    if (!char.IsSurrogatePair(text, i)) return false;
                    i++;
                }
                return true;
            }
            """;
        await Check("model validator", scan, risk);
        await Check("validator branch effect", scan.Replace("i++;", "i++; State.Rate = i;"), effect, "State.Rate");
        await Check("guard effect", scan.Replace("i < text.Length", "i < State.Rate"), effect, "State.Rate");
        await Check("hidden state inside increment", scan.Replace("i++)", "State.Rate++)"), effect, "State.Rate");
        await Check("unsupported stride", scan.Replace("i++)", "i += 2)"), unknown);
        await Check("no unrelated while loops", """
            [Pure] static int Bad(int n) { int i = 0; while (i < n) i++; return i; }
            """, unknown);
        await Check("user conversion in indexer", """
            [Pure] static char At(string s, Position p) => s[p];
            """, unknown, extra: """
            readonly record struct Position(int N)
            {
                public static implicit operator int(Position p) => State.Rate;
            }
            """);
        await Check("char ToString", "[Pure] static string Print(char c) => c.ToString();");
        await Check("early null guard", """
            [Pure] static string Check(string text) { ArgumentNullException.ThrowIfNull(text); return text; }
            """, risk, "ArgumentNullException.ThrowIfNull(text)");
        await Check("guard optional argument effect", """
            [Pure] static string Check(string text)
            {
                ArgumentNullException.ThrowIfNull(text, State.Rate == 0 ? "x" : "y");
                return text;
            }
            """, effect);
        await Check("local end", """
            [Pure] static bool Label(string text)
            {
                int length = text.Length;
                for (int i = 0; i < length; i++) if (char.IsControl(text[i])) return false;
                return true;
            }
            """, risk);
        await Check("checked increment", """
            [Pure] static int Count(int next) { int i = next; return checked(++i); }
            """, risk, "++i");
        await Check("trim prefix", """
            [Pure] static int Prefix(string text)
            {
                int i = 0;
                while (i < text.Length && text[i] == ' ') i++;
                return i;
            }
            """, risk);
        await Check("trim prefix effect", """
            [Pure] static int Prefix(string text)
            {
                int i = 0;
                while (i < text.Length && text[i] == ' ') State.Rate++;
                return i;
            }
            """, effect);
        Console.WriteLine($"PASS Purity validator contracts ({passed} cases)");

        async Task Check(string name, string source, string? expected = null, string? site = null,
            string extra = "", bool byDefault = false, bool intercept = false)
        {
            var options = new CSharpParseOptions();
            if (intercept) options = options.WithFeatures([new("InterceptorsNamespaces", "Replaced")]);
            var tree = CSharpSyntaxTree.ParseText($$"""
                using System;
                using Immutive.Purity;
                {{(byDefault ? "[assembly: PureByDefault]" : "")}}
                enum Kind { A, B }
                static class State { public static int Rate; }
                static class Rules { {{source}} }
                {{extra}}
                """, options, "Validator.cs");
            var input = baseline.AddSyntaxTrees(tree);
            if (intercept) input = replace(input, options);
            CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator()], parseOptions: options)
                .RunGeneratorsAndUpdateCompilation(input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length > 0 || generated.Length > 0)
                throw new Exception($"{name}: {string.Join(", ", errors.Concat(generated))}");
            var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            var severity = expected == risk ? DiagnosticSeverity.Info :
                byDefault ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
            if (expected == null ? diagnostics.Length != 0 :
                diagnostics.Length != 1 || diagnostics[0].Id != expected || diagnostics[0].Severity != severity ||
                site != null && tree.GetText().ToString(diagnostics[0].Location.SourceSpan) != site)
                throw new Exception($"{name}: expected {expected} {site}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
