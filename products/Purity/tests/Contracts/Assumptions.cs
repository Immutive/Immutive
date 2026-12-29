using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Assumptions
{
    // Compile actual metadata. The consumer cannot see the clock in the long overload.
    private const string Vendor = """
        public enum Mode : uint { Exact = 0, Fold = 4_000_000_000, Other = 2 }
        public enum Similar : uint { Exact = 0 }
        public enum Wide : ulong { Max = ulong.MaxValue }
        public enum Small : byte { Zero }
        public enum Code : int { Zero }
        public sealed class C
        {
            public static int Tax(int price, int rate = 2) => price * rate;
            public static long Tax(long price, long rate) => System.Environment.TickCount;
            public static int Zero() => 0;
            public static bool Match(string text, Mode mode) => text == "a";
            public static bool Flag(bool enabled = true) => enabled;
            public static bool Format(string key) => key == "ok";
            public static long Scale(long scale) => scale;
            public static int Ref(ref int x) => x;
            private static int slot;
            public static ref int Alias() => ref slot;
            public int Instance(int x) => x;
            public static int Generic<T>(int x) => x;
            public static int Object(object x) => 0;
            internal static int Hidden(int x) => x;
        }
        """;

    private const string Tax = "AssumePure(typeof(C), nameof(C.Tax), typeof(int), typeof(int))";
    private const string TaxRule = "[Pure] static int Cost(int p) => C.Tax(p, 2);";
    private const string Match = "AssumePureWhen(typeof(C), nameof(C.Match), typeof(string), typeof(Mode)";
    private const string Exact = Match + ", WhenParameter = \"mode\", Is = Mode.Exact)";
    private const string Fold = Match + ", WhenParameter = \"mode\", Is = Mode.Fold)";
    private const string MatchRule = "[Pure] static bool Check(string text, Mode mode, Mode other) => ";
    private const string Call = "C.Match(text, mode)";

    private readonly record struct Finding(string Id, string Site, string? Declaration = null, string? Message = null);
    private static Finding Used(string call, string attribute) => new("PURE005", call, attribute);
    private static Finding Invalid(string attribute) => new("PURE004", attribute);
    private static Finding Unknown(string call) => new("PURE003", call);

    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers,
        Func<CSharpCompilation, CSharpParseOptions, CSharpCompilation> intercept)
    {
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
        var library = Compile("Vendor", Vendor);
        var twin = Compile("Twin", Vendor).WithAliases(["Twin"]);
        var passed = 0;

        // Reuse the analyzer and DLL, including after a declaration is removed.
        await Check("no trust", [], TaxRule, [Unknown("C.Tax(p, 2)")]);
        await Check("explicit trust", [Tax], TaxRule, [Used("C.Tax(p, 2)", Tax)]);
        await Check("helper in another document", [Tax], "[Pure] static int Cost(int p) => Helper.Tax(p);",
            [Used("Cost", Tax)], traceFile: "Helper.cs", helper: "static class Helper { public static int Tax(int p) => C.Tax(p, 2); }");
        await Check("helper in same document", [Tax], """
            [Pure] static int Cost(int p) => Helper(p);
            static int Helper(int p) => C.Tax(p, 2);
            """, [Used("Cost", Tax)], traceFile: "Rules.cs");
        await Check("removed trust", [], TaxRule, [Unknown("C.Tax(p, 2)")]);
        await Check("unmarked", [Tax], TaxRule.Replace("[Pure]", ""), []);
        await Check("other assembly", [Tax], TaxRule.Replace("C.Tax", "Twin::C.Tax"), [Unknown("Twin::C.Tax(p, 2)")]);
        await Check("other overload", [Tax], "[Pure] static long Calc(int p) => C.Tax(p, 2) + C.Tax(p, 2L);",
            [Used("C.Tax(p, 2)", Tax), Unknown("C.Tax(p, 2L)")]);
        await Check("two sites", [Tax], "[Pure] static int Calc(int p) => C.Tax(p, 2) + C.Tax(p, 3);",
            [Used("C.Tax(p, 2)", Tax), Used("C.Tax(p, 3)", Tax)]);
        const string zero = "AssumePure(typeof(C), nameof(C.Zero))";
        await Check("zero arguments", [zero], "[Pure] static int Value() => C.Zero();", [Used("C.Zero()", zero)]);
        await Check("intercepted", [Tax], TaxRule, [Unknown("C.Tax(p, 2)")], intercepted: true);

        const string mutable = "[Pure] static int Value() => C.Tax(State.Rate, 2);";
        await Check("mutable input", [Tax], mutable, [Used("C.Tax(State.Rate, 2)", Tax), new("PURE001", "State.Rate")]);
        await Check("earlier effect", [Tax], "[Pure] static int Value() => State.Rate + C.Tax(1, 2);",
            [new("PURE001", "State.Rate"), Used("C.Tax(1, 2)", Tax)]);
        await Check("throwing input", [Tax], "[Pure] static int Cost(int p, int q) => C.Tax(p / q, 2);",
            [Used("C.Tax(p / q, 2)", Tax), new("PURE002", "p / q")]);
        await Check("narrow enum before trusted call", [Tax], "[Pure] static int Cost(Wide x) => C.Tax(checked((int)x), 2);",
            [Used("C.Tax(checked((int)x), 2)", Tax), new("PURE002", "(int)x")]);
        await Check("checked byte enum", [], "[Pure] static Small Convert(int x) => checked((Small)x);",
            [new("PURE002", "(Small)x")]);
        await Check("checked int enum", [], "[Pure] static Code Convert(int x) => checked((Code)x);", []);
        await Check("project checked", [], "[Pure] static Small Convert(int x) => (Small)x;",
            [new("PURE002", "(Small)x")], overflow: true);
        await Check("unchecked in checked project", [], """
            [Pure] static int Convert(Wide x) { checked { return unchecked((int)x); } }
            """, [], overflow: true);
        await Check("checked in unchecked block", [], """
            [Pure] static int Convert(Wide x) { unchecked { checked { return (int)x; } } }
            """, [new("PURE002", "(int)x")]);
        await Check("suppress only trace", [Tax], "#pragma warning disable PURE005\n" + mutable,
            [new("PURE001", "State.Rate")]);

        await Check("literal", [Exact], MatchRule + "C.Match(text, Mode.Exact);", [Used("C.Match(text, Mode.Exact)", Exact)]);
        await Check("second literal", [Exact, Fold], MatchRule + "C.Match(text, Mode.Fold);",
            [Used("C.Match(text, Mode.Fold)", Fold)]);
        await Check("different value", [Exact, Fold], MatchRule + "C.Match(text, Mode.Other);",
            [Unknown("C.Match(text, Mode.Other)")]);
        await Check("named arguments", [Exact], MatchRule + "Mode.Exact == mode && C.Match(mode: mode, text: text);",
            [Used("C.Match(mode: mode, text: text)", Exact)]);
        await Check("two alternatives", [Exact, Fold], MatchRule + "(mode == Mode.Fold || mode == Mode.Exact) && " + Call + ";",
            [Used(Call, Exact)]);
        await Check("alternative patterns", [Exact, Fold], MatchRule + "mode is Mode.Exact or Mode.Fold && " + Call + ";",
            [Used(Call, Exact)]);
        await Check("negated alternatives", [Exact, Fold], """
            [Pure] static bool Check(string text, Mode mode)
            {
                if (mode is not (Mode.Exact or Mode.Fold)) return false;
                return C.Match(text, mode);
            }
            """, [Used(Call, Exact)]);
        await Check("one untrusted pattern", [Exact, Fold], MatchRule + "mode is Mode.Exact or Mode.Other && " + Call + ";",
            [Unknown(Call)]);
        await Check("overwritten mode", [Exact], """
            [Pure] static bool Check(string text, Mode mode)
            {
                if (mode == Mode.Exact) { mode = Mode.Other; return C.Match(text, mode); }
                return false;
            }
            """, [Unknown("mode = Mode.Other")]);
        await Check("mode changed through ref", [Exact], """
            [Pure] static bool Check(string text, Mode mode)
            {
                if (mode == Mode.Exact)
                {
                    ref Mode alias = ref mode;
                    alias = Mode.Other;
                    return C.Match(text, mode);
                }
                return false;
            }
            """, [Unknown("alias = ref mode")]);
        await Check("unrelated local assignment", [Exact], """
            [Pure] static bool Check(string text, Mode mode)
            {
                string input = "";
                if (mode == Mode.Exact) { input = text; return C.Match(input, mode); }
                return false;
            }
            """, [Used("C.Match(input, mode)", Exact)]);
        await Check("early return", [Exact], """
            [Pure] static bool Check(string text, Mode mode) { if (mode != Mode.Exact) return false; return C.Match(text, mode); }
            """, [Used(Call, Exact)]);
        await Check("same method different paths", [Exact],
            MatchRule + "(mode == Mode.Exact && C.Match(text, mode)) || C.Match(\"x\", mode);",
            [Used(Call, Exact), Unknown("C.Match(\"x\", mode)")]);
        foreach (var prefix in new[] { "", "other == Mode.Exact && ", "mode != Mode.Other && ", "mode == Mode.Exact & ",
                                       "(mode == Mode.Exact || mode == Mode.Fold) && " })
            await Check(prefix + Call, [Exact], MatchRule + prefix + Call + ";", [Unknown(Call)]);

        const string rate = "AssumePureWhen(typeof(C), nameof(C.Tax), typeof(int), typeof(int), WhenParameter = \"rate\", Is = 2)";
        await Check("integer condition", [rate], TaxRule, [Used("C.Tax(p, 2)", rate)]);
        await Check("integer default", [rate], "[Pure] static int Cost(int p) => C.Tax(p);", [Used("C.Tax(p)", rate)]);
        await Check("enum default", [Fold], MatchRule + "C.Match(text);", [Used("C.Match(text)", Fold)],
            replacement: Compile("Vendor", Vendor.Replace("Mode mode)", "Mode mode = Mode.Fold)")));
        await Check("local alias", [rate], """
            [Pure] static int Cost(int p, int r) { int copy = r; return r == 2 ? C.Tax(p, copy) : 0; }
            """, [Unknown("C.Tax(p, copy)")]);
        await Check("converted parameter", [rate], """
            [Pure] static int Cost(int p, long r) => r == 2 ? C.Tax(p, (int)r) : 0;
            """, [Unknown("C.Tax(p, (int)r)")]);
        // Same assembly identity and overload, changed metadata. The old parameter name no longer binds.
        await Check("renamed parameter", [rate], TaxRule, [new("PURE004", rate, Message: "Tax"), Unknown("C.Tax(p, 2)")],
            replacement: Compile("Vendor", Vendor.Replace("rate", "factor")));
        const string scale = "AssumePureWhen(typeof(C), nameof(C.Scale), typeof(long), WhenParameter = \"scale\", Is = 5000000000L)";
        await Check("long condition", [scale], "[Pure] static long Scale(long x) => x == 5000000000L ? C.Scale(x) : 0;",
            [Used("C.Scale(x)", scale)]);
        const string enabled = "AssumePureWhen(typeof(C), nameof(C.Flag), typeof(bool), WhenParameter = \"enabled\", Is = true)";
        const string flagRule = "[Pure] static bool IsEnabled() => C.Flag();";
        await Check("boolean default", [enabled], flagRule, [Used("C.Flag()", enabled)]);
        await Check("changed metadata default", [enabled], flagRule, [Unknown("C.Flag()")],
            replacement: Compile("Vendor", Vendor.Replace("enabled = true", "enabled = false")));
        await Check("boolean", [enabled], "[Pure] static bool Has(bool flag) => flag && C.Flag(flag);", [Used("C.Flag(flag)", enabled)]);
        await Check("negated boolean", [enabled], "[Pure] static bool Has(bool flag) => !flag || C.Flag(flag);",
            [Used("C.Flag(flag)", enabled)]);
        const string key = "AssumePureWhen(typeof(C), nameof(C.Format), typeof(string), WhenParameter = \"key\", Is = \"ok\")";
        await Check("string pattern", [key], "[Pure] static bool Text(string s) => s is \"ok\" && C.Format(s);",
            [Used("C.Format(s)", key)]);
        await Check("string case", [key], "[Pure] static bool Text() => C.Format(\"OK\");", [Unknown("C.Format(\"OK\")")]);

        foreach (var bad in new[]
        {
            "AssumePure(typeof(C), nameof(C.Tax))",
            "AssumePure(typeof(C), \"Missing\", typeof(int))",
            "AssumePure(typeof(C), nameof(C.Tax), typeof(int), typeof(long))",
            "AssumePure(typeof(C), nameof(C.Ref), typeof(int))",
            "AssumePure(typeof(C), nameof(C.Alias))",
            "AssumePure(typeof(C), nameof(C.Instance), typeof(int))",
            "AssumePure(typeof(C), nameof(C.Generic), typeof(int))",
            "AssumePure(typeof(C), nameof(C.Object), typeof(object))",
            "AssumePure(typeof(C), \"Hidden\", typeof(int))",
            "AssumePure(typeof(Math), nameof(Math.Abs), typeof(int))",
            Match + ")", Match + ", WhenParameter = \"mode\")", Match + ", Is = Mode.Exact)",
            Exact.Replace("Mode.Exact", "Similar.Exact"), Exact.Replace("Mode.Exact", "0"),
            rate.Replace("Is = 2", "Is = 2L"), key.Replace("Is = \"ok\"", "Is = null")
        })
            await Check("unused " + bad, [bad], "", [Invalid(bad)]);

        const string local = "AssumePure(typeof(Rules), nameof(Rules.Local), typeof(int))";
        await Check("current assembly", [local], """
            [Pure] static int Read() => Local(1);
            public static int Local(int x) => State.Rate;
            """, [Invalid(local), new("PURE001", "State.Rate")]);
        foreach (var conflict in new[] { Tax, rate, rate.Replace("\"rate\"", "\"price\"") })
            await Check("conflict " + conflict, [rate, conflict], TaxRule,
                [Invalid(rate), Invalid(conflict), Unknown("C.Tax(p, 2)")]);
        Console.WriteLine($"PASS Purity assumption contracts ({passed} cases)");

        PortableExecutableReference Compile(string name, string source)
        {
            using var image = new MemoryStream();
            var result = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], framework, options).Emit(image);
            if (!result.Success) throw new Exception(string.Join(", ", result.Diagnostics));
            return MetadataReference.CreateFromImage(image.ToArray());
        }

        async Task Check(string name, string[] attributes, string rules, Finding[] expected,
            bool intercepted = false, PortableExecutableReference? replacement = null, bool overflow = false,
            string? helper = null, string? traceFile = null)
        {
            var parse = CSharpParseOptions.Default;
            if (intercepted) parse = parse.WithFeatures([new("InterceptorsNamespaces", "Replaced")]);
            var source = $$"""
                extern alias Twin;
                using Immutive.Purity;
                class Rules
                {
                    {{rules}}
                }
                static class State { public static int Rate; }
                """;
            var declarations = "using System; using Immutive.Purity;\n" +
                string.Join("\n", attributes.Select(a => $"[assembly: {a}]"));
            var input = CSharpCompilation.Create("Consumer",
                [CSharpSyntaxTree.ParseText(source, parse, "Rules.cs"),
                 CSharpSyntaxTree.ParseText(declarations, parse, "Trust.cs")],
                [.. framework, replacement ?? library, twin], options.WithOverflowChecks(overflow));
            if (helper != null) input = input.AddSyntaxTrees(CSharpSyntaxTree.ParseText(helper, parse, "Helper.cs"));
            if (intercepted) input = intercept(input, parse);
            var driver = CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator()], parseOptions: parse)
                .RunGeneratorsAndUpdateCompilation(input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length != 0 || generated.Length != 0 || driver.GetRunResult().Results.Any(r => r.Exception != null))
                throw new Exception($"{name}: compiler or generator failure: {string.Join(", ", errors.Concat(generated))}");

            var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (traceFile != null)
            {
                var document = output.GetSemanticModel(output.SyntaxTrees.First(t => t.FilePath == "Rules.cs"));
                var live = await output.WithAnalyzers(analyzers).GetAnalyzerSemanticDiagnosticsAsync(
                    document, null, CancellationToken.None);
                if (live.Length != 1 || live[0].Id != "PURE005" ||
                    !At(live[0].Location, "Rules.cs", "Cost") ||
                    !live[0].AdditionalLocations.Any(l => At(l, traceFile, "C.Tax(p, 2)")))
                    throw new Exception($"Missing helper trace in document analysis: {string.Join(", ", live)}");
            }
            var remaining = diagnostics.ToList();
            foreach (var finding in expected)
            {
                var severity = finding.Id is "PURE002" or "PURE005" ? DiagnosticSeverity.Info : DiagnosticSeverity.Warning;
                var index = remaining.FindIndex(d => d.Id == finding.Id && d.Severity == severity &&
                    At(d.Location, finding.Id == "PURE004" ? "Trust.cs" : "Rules.cs", finding.Site) &&
                    (finding.Message == null || d.GetMessage().Contains(finding.Message, StringComparison.Ordinal)) &&
                    (finding.Declaration == null || d.AdditionalLocations.Any(l => At(l, "Trust.cs", finding.Declaration))));
                if (index < 0) throw new Exception($"{name}: missing {finding}, got [{string.Join(", ", diagnostics)}]");
                remaining.RemoveAt(index);
            }
            if (remaining.Count != 0 || diagnostics.DistinctBy(d => (d.Id, d.Location)).Count() != diagnostics.Length)
                throw new Exception($"{name}: extra or duplicate diagnostics [{string.Join(", ", diagnostics)}]");
            passed++;
        }

        static bool At(Location location, string path, string site) => location.SourceTree?.FilePath == path &&
            location.SourceTree.GetText().ToString(location.SourceSpan) == site;
    }
}
