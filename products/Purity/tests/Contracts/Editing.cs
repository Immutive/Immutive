using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Editing
{
    // Keep every caller tree and the analyzer instance alive while only the
    // helper body changes. Compare document diagnostics with whole builds.
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var additional = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Linq.dll" or "System.Collections.Immutable.dll" or "System.Collections.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        var model = CSharpSyntaxTree.ParseText("""
            using Immutive.Purity;
            [assembly: PureByDefault]
            public readonly record struct Line(int Quantity);
            """, path: "Line.cs");
        const string site = "Adjuster.Change(x.Quantity, delta)";
        var callers = Enumerable.Range(0, 16).Select(i => CSharpSyntaxTree.ParseText($$"""
            using System.Collections.Immutable;
            using System.Linq;
            static class Order{{i}}
            {
                public static ImmutableArray<Line> Adjust(ImmutableArray<Line> a, int delta) =>
                    a.IsDefaultOrEmpty ? ImmutableArray<Line>.Empty :
                    a.Where(x => x.Quantity > 0).Select(x => x with { Quantity = {{site}} }).ToImmutableArray();
            }
            """, path: $"Order{i}.cs")).ToArray();
        var input = CSharpCompilation.Create("Orders", callers.Append(model), framework.Concat(additional),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            input, out var output, out var errors);
        if (!errors.IsEmpty) throw new Exception($"Marker generation: {string.Join(", ", errors)}");

        SyntaxTree? helper = null;
        await Edit("n + delta");
        await Edit("n + Environment.TickCount", "PURE001", "Environment.TickCount");
        await Edit("HashCode.Combine(n)", "PURE003", "HashCode.Combine(n)");
        await Edit("n / delta", "PURE002", "n / delta");
        await Edit("n +", incomplete: true);
        await Edit("n + delta");
        Console.WriteLine("PASS Purity live edits (6 revisions, 16 unchanged callers)");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var analysis = output.WithAnalyzers(analyzers);
        try
        {
            await analysis.GetAnalyzerDiagnosticsAsync(canceled.Token);
            throw new Exception("Expected canceled analyzer request");
        }
        catch (OperationCanceledException) when (canceled.IsCancellationRequested) { }
        if (!(await analysis.GetAnalyzerDiagnosticsAsync()).IsEmpty)
            throw new Exception("Fresh diagnostics failed after cancellation");
        Console.WriteLine("PASS Purity cancellation and retry");
        await SelectionEdits(framework, analyzers);
        await StorageEdits(framework, analyzers);
        await HelperEdits(framework, analyzers);
        await PartialPropertyEdits(framework, analyzers);
        await SharedCalls(framework, analyzers);
        await MixedDocument(framework, analyzers);

        async Task Edit(string expression, string? id = null, string? cause = null, bool incomplete = false)
        {
            var next = CSharpSyntaxTree.ParseText($$"""
                using System;
                static class Adjuster { public static int Change(int n, int delta) => {{expression}}; }
                """, path: "Adjuster.cs");
            output = helper == null ? output.AddSyntaxTrees(next) : output.ReplaceSyntaxTree(helper, next);
            helper = next;
            var compilerErrors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (compilerErrors.Any() != incomplete)
                throw new Exception($"Edit '{expression}': unexpected compiler state: {string.Join(", ", compilerErrors.AsEnumerable())}");

            var analysis = output.WithAnalyzers(analyzers);
            var live = await analysis.GetAnalyzerSemanticDiagnosticsAsync(
                output.GetSemanticModel(callers[0]), null, CancellationToken.None);
            var build = await analysis.GetAnalyzerDiagnosticsAsync();
            if (incomplete)
            {
                if (live.Concat(build).Any(d => !d.Id.StartsWith("PURE", StringComparison.Ordinal)))
                    throw new Exception($"Analyzer failure during edit: {string.Join(", ", live.Concat(build))}");
                return;
            }

            static string? Text(Location location) => location.SourceTree?.GetText().ToString(location.SourceSpan);
            bool Match(Diagnostic d, SyntaxTree tree) => d.Id == id && d.Location.SourceTree == tree &&
                d.Severity == (id == "PURE002" ? DiagnosticSeverity.Info : DiagnosticSeverity.Error) &&
                (tree == next ? Text(d.Location) == cause : Text(d.Location) == site &&
                    d.AdditionalLocations.Any(l => l.SourceTree == next && Text(l) == cause));

            if (id == null ? !live.IsEmpty || !build.IsEmpty :
                live.Length != 1 || !Match(live[0], callers[0]) || build.Length != callers.Length + 1 ||
                callers.Append(next).Any(tree => !build.Any(d => Match(d, tree))))
                throw new Exception($"Edit '{expression}': unexpected live/build results: {string.Join(", ", live.Concat(build))}");
        }
    }

    // The callers and their source locations survive every edit. Even a
    // field-backed read becoming a clock at the same site must invalidate
    // the old storage fact. A changed initializer also invalidates a helper
    // whose own source text remains identical.
    private static async Task HelperEdits(PortableExecutableReference[] framework,
        ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var clients = CSharpSyntaxTree.ParseText("""
            using Immutive.Purity;
            static class Order
            {
                [Pure] static int First(Line x) => Price.Add(x.Amount);
                [Pure] static int Second(Line x) => Price.Add(x.Amount);
            }
            """, path: "Order.cs");
        var helper = CSharpSyntaxTree.ParseText("""
            static class Price { public static int Add(int n) => n + Basis.Rate; }
            """, path: "Price.cs");
        var source = CSharpCompilation.Create("Storage", [clients, helper], framework,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(source, out var root, out _);
        const string clock = "System.Environment.TickCount";
        var revisions = new[] { Check("8", "{ get; }"), Check("8", "=> " + clock + ";", "PURE001"),
            Check(clock, "{ get; }", "PURE003"), Check("8", "{ get; }") };
        await Task.WhenAll(revisions);
        Console.WriteLine("PASS Purity shared storage and initializer edits");

        async Task Check(string rate, string getter, string? code = null)
        {
            var model = CSharpSyntaxTree.ParseText($$"""
                static class Basis { public static readonly int Rate = {{rate}}; }
                readonly struct Line { public int Amount {{getter}} }
                """, path: "Line.cs");
            var input = root.AddSyntaxTrees(model);
            if (input.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                throw new Exception("Invalid helper edit fixture");
            var diagnostics = await input.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (diagnostics.Length != (code == null ? 0 : 2) || diagnostics.Any(d => d.Id != code) ||
                code != null && new[] { "Order.First", "Order.Second" }.Any(name =>
                    !diagnostics.Any(d => d.GetMessage().Contains(name))))
                throw new Exception($"Unexpected diagnostics for {getter}, {rate}: {string.Join(", ", diagnostics)}");
        }
    }

    // Keep the very same helper syntax trees across different compilations.
    // The constant and the partial type's contract live in a separate file.
    private static async Task SelectionEdits(PortableExecutableReference[] framework,
        ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var helpers = Enumerable.Range(0, 12).Select(i => CSharpSyntaxTree.ParseText($$"""
            static class Helper{{i}}
            {
                public static int Read() => State.Input;
            }
            """, path: $"Helper{i}.cs")).ToArray();
        var calls = string.Join(" + ", Enumerable.Range(0, helpers.Length).Select(i => $"Helper{i}.Read()"));
        var consumer = CSharpSyntaxTree.ParseText($$"""
            static partial class Domain
            {
                public static int Run() => {{calls}};
            }
            static class Labels
            {
                public static int Clock { [Immutive.Purity.Pure] get => System.Environment.TickCount; }
            }
            """, path: "Use.cs");
        var source = CSharpCompilation.Create("SameTrees", helpers.Append(consumer), framework,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            source, out var template, out _);
        await Task.WhenAll(Check(true, false), Check(false, true), Check(true, true), Check(true, false));
        Console.WriteLine("PASS Purity selection across four compilations and twelve shared helper trees");

        async Task Check(bool selected, bool mutable)
        {
            var config = CSharpSyntaxTree.ParseText($$"""
                using Verify = Immutive.Purity.PureAttribute;
                {{(selected ? "[Verify]" : "")}} static partial class Domain { }
                static class State { public {{(mutable ? "static" : "const")}} int Input = 1; }
                """, path: "Selection.cs");
            var compilation = template.AddSyntaxTrees(config);
            if (compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                throw new Exception("Invalid selection fixture");
            var results = await compilation.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            string[] sites = results.Select(d => d.Location.SourceTree?.GetText().ToString(d.Location.SourceSpan) ?? "")
                .Order(StringComparer.Ordinal).ToArray();
            string[] expected = selected && mutable
                ? ["State.Input", "System.Environment.TickCount"] : ["System.Environment.TickCount"];
            if (results.Any(d => d.Id != "PURE001") || !sites.SequenceEqual(expected))
                throw new Exception($"Unexpected selection {selected}/{mutable}: {string.Join(", ", results)}");
        }
    }

    // Under the assembly default a plain stored value has no separate
    // obligation, but a marker on the property or getter still opts in.
    // Replace the policy file while keeping the generated tree identical.
    private static async Task StorageEdits(PortableExecutableReference[] framework,
        ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var generated = CSharpSyntaxTree.ParseText("""
            using Verify = Immutive.Purity.PureAttribute;
            partial class Draft
            {
                public int Plain { get; set; }
                [Verify] public int Price { get; set; }
                public int Quantity { [Verify] get; set; }
                public static int Time => System.Environment.TickCount;
            }
            static class Other { public static long Live() => System.Environment.TickCount64; }
            """, path: "Model.g.cs");
        var source = CSharpCompilation.Create("Storage", [generated], framework,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            source, out var template, out _);
        foreach (bool selected in new[] { false, true, false })
        {
            var policy = CSharpSyntaxTree.ParseText($$"""
                using Immutive.Purity;
                [assembly: PureByDefault]
                {{(selected ? "[Pure]" : "")}} partial class Draft
                {
                    public int Stored { get; set; }
                }
                """, path: "Draft.cs");
            var compilation = template.AddSyntaxTrees(policy);
            if (compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                throw new Exception("Invalid storage fixture");
            var analysis = compilation.WithAnalyzers(analyzers);
            var live = await analysis.GetAnalyzerSemanticDiagnosticsAsync(compilation.GetSemanticModel(generated),
                null, CancellationToken.None);
            var full = await analysis.GetAnalyzerDiagnosticsAsync();
            string[] expected = selected
                ? ["PURE003 Price", "PURE003 Quantity", "PURE001 System.Environment.TickCount"]
                : ["PURE003 Price", "PURE003 Quantity"];
            foreach (var results in new[] { live, full })
            {
                var sites = results.OrderBy(d => d.Location.SourceSpan.Start)
                    .Select(d => d.Id + " " + d.Location.SourceTree?.GetText().ToString(d.Location.SourceSpan));
                if (results.Any(d => d.Location.SourceTree != generated || d.Severity != DiagnosticSeverity.Error) ||
                    !sites.SequenceEqual(expected))
                    throw new Exception($"Unexpected storage selection for {selected}: {string.Join(", ", results)}");
            }
        }
        Console.WriteLine("PASS Purity stored getters and edited partial markers in generated code");
    }

    // Roslyn can omit the implementation's property callbacks from a
    // document request. Query the implementation before the complete build.
    private static async Task PartialPropertyEdits(PortableExecutableReference[] framework,
        ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const string clock = "System.Environment.TickCount";
        foreach (bool generated in new[] { true, false })
        {
            var definition = CSharpSyntaxTree.ParseText("""
                using Immutive.Purity;
                [assembly: PureByDefault]
                partial class Draft
                {
                    public static partial int A { [Pure] get; }
                    [Pure] public static partial int B { get; }
                    public static partial int C { get; }
                    public static partial int D { get; }
                }
                """, path: generated ? "Draft.cs" : "Draft.g.cs");
            var source = CSharpCompilation.Create("Split", [definition], framework,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
                source, out var template, out _);

            foreach (bool edited in new[] { false, true, false })
            {
                var text = $$"""
                    partial class Draft
                    {
                        public static partial int A => {{(edited ? clock : "1")}};
                        public static partial int B { get => {{(edited ? clock : "2")}}; }
                        public static partial int C => {{(edited ? clock : "3")}};
                        [System.CodeDom.Compiler.GeneratedCode("tool", "1")]
                        public static partial int D => {{clock}};
                    }
                    """;
                var implementation = CSharpSyntaxTree.ParseText(text, path: generated ? "Body.g.cs" : "Body.cs");
                var compilation = template.AddSyntaxTrees(implementation);
                if (compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                    throw new Exception("Invalid split property fixture");
                var model = compilation.GetSemanticModel(implementation);
                var positions = implementation.GetRoot().DescendantNodes()
                    .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax>()
                    .Where(n => n.ToString() == clock).Select(n => n.Span).ToArray();
                var expected = positions.Take(edited ? generated ? 2 : 3 : 0).ToArray();
                var analysis = compilation.WithAnalyzers(analyzers);
                if (edited)
                {
                    using var cancellation = new CancellationTokenSource();
                    cancellation.Cancel();
                    try
                    {
                        await analysis.GetAnalyzerSemanticDiagnosticsAsync(model, positions[1], cancellation.Token);
                        throw new Exception("Expected canceled split property request");
                    }
                    catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                    Check(await analysis.GetAnalyzerSemanticDiagnosticsAsync(model, positions[1], CancellationToken.None),
                        [positions[1]]);
                }
                Check(await analysis.GetAnalyzerSemanticDiagnosticsAsync(model, null, CancellationToken.None), expected);
                Check(await analysis.GetAnalyzerSemanticDiagnosticsAsync(compilation.GetSemanticModel(definition), null,
                    CancellationToken.None), []);
                Check(await analysis.GetAnalyzerDiagnosticsAsync(), expected);

                void Check(ImmutableArray<Diagnostic> results, Microsoft.CodeAnalysis.Text.TextSpan[] spans)
                {
                    if (!results.Select(d => d.Location.SourceSpan).OrderBy(s => s.Start).SequenceEqual(spans) ||
                        results.Any(d => d.Id != "PURE001" || d.Severity != DiagnosticSeverity.Error ||
                            d.Location.SourceTree != implementation))
                        throw new Exception($"Split properties generated={generated} edited={edited}, " +
                            $"expected {spans.Length} diagnostics, found {string.Join(", ", results)}");
                }
            }
        }
        Console.WriteLine("PASS Purity split property edits, document and span diagnostics");
    }

    // Encounter a completed helper on both edges of a diamond, then the
    // still-active root. A subsequent effect must supersede recursion.
    private static async Task SharedCalls(PortableExecutableReference[] framework,
        ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var caller = CSharpSyntaxTree.ParseText("""
            static partial class Pricing
            {
                [Immutive.Purity.Pure] static int Total(int n) => First(n) + Second(n);
                static int First(int n) => Common(n);
                static int Second(int n) => Common(n) + Extra(n);
                static int Common(int n) => n + 1;
            }
            """, path: "Prices.cs");
        var input = CSharpCompilation.Create("Prices", [caller], framework,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            input, out var template, out _);
        await Task.WhenAll(Check("n"), Check("Total(n)", "PURE003", "Total(n)"),
            Check("Total(n) + System.Environment.TickCount", "PURE001", "System.Environment.TickCount"),
            Check("Common(n)"));
        Console.WriteLine("PASS Purity shared helpers and recursion across concurrent snapshots");

        async Task Check(string body, string? id = null, string? site = null)
        {
            var extra = CSharpSyntaxTree.ParseText(
                $"static partial class Pricing {{ static int Extra(int n) => {body}; }}", path: "Extra.cs");
            var output = template.AddSyntaxTrees(extra);
            if (output.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                throw new Exception("Invalid shared helper fixture");
            var results = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (id == null ? !results.IsEmpty :
                results.Length != 1 || results[0].Id != id || results[0].Severity != DiagnosticSeverity.Warning ||
                results[0].Location.SourceTree != extra || extra.GetText().ToString(results[0].Location.SourceSpan) != site ||
                !results[0].AdditionalLocations.Any(l => l.SourceTree == caller && caller.GetText().ToString(l.SourceSpan) == "Total"))
                throw new Exception($"Unexpected result for {body}: {string.Join(", ", results)}");
        }
    }

    // A document-level generated flag would also select the hidden method.
    // A request for only Live must not return the explicit opt-in next door.
    private static async Task MixedDocument(PortableExecutableReference[] framework,
        ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const string source = """
            using Immutive.Purity;
            [assembly: PureByDefault]
            [System.CodeDom.Compiler.GeneratedCode("tool", "1")]
            static class Generated
            {
                public static int Hidden() => System.Environment.TickCount;
                [Pure] public static long Explicit() => System.Environment.TickCount64;
            }
            static class User
            {
                public static int Live() => System.Environment.TickCount;
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, path: "Mixed.cs");
        var input = CSharpCompilation.Create("Mixed", [tree], framework,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            input, out var output, out var errors);
        if (!errors.IsEmpty || output.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
            throw new Exception("Invalid mixed document fixture");
        var analysis = output.WithAnalyzers(analyzers);
        var model = output.GetSemanticModel(tree);
        var live = source.LastIndexOf("System.Environment.TickCount", StringComparison.Ordinal);
        var span = new Microsoft.CodeAnalysis.Text.TextSpan(live, 6);
        var selected = await analysis.GetAnalyzerSemanticDiagnosticsAsync(model, span, CancellationToken.None);
        var all = await analysis.GetAnalyzerDiagnosticsAsync();
        if (selected is not [{ Id: "PURE001" } diagnostic] || diagnostic.Location.SourceSpan.Start != live ||
            all.Length != 2 || all.Any(d => d.Id != "PURE001" || d.Location.SourceTree != tree) ||
            !all.Select(d => d.Location.SourceSpan.Start).Order().SequenceEqual(
                [source.IndexOf("System.Environment.TickCount64", StringComparison.Ordinal), live]))
            throw new Exception($"Unexpected partial/full results: {string.Join(", ", selected)} / {string.Join(", ", all)}");
        Console.WriteLine("PASS Purity partial diagnostic request in a mixed document");
    }
}
