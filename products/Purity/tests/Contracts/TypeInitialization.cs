using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class TypeInitialization
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const string unknown = "PURE003";
        var baseline = CSharpCompilation.Create("InitializerTests", references: framework,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        int count = 0;
        const string tax = "[Pure] public static int Tax(int amount) => amount * Rate;";
        const string rate = "static readonly int Rate = Rates.Standard;";
        const string rates = "static class Rates { public static int Standard { get; } = Basis.Percent + 1; }";
        const string basis = "static class Basis { public static readonly int Percent = 7; }";
        await Check("literal", "static readonly int Rate = 8;" + tax);
        await Check("three types", rate + tax, other: rates + basis);
        await Check("edited dependency", rate + tax, unknown, rates + basis.Replace("= 7", "= Environment.TickCount"));
        await Check("restored dependency", rate + tax, other: rates + basis);
        await Check("same type across partial declarations", "static readonly int Rate = First + First; " + tax, unknown,
            "static partial class Rules { static readonly int First = 4; }");
        await Check("multiple declarators", "static readonly int Base = 2, Rate = Base * 4;" + tax);
        await Check("chain with diamond", "static readonly int Rate = Rates.Standard + Basis.Percent;" + tax, other: rates + basis);
        await Check("auto-property", "static int Rate { get; } = 8;" + tax);
        await Check("marked getter", "[Pure] static string Unit { get; } = \"cm\";");
        await Check("const reference", "static readonly string Tag = nameof(Rules) + Unit; const string Unit = \"cm\";" +
            "[Pure] public static string Label() => Tag;");
        await Check("string concatenation", "static readonly string Tag = \"unit\" + Suffix.Text;" +
            "[Pure] static string Label() => Tag;", other: "static class Suffix { public static readonly string Text = \"A\"; }");
        await Check("implicit formatting", "static readonly string Tag = \"unit\" + Basis.Percent;" +
            "[Pure] static string Label() => Tag;", unknown, basis);
        await Check("generic owner", "static readonly int Rate = Units<long>.Count;" + tax, other:
            "static class Units<T> { public static readonly int Count = 8; }");
        await Check("generic initializer varies", "static readonly int Rate = Units<long>.Count;" + tax, unknown,
            "static class Units<T> { public static readonly int Count = typeof(T).GetHashCode(); }");
        await Check("implicit user conversion", "static readonly int Rate = new Input();" + tax, unknown,
            "struct Input { public static implicit operator int(Input x) => Environment.TickCount; }");
        await Check("same type cycle", "static readonly int Rate = Other, Other = Rate;" + tax, unknown);
        await Check("cycle across types", rate + tax, unknown,
            "static class Rates { public static int Standard { get; } = Rules.Tax(2); }");
        await Check("cycle across slots", "internal static readonly int Rate = Rates.Standard;" + tax, unknown,
            "static class Rates { public static int Standard { get; } = Rules.Rate; }");
        await Check("implicit cast", "static readonly int Rate = Basis.Size;" + tax, other:
            "static class Basis { public static readonly byte Size = 8; }");
        await Check("thread-local", "[ThreadStatic] static readonly int Rate = 8;" + tax, unknown);
        await Check("thread-local backing field", "[field: ThreadStatic] static int Rate { get; } = 8;" + tax, unknown);
        await Check("getter with lock", "static int Rate { [System.Runtime.CompilerServices.MethodImpl(" +
            "System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] get; } = 8;" + tax, unknown);
        await Check("unused initializer", "static readonly int Rate = 8, Other = Environment.TickCount;" + tax, unknown);
        await Check("extra property", "static readonly int Rate = 8; static int Stamp { get; } = Environment.TickCount;" + tax, unknown);
        await Check("extra event", "static readonly int Rate = 8; static event Action Changed = () => {};" + tax, unknown);
        await Check("partial", "static readonly int Rate = 8;" + tax, unknown,
            "static partial class Rules { static readonly int Extra = Environment.TickCount; }");
        await Check("partial safe", "static readonly int Rate = 8;" + tax, other:
            "static partial class Rules { static readonly int Extra = 1; }");
        await Check("setter", "static readonly int Rate = 8; static int Scale { get; set; } = 2;" + tax, unknown);
        await Check("assignment", "static int State; static readonly int Rate = (State = 8);" + tax, unknown);
        await Check("mutable input", "static int State; static readonly int Rate = State;" + tax, unknown);
        await Check("explicit constructor", "static readonly int Rate = 8; static Rules() {}" + tax, unknown);
        await Check("custom getter", rate + tax, unknown,
            "static class Rates { public static int Standard => Environment.TickCount; }");
        await Check("impure getter", rate + tax, unknown,
            "static class Rates { [Impure] public static int Standard { get; } = 7; }");
        await Check("division", "static readonly int Rate = 1 / Basis.Percent;" + tax, unknown, basis);
        await Check("checked", "static readonly int Rate = checked(Basis.Percent + 1);" + tax, unknown, basis);
        await Check("arithmetic in body", "static readonly int Rate = 8;" + tax.Replace("amount * Rate", "Rate / amount"), "PURE002");
        await Check("mutable body", "static readonly int Rate = 8;" + tax.Replace("amount * Rate", "Environment.TickCount * Rate"), "PURE001");
        await Check("depth limit", "static readonly int Rate = L0.Value;" + tax, unknown,
            string.Concat(Enumerable.Range(0, 285).Select(i =>
                $"static class L{i} {{ public static readonly int Value = L{i + 1}.Value; }}")) +
                "static class L285 { public static readonly int Value = 8; }");
        const string id = "[Pure] static int Id(int n) => n;";
        await Check("private marker", "private static readonly object Evaluating = new();" + id);
        await Check("marker read", "private static readonly object Evaluating = new();" +
            "[Pure] static bool IsReady() => Evaluating is not null;", unknown);
        await Check("stateful policy", "static readonly int Rate = Policy.Rate;" + tax, unknown,
            "sealed class Policy { public static readonly Policy Instance = new(); " +
            "private int Stamp = Environment.TickCount; public static readonly int Rate = 8; }");
        await Check("stateless policy in dependency", "static readonly int Rate = Policy.Rate;" + tax, other:
            "sealed class Policy { public static readonly Policy Instance = new(); public static readonly int Rate = 8; }");
        await Check("custom policy constructor", "static readonly int Rate = Policy.Rate;" + tax, unknown,
            "sealed class Policy { public static readonly Policy Instance = new(); " +
            "Policy() => _ = Environment.TickCount; public static readonly int Rate = 8; }");
        await Check("finalizer", "static readonly int Rate = Policy.Rate;" + tax, unknown,
            "sealed class Policy { public static readonly Policy Instance = new(); " +
            "~Policy() => _ = Environment.TickCount; public static readonly int Rate = 8; }");
        await Check("readonly value", "[Pure] static int Price(Order order) => order.Tax(2);", other:
            "readonly struct Order { static readonly int Rate = 8; public int Tax(int value) => value * Rate; }");
        await Check("changing value", "[Pure] static int Price(Order order) => order.Tax(2);", unknown,
            "readonly struct Order { static readonly int Rate = Environment.TickCount; public int Tax(int value) => value * Rate; }");
        Console.WriteLine($"PASS Purity type initialization contracts ({count} cases)");

        async Task Check(string name, string members, string? expected = null, string other = "")
        {
            const string usings = "using System; using Immutive.Purity; ";
            var syntax = CSharpSyntaxTree.ParseText(usings + "static partial class Rules { " + members + " }", path: "Rules.cs");
            var dependency = CSharpSyntaxTree.ParseText(usings + other, path: "Dependency.cs");
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
                baseline.AddSyntaxTrees(syntax, dependency), out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length > 0 || generated.Length > 0)
                throw new Exception($"{name}: {string.Join(", ", errors.Concat(generated))}");
            var findings = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (expected == null ? !findings.IsEmpty : findings.Length != 1 || findings[0].Id != expected ||
                findings[0].Location.SourceTree != syntax)
                throw new Exception($"{name}: expected {expected}, got {string.Join(", ", findings)}");
            count++;
        }
    }
}
