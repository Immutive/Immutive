using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Collections
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers,
        Func<CSharpCompilation, CSharpParseOptions, CSharpCompilation> replace)
    {
        var additional = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Collections.Immutable.dll" or "System.Collections.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        var baseline = CSharpCompilation.Create("Collections", references: framework.Concat(additional),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        const string effect = "PURE001", risk = "PURE002", unknown = "PURE003";
        int passed = 0;
        foreach (string shape in new[] { "ImmutableArray", "ImmutableList" })
        {
            string build = $"[Pure] static {shape}<int> Build(int x) => ";
            string size = shape == "ImmutableArray" ? "Length" : "Count";
            foreach (var expression in new[]
            {
                $"{shape}<int>.Empty", $"{shape}.Create<int>()", $"{shape}.Create(x)",
                $"{shape}.Create(x, 2, 3, 4)", $"{shape}.Create(x, 2, 3, 4, 5)",
                $"{shape}.Create<int>([x, 2])", "[]", "[1, x, 3]", $"{shape}<int>.Empty.Add(x)",
                $"{shape}.Create(x, 2).SetItem(1, 7)", $"{shape}.Create(x).AddRange({shape}.Create(1, 2))"
            })
                await Check(expression, build + expression + ";");
            await Check($"{shape} params clock", build + $"{shape}.Create(x, 2, 3, 4, State.Value);", effect, "State.Value");
            await Check($"{shape} mutation clock", build + $"{shape}<int>.Empty.Add(Environment.TickCount);",
                effect, "Environment.TickCount");
            await Check($"{shape} literal clock", build + "[1, State.Value, 3];", effect, "State.Value");
            await Check($"{shape} division", build + "[1, 100 / x];", risk, "100 / x");
            await Check($"{shape} verified data", $"""
                [Pure] static {shape}<Entry> Build(int x) => [new Entry(x), new(x + 1)];
                """, extra: "readonly record struct Entry(int Value);");
            await Check($"{shape} mutable data", $"""
                [Pure] static {shape}<Entry> Build(int x) => [new Entry(x)];
                """, unknown, extra: "record struct Entry(int Value);");
            await Check($"{shape} array argument", $"[Pure] static {shape}<int> Copy() => {shape}.Create(new int[] {{ 1, 2 }});", unknown);
            await Check($"{shape} existing array", build + $"{shape}.Create<int>(State.Buffer);", unknown);
            await Check($"{shape} borrowed span", build + $"{shape}.Create<int>(State.Span);", unknown);
            await Check($"{shape} no mutable spreads", build + "[.. State.Buffer];", unknown);
            await Check($"{shape} spread hidden clock", build + "[.. State.Read()];", effect, "State.Value");
            await Check($"{shape} implicit element operator", build + "[default(Other)];", unknown,
                extra: "readonly struct Other { public static implicit operator int(Other x) => Environment.TickCount; }");
            await Check($"{shape} implicit spread operator", build + "[.. ImmutableArray.Create(default(Other))];", unknown,
                extra: "readonly struct Other { public static implicit operator int(Other x) => Environment.TickCount; }");
            await Check($"{shape} index", $"[Pure] static int Read(int x) => {shape}.Create(x, 7)[1];");
            await Check($"{shape} bad index", $"[Pure] static int Read(int x) => {shape}.Create(x)[1];", risk);
            await Check($"{shape} bad set", build + $"{shape}.Create(x).SetItem(-1, 7);", risk);
            await Check($"{shape} set argument", build + $"{shape}.Create(x).SetItem(0, State.Value);", effect, "State.Value");
            await Check($"{shape} index from clock", $"[Pure] static int Read() => {shape}.Create(1)[State.Value];",
                effect, "State.Value");
            await Check($"{shape} size", $"[Pure] static int Read() => {shape}<int>.Empty.{size};");
            await Check($"{shape} empty test", $"[Pure] static bool Read() => {shape}.Create(1).IsEmpty;");
            await Check($"{shape} missing precondition", $"[Pure] static int Read({shape}<int> a) => a.{size};", risk);
            await Check($"{shape} spread missing precondition", $"[Pure] static {shape}<int> Build({shape}<int> a) => [..a];", risk);
            await Check($"{shape} mutable enumeration", build + $"{shape}<int>.Empty.AddRange(State.Buffer);", unknown);
            await Check($"{shape} interception", build + $"{shape}.Create(x);", unknown, $"{shape}.Create(x)", intercept: true);
            await Check($"{shape} lookalike static factory", build + $"{shape}.Create(x);",
                shape == "ImmutableArray" ? risk : unknown,
                extra: $"static class {shape} {{ public static System.Collections.Immutable.{shape}<T> Create<T>(T x) => throw new Exception(); }}");
            await Check($"{shape} lookalike factory with effect", build + $"{shape}.Create(x);", effect, "Environment.TickCount",
                extra: $"static class {shape} {{ public static System.Collections.Immutable.{shape}<T> Create<T>(T x) {{ _ = Environment.TickCount; return default!; }} }}");
        }
        await Check("fixed arguments inspected", "[Pure] static ImmutableArray<int> Copy() => ImmutableArray.Create(1, State.Value);",
            effect, "State.Value");
        await Check("C# 12 expanded params", "[Pure] static ImmutableArray<int> Copy(int x) => ImmutableArray.Create(x,2,3,4,5);",
            language: LanguageVersion.CSharp12);
        await Check("C# 12 expanded params state", "[Pure] static ImmutableList<int> Copy(int x) => ImmutableList.Create(x, State.Value);",
            effect, "State.Value", language: LanguageVersion.CSharp12);
        await Check("guarded array", """
            [Pure] static ImmutableArray<int> Grow(ImmutableArray<int> a, int x) =>
                a.IsDefault ? [x] : a.Add(x);
            """);
        await Check("immutable list reverse", """
            [Pure] static ImmutableList<int> Copy() => ImmutableList.Create(1, 2).Reverse();
            """);
        await Check("immutable list range reverse", """
            [Pure] static ImmutableList<int> Copy() => ImmutableList.Create(1, 2).Reverse(0, 1);
            """, unknown);
        await Check("expanded range", """
            [Pure] static ImmutableArray<int> Copy() => ImmutableArray<int>.Empty.AddRange(1, 2, 3);
            """);
        await Check("expanded range effect", """
            [Pure] static ImmutableArray<int> Copy() => ImmutableArray<int>.Empty.AddRange(1, State.Value, 3);
            """, effect, "State.Value");
        await Check("guarded nonempty array", """
            [Pure] static int First(ImmutableArray<int> a) => a.IsDefaultOrEmpty ? 0 : a[0];
            """);
        await Check("other array guard", """
            [Pure] static int First(ImmutableArray<int> a, ImmutableArray<int> b) =>
                a.IsDefault || b.IsDefaultOrEmpty ? 0 : a[0];
            """, risk);
        await Check("guarded nonempty list", """
            [Pure] static int First(ImmutableList<int> a) => a is null || a.IsEmpty ? 0 : a[0];
            """);
        await Check("guarded mixed spread", """
            [Pure] static ImmutableList<int> Copy(ImmutableArray<int> a, ImmutableList<int> b) =>
                a.IsDefault || b is null ? [] : [1, ..a, ..b, 3];
            """);
        await Check("guarded mixed AddRange", """
            [Pure] static ImmutableList<int> Copy(ImmutableArray<int> a, ImmutableList<int> b) =>
                a.IsDefault || b is null ? [] : b.AddRange(a);
            """);
        await Check("overload outside contract", """
            [Pure] static ImmutableArray<int> Slice() => ImmutableArray.Create(State.Buffer, 0, 2);
            """, unknown);
        await Check("builder methods", """
            [Pure] static ImmutableArray<int> Build() => ImmutableArray.CreateBuilder<int>().ToImmutable();
            """, unknown);
        await Check("deep update chain", "[Pure] static ImmutableArray<int> Build() => ImmutableArray<int>.Empty" +
            string.Concat(Enumerable.Repeat(".Add(1)", 150)) + ";", unknown);

        Console.WriteLine($"PASS Purity collection contracts ({passed} cases)");

        async Task Check(string name, string rule, string? expected = null, string? site = null, string extra = "",
            bool intercept = false, LanguageVersion language = LanguageVersion.Default)
        {
            var options = new CSharpParseOptions(language);
            if (intercept) options = options.WithFeatures([new("InterceptorsNamespaces", "Replaced")]);
            var tree = CSharpSyntaxTree.ParseText($$"""
                using System;
                using System.Collections.Immutable;
                using Immutive.Purity;
                static class Rules { {{rule}} }
                static class State
                {
                    public static int Value;
                    public static readonly int[] Buffer;
                    public static ReadOnlySpan<int> Span => Buffer;
                    public static ImmutableArray<int> Read() => [State.Value];
                }
                {{extra}}
                """, options, "Collection.cs");
            var input = baseline.AddSyntaxTrees(tree);
            if (intercept) input = replace(input, options);
            CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator()], parseOptions: options)
                .RunGeneratorsAndUpdateCompilation(input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length != 0 || generated.Length != 0)
                throw new Exception($"{name}: {string.Join(", ", errors.Concat(generated))}");
            var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (expected == null ? diagnostics.Length != 0 :
                diagnostics.Length != 1 || diagnostics[0].Id != expected ||
                diagnostics[0].Severity != (expected == risk ? DiagnosticSeverity.Info : DiagnosticSeverity.Warning) ||
                site != null && tree.GetText().ToString(diagnostics[0].Location.SourceSpan) != site)
                throw new Exception($"{name}: expected {expected} {site}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
