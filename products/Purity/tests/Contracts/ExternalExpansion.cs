using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;

internal static class ExternalExpansion
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const string select = "public static T Select<T>(bool flag, T yes, T no) => flag ? yes : no;";
        const string call = "Rule.Select(true, 7, 9)";
        const string clock = "System.Environment.TickCount";
        const string effect = "PURE001", risk = "PURE002", unknown = "PURE003";
        int passed = 0;
        var producer = Rule(select);
        await Check(producer);
        await Check(producer, "Rule.Select(false, \"ok\", \"no\")", type: "string");
        await Check(producer, "Rule.Select<int>(true, 1, 2)");
        await Check(producer, "Rule.Select(no: 2, yes: 1, flag: true)");
        await Check(producer, call + " + " + call);
        await Check(producer, $"Rule.Select(false, {clock}, 1)", effect, clock);
        await Check(Rule(select.Replace("flag ?", clock + " == 0 ?")), expected: effect);
        await Check(Rule(select + "static Rule() { _ = " + clock + "; }"), expected: unknown);
        await Check(Rule(select.Replace("=> flag ? yes : no;", "=> Select(flag, no, yes);")), expected: unknown);
        await Check(Rule("public static int Ratio<T>(int n) => 100 / n;"), "Rule.Ratio<bool>(1)", risk);
        await Check(Rule("public static int Count<T>() => 1;"), "Rule.Count<object>()", unknown);
        await Check(Rule("public static T Id<T>(T n) where T: class => n;"), "Rule.Id(\"x\")", unknown, type: "string");
        await Check(Rule("public static int Id<T>(ref int n) => n;"), "Rule.Id<int>(ref n)", unknown);
        await Check(Rule(select, markers: true), expected: unknown);
        await Check(Rule("[Immutive.Purity.Pure] " + select, markers: true));
        await Check(Rule("[Immutive.Purity.Impure] " + select, markers: true), expected: effect);
        await Check(Rule(select, markers: true, defaults: true));
        await Check(Rule("public static T Id<T>(T n) => n;"), "Rule.Id(n)");
        await Check(Rule("public static int Id<T>(T n) => Rate.Read();",
            dependency: Rates("2")), "Rule.Id(n)", unknown);
        var safe = Rates("2");
        var unsafeRate = Rates(clock);
        const string rateCall = "public static int Id<T>(T n) => Rate.Read();";
        var dependent = Rule(rateCall, dependency: safe);
        await Check(dependent, "Rule.Id(n)", dependency: safe);
        await Check(dependent, "Rule.Id(n)", unknown, dependency: unsafeRate);
        await Check(Rule(rateCall, dependency: unsafeRate), "Rule.Id(n)", effect, dependency: unsafeRate);
        await Check(dependent, "Rule.Id(n)", dependency: safe);
        await Check(producer, binary: false, expected: unknown);
        await Check(producer, binary: true, expected: unknown);
        await Check(producer);
        Console.WriteLine($"PASS Purity generic project references ({passed} cases)");

        CSharpCompilation Rule(string members, bool markers = false, bool defaults = false,
            CSharpCompilation? dependency = null) =>
            Build("Producer", (defaults ? "[assembly: Immutive.Purity.PureByDefault] " : "") +
                  "public static class Rule { " + members + " }", markers,
                  dependency == null ? [] : [dependency.ToMetadataReference()]);

        CSharpCompilation Rates(string body) =>
            Build("Rates", $"public static class Rate {{ public static int Read() => {body}; }}", false, []);

        CSharpCompilation Build(string name, string source, bool markers, MetadataReference[] dependencies)
        {
            var input = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source, path: name + ".cs")],
                framework.Concat(dependencies), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            Compilation output = input;
            if (markers)
                CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(input, out output, out _);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length != 0) throw new Exception($"{name}: {string.Join(", ", errors.AsEnumerable())}");
            return (CSharpCompilation)output;
        }

        async Task Check(CSharpCompilation library, string expression = call, string? expected = null,
            string? site = null, string type = "int", CSharpCompilation? dependency = null, bool? binary = null)
        {
            MetadataReference reference = library.ToMetadataReference();
            if (binary is bool metadataOnly)
            {
                using var stream = new MemoryStream();
                var emit = library.Emit(stream, options: new EmitOptions(metadataOnly: metadataOnly, includePrivateMembers: !metadataOnly));
                if (!emit.Success) throw new Exception(string.Join(", ", emit.Diagnostics));
                reference = MetadataReference.CreateFromImage(stream.ToArray());
            }
            var consumer = Build("Client", "[assembly: Immutive.Purity.PureByDefault] " +
                $"static class Client {{ static {type} Run(int n) => {expression}; }}", true,
                dependency == null ? [reference] : [reference, dependency.ToMetadataReference()]);
            var diagnostics = await consumer.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (expected == null ? !diagnostics.IsEmpty :
                diagnostics.Length != 1 || diagnostics[0].Id != expected ||
                diagnostics[0].Severity != (expected == risk ? DiagnosticSeverity.Info : DiagnosticSeverity.Error) ||
                diagnostics[0].Location.SourceTree?.FilePath != "Client.cs" ||
                diagnostics[0].Location.SourceTree!.GetText().ToString(diagnostics[0].Location.SourceSpan) != (site ?? expression))
                throw new Exception($"Project case {passed + 1}, {expression}: expected {expected}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
