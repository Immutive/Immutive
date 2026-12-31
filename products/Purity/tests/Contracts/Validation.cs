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

        const string nullGuard = """
            static void Required(object value, string name)
            {
                if (value is null) throw new ArgumentNullException(name);
            }
            """;
        await Check("opaque null test", "[Pure] " + nullGuard, risk, "throw new ArgumentNullException(name);");
        await Check("opaque helper and text", nullGuard + """
            [Pure] static string Name(string text) { Required(text, nameof(text)); return text; }
            """, risk, "throw new ArgumentNullException(name);");
        await Check("no object dispatch", "[Pure] " + nullGuard.Replace("if (value is null)",
            "value.ToString(); if (value is null)"), unknown);
        await Check("no object equality", "[Pure] " + nullGuard.Replace("value is null", "value == null"), unknown);
        await Check("no object pattern variable", "[Pure] " + nullGuard.Replace("value is null", "value is string s"), unknown);
        await Check("null check reads state", "[Pure] " + nullGuard.Replace("value is null",
            "value is null && State.Rate < 1"), effect, "State.Rate");
        await Check("unsupported object result", "[Pure] static object Id(object value) => value;", unknown);
        await Check("not a value conversion", nullGuard + """
            [Pure] static void Check(int value) => Required(value, "n");
            """, unknown);
        await Check("intercepted text check", """
            [Pure] static void Check(string value) => ArgumentException.ThrowIfNullOrEmpty(value);
            """, unknown, "ArgumentException.ThrowIfNullOrEmpty(value)", intercept: true);
        foreach (var test in new[] { "ThrowIfNegative(n)", "ThrowIfLessThan(n, 1L)", "ThrowIfGreaterThanOrEqual(n, 2L)" })
        {
            var call = "ArgumentOutOfRangeException." + test;
            await Check(test, "[Pure] static void Check(long n) => " + call + ";", risk, call);
        }
        await Check("state in range bound", """
            [Pure] static void Check(int n) => ArgumentOutOfRangeException.ThrowIfLessThan(n, State.Rate);
            """, effect, "State.Rate");
        await Check("range with a user comparison", """
            [Pure] static void Check(Item item) => ArgumentOutOfRangeException.ThrowIfLessThan(item, item);
            """, unknown, extra: """
            readonly struct Item : IComparable<Item> { public int CompareTo(Item other) => State.Rate; }
            """);
        await Check("no result", "[Pure] static void Check(int n) { if (n == 0) return; }");
        await Check("range check", """
            [Pure] static void NotGreaterThan(int value, int maximum, string name)
            {
                if (value > maximum) throw new ArgumentOutOfRangeException(name, value, null);
            }
            """, risk, "throw new ArgumentOutOfRangeException(name, value, null);");
        await Check("forward to a validator", """
            static void NotNegative(int n, string name)
            {
                if (n < 0) throw new ArgumentOutOfRangeException(message: null, actualValue: n, paramName: name);
            }
            [Pure] static int Quantity(int n) { NotNegative(n, nameof(n)); return n; }
            """, risk, "throw new ArgumentOutOfRangeException(message: null, actualValue: n, paramName: name);");
        await Check("caller expression", """
            static void Validate(string value) { if (value is not null) ArgumentException.ThrowIfNullOrWhiteSpace(value); }
            """, risk, "ArgumentException.ThrowIfNullOrWhiteSpace(value)", byDefault: true);
        await Check("text guard", """
            [Pure] static void Validate(string value) => ArgumentException.ThrowIfNullOrEmpty(value);
            """, risk, "ArgumentException.ThrowIfNullOrEmpty(value)");
        await Check("custom guard", """
            [Pure] static void Validate(string value) => ArgumentException.ThrowIfNullOrEmpty(value);
            """, effect, "State.Rate", extra: """
            static class ArgumentException { public static void ThrowIfNullOrEmpty(string value) { State.Rate = 1; } }
            """);
        await Check("read while validating", """
            [Pure] static void Validate(string value) =>
                ArgumentException.ThrowIfNullOrEmpty(value, State.Rate == 0 ? "x" : "y");
            """, effect, "State.Rate");
        await Check("argument after guard", """
            [Pure] static int Read(string value)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(value);
                return State.Rate;
            }
            """, effect, "State.Rate");
        await Check("indirect void write", """
            static void Save(int n) { State.Rate = n; }
            [Pure] static int Price(int n) { Save(n); return n; }
            """, effect, "State.Rate");
        await Check("unknown is stronger than throw", """
            [Pure] static void Parse(string text) { ArgumentException.ThrowIfNullOrEmpty(text); HashCode.Combine(text); }
            """, unknown, "HashCode.Combine(text)");
        await Check("by reference", "[Pure] static void Change(ref int n) { n = 1; }", effect, "n");
        await Check("asynchronous", "[Pure] static async void Later() { }", unknown, "Later");
        await Check("custom exception argument", """
            [Pure] static void Bad(string name, int n) => throw new Custom(name, n, null);
            """, unknown, extra: "sealed class Custom(string name, object value, string text) : Exception(text);");
        await Check("no throwing conversion", """
            [Pure] static void Bad(string name) => throw new ArgumentOutOfRangeException(name, new Item(), null);
            """, unknown, extra: "readonly struct Item { }");
        await Check("exception initializer", """
            [Pure] static void Bad(string name) => throw new ArgumentException(name) { Source = name };
            """, unknown);
        await Check("range exception is returned", """
            [Pure] static ArgumentOutOfRangeException Make(string name, int n) =>
                new ArgumentOutOfRangeException(name, n, null);
            """, unknown);
        foreach (var arguments in new[] { "State.Rate == 0 ? name : null, n, null",
                    "name, State.Rate, null", "name, n, State.Rate == 0 ? name : null" })
            await Check("range argument " + arguments, """
                [Pure] static void Fail(string name, int n) => throw new ArgumentOutOfRangeException(
                """ + arguments + ");", effect, "State.Rate");
        await Check("type equality", """
            [Pure] static bool Numeric<T>() => typeof(T) == typeof(int) || typeof(T) == typeof(double);
            """);
        await Check("type inequality", "[Pure] static bool Different<T>() => typeof(string) != typeof(T);");
        await Check("type metadata remains unknown", "[Pure] static string Name<T>() => typeof(T).Name;", unknown);
        await Check("type lookup remains unknown", """
            [Pure] static bool Check<T>() => typeof(T) == Type.GetType("System.Int32");
            """, unknown);
        await Check("type test and state", """
            [Pure] static bool Check<T>() => typeof(T) == typeof(int) && State.Rate != 0;
            """, effect, "State.Rate");
        await Check("bad input", "[Pure] static int Get(int[] entries) => entries.Length;", unknown, "Get",
            reason: "parameter 'entries'");
        await Check("bad return", "[Pure] static int[] Get() => new int[0];", unknown, "Get", reason: "result");
        await Check("unsupported generic", """
            [Pure] static T Copy<T>(T value) where T : class => value;
            """, unknown, "Copy", reason: "generic method");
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
            string extra = "", bool byDefault = false, bool intercept = false, string? reason = null)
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
                reason != null && !diagnostics[0].GetMessage().Contains(reason, StringComparison.Ordinal) ||
                site != null && tree.GetText().ToString(diagnostics[0].Location.SourceSpan) != site)
                throw new Exception($"{name}: expected {expected} {site}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
