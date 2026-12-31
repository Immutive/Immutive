using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class References
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        int passed = 0;
        const string good = "x * 2", bad = "x * System.Environment.TickCount";
        var source = Compile("Domain", good);
        var image = Emit(source);
        var newer = Emit(Compile("Domain", bad));
        var id = ((AssemblyMetadata)image.GetMetadata()).GetModules().Single().GetModuleVersionId();
        var pin = $"[assembly: AssumePure(typeof(Cost), nameof(Cost.Price), typeof(int), ModuleVersionId = \"{id:D}\")]";
        var conditional = $"[assembly: AssumePureWhen(typeof(Cost), nameof(Cost.Price), typeof(int), ModuleVersionId = \"{id:D}\", WhenParameter = \"x\", Is = 1)]";
        await Check(source.ToMetadataReference(), "");
        await Check(Compile("Domain", bad).ToMetadataReference(), "", "PURE001");
        await Check(Compile("Domain", "20 / x").ToMetadataReference(), "", "PURE002");
        await Check(Compile("Domain", "System.HashCode.Combine(x)").ToMetadataReference(), "", "PURE003");
        await Check(Compile("Domain", good, "").ToMetadataReference(), "", "PURE003");
        await Check(Compile("Domain", good, "[Impure]").ToMetadataReference(), "", "PURE001");
        await Check(image, "", "PURE003"); // A binary marker alone proves nothing.
        await Check(newer, "", "PURE003");
        await Check(image, pin, "PURE005");
        var facade = Emit(Compile("Domain", good), metadataOnly: true);
        var facadeId = ((AssemblyMetadata)facade.GetMetadata()).GetModules().Single().GetModuleVersionId();
        await Check(facade, pin.Replace(id.ToString(), facadeId.ToString()), "PURE003", "PURE004");
        await Check(newer, pin, "PURE003", "PURE004");
        await Check(image, pin.Replace(id.ToString(), "bad-id"), "PURE003", "PURE004");
        await Check(source.ToMetadataReference(), pin, "PURE004");
        await Check(image, conditional, "PURE005");
        await Check(newer, conditional, "PURE003", "PURE004");
        await Check(image, conditional + "\n" + conditional.Replace("Is = 1", "Is = 2").Replace(id.ToString(), "bad-id"),
            "PURE003", "PURE004", "PURE004");
        await Check(image, pin, "PURE005");
        await Check(source.ToMetadataReference(), "");
        await Projects();
        Console.WriteLine($"PASS Purity referenced project and DLL contracts ({passed} cases)");

        async Task Projects()
        {
            const string ordinary = "public static int Price(int x) => x * 2;";
            const string defaults = "[assembly: PureByDefault] ";
            await Call("[Pure]", ordinary);
            var guard = Project("Pricing", defaults + """
                public static class Cost {
                    public static void Price(int x) {
                        if (x < 0) throw new System.ArgumentOutOfRangeException(nameof(x), x, null);
                    }
                }
                """);
            await Client([guard], "PURE002", returnsVoid: true);
            await Client([Emit((CSharpCompilation)guard.Compilation, metadataOnly: false)], "PURE003", returnsVoid: true);
            await Client([Project("Pricing", defaults +
                "public static class Cost { public static void Price(int x) { var time = System.Environment.TickCount; } }")],
                "PURE001", returnsVoid: true);
            await Call(defaults, ordinary);
            await Call(defaults, "public static int Price(int x) => System.Environment.TickCount;", "PURE001");
            await Call(defaults, "[Impure] " + ordinary, "PURE001");
            await Call("[Impure]", "[Pure] " + ordinary);
            await Call("[Pure]", "[Impure] " + ordinary, "PURE001");
            await Call("[Pure]", "static Cost() { } " + ordinary, "PURE003");
            await Call(defaults, "public static int Price(int x) => 20 / x;", "PURE002");
            await Call(defaults, ordinary, "PURE001", "Cost.Price(System.Environment.TickCount)");
            await Call("[Pure]", "public static int Rate => 3;", null, "Cost.Rate");
            await Call("", "[Pure] public static int Rate { get => 3; }", null, "Cost.Rate");
            await Call("", "public static int Rate { [Pure] get => 3; }", null, "Cost.Rate");
            await Call("", "public static int Rate => 3;", "PURE003", "Cost.Rate");
            await Call(defaults, "public static int Rate => System.Environment.TickCount;", "PURE001", "Cost.Rate");
            await Call("[Pure]", "public static int Rate { [Impure] get => 3; }", "PURE001", "Cost.Rate");
            await Call(defaults, "public static int Rate { get; } = 3;", null, "Cost.Rate");
            await Call(defaults, "public static int Rate { get; set; }", "PURE001", "Cost.Rate");
            await Call(defaults, """
                public static int Rate {
                    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]
                    get => 3;
                }
                """, "PURE003", "Cost.Rate");

            // A linked tree can mean different things in each project.
            // In the producer this reads the clock. Binding the same syntax
            // in Client would turn it into a constant and silently accept it.
            var shared = CSharpSyntaxTree.ParseText(
                "public static class Cost { public static int Price(int x) => Rate.Value; }", path: "Shared.cs");
            var linked = Build("Linked", "static class Rate { public static int Value => System.Environment.TickCount; }", [])
                .AddSyntaxTrees(shared);
            await Client([linked.ToMetadataReference(aliases: ["pricing"])], "PURE003", "pricing::Cost.Price(1)", shared);

            var leaf = Project("Rates", "[Pure] public static class Rate { public static int Read(int x) => x; }");
            var clock = Project("Rates", "[Pure] public static class Rate { public static int Read(int x) => System.Environment.TickCount; }");
            var price = Middle(leaf);
            await Client([price, leaf]);
            await Client([Middle(clock), clock], "PURE001");
            await Client([price, leaf]);
            await Client([price, clock], "PURE003"); // Same assembly identity, different compilation.
            await Client([price], "PURE003");
            var dll = Emit((CSharpCompilation)leaf.Compilation);
            await Client([Middle(dll), dll], "PURE003");
            var assumed = Project("Pricing", """
                [assembly: AssumePure(typeof(Rate), nameof(Rate.Read), typeof(int))]
                [Pure] public static class Cost { public static int Price(int x) => Rate.Read(x); }
                """, dll);
            await Client([assumed, dll], "PURE003");
            var middle = Project("Tax", "[Pure] public static class Tax { public static int Read(int x) => Rate.Read(x); }", leaf);
            await Client([Middle(middle, "Tax", leaf), middle, leaf]);
            var extra = Project("Fee", "[Pure] public static class Fee { public static int Read(int x) => Tax.Read(x); }", middle, leaf);
            await Client([Middle(extra, "Fee", middle, leaf), extra, middle, leaf], "PURE003");
            var large = Project("Budget", "[Pure] public static class Cost { public static int Price(int x) { " +
                string.Concat(Enumerable.Repeat("x = x + 1;", 800)) + "return x; } }");
            await Client([large], "PURE003");
            await Client([price, leaf]);

            // These references share the same syntax tree. Only the declaring
            // project's own Rate and selection make a particular call safe.
            var fixedRate = SharedRate("FixedRate", "1", selected: true);
            var clockRate = SharedRate("ClockRate", "System.Environment.TickCount", selected: true);
            var unselected = SharedRate("Unselected", "1", selected: false);
            const string aliases = "extern alias FixedRate; extern alias ClockRate; extern alias Unselected;";
            const string first = "FixedRate::Cost.Price(1)";
            const string second = "FixedRate::Cost.Price(2)";
            await Client([fixedRate, clockRate, unselected], null, first + " + " + second, aliases: aliases);
            await Client([fixedRate, clockRate, unselected], "PURE001",
                first + " + " + second + " + ClockRate::Cost.Price(3)", aliases: aliases, location: "ClockRate::Cost.Price(3)");
            await Client([fixedRate, clockRate, unselected], "PURE003",
                first + " + Unselected::Cost.Price(2)", aliases: aliases, location: "Unselected::Cost.Price(2)");

            var mixed = Project("Mixed", """
                public static class Cost {
                    [Pure] public static int Price(int x) => x;
                    public static int Discount() => 0;
                    [Pure] public static int Next() => System.Environment.TickCount;
                }
                """);
            await Client([mixed], "PURE003", "Cost.Price(1) + Cost.Discount()", location: "Cost.Discount()");
            await Client([mixed], "PURE001", "Cost.Price(1) + Cost.Next()", location: "Cost.Next()");

            // One call fits in the operation budget. Binding the same producer
            // a second time must still debit the caller for every operation.
            string budget = "public static class Cost { public static int Price(int x) { " +
                string.Concat(Enumerable.Repeat("if (x > 1) return x;", 450)) + "return x; } }";
            var repeated = Project("Repeated", "[Pure] " + budget);
            await Client([repeated]);
            await Client([repeated], "PURE003", "Cost.Price(1) + Cost.Price(2)", location: "Cost.Price(2)");

            // A producer with no Purity generator can still supply its exact
            // implementation. Recheck each call, including edits and helpers.
            await PlainProjects();

            async Task PlainProjects()
            {
                CSharpCompilation Plain(string text, params MetadataReference[] dependencies) =>
                    Build("Plain", text, dependencies, markers: false);
                CompilationReference Cost(string body) =>
                    Plain($"public static class Cost {{ {body} }}").ToMetadataReference();

                var plain = Plain($"public static class Cost {{ {ordinary} }}");
                await Client([plain.ToMetadataReference()]);
                var edit = plain.ReplaceSyntaxTree(plain.SyntaxTrees.Single(), CSharpSyntaxTree.ParseText(
                    "public static class Cost { public static int Price(int x) => Read(); " +
                    "static int Read() => System.Environment.TickCount; }", path: "Plain.cs"));
                await Client([edit.ToMetadataReference()], "PURE001");
                await Client([plain.ToMetadataReference()]);
                await Client([plain.ToMetadataReference()], "PURE001", "Cost.Price(System.Environment.TickCount)");
                await Client([Emit(plain)], "PURE003");
                await Client([Emit(plain, metadataOnly: true)], "PURE003");
                await Client([Cost("public static int Rate => 3;")], null, "Cost.Rate");
                await Client([Cost("public static int State; public static int Price(int x) => x + State;")], "PURE001");
                await Client([Cost("public static int Price(int x) => Price(x);")], "PURE003");
                await Client([Cost("public static int Price(int x) => 20 / x;")], "PURE002");
                await Client([Cost("public static void Price(int x) { if (x < 0) throw new System.ArgumentOutOfRangeException(nameof(x)); }")],
                    "PURE002", returnsVoid: true);
                await Client([Cost("static readonly int Stamp = System.Environment.TickCount; " + ordinary)], "PURE003");
                await Client([Plain("""
                    public static partial class Cost { public static int Price(int x) => x; }
                    public static partial class Cost { static Cost() { _ = System.Environment.TickCount; } }
                    """).ToMetadataReference()], "PURE003");
                await Client([Plain("""
                    public static partial class Cost { public static partial int Price(int x); }
                    public static partial class Cost { public static partial int Price(int x) => System.Environment.TickCount; }
                    """).ToMetadataReference()], "PURE001");
                await Client([Plain("""
                    namespace Immutive.Purity { internal sealed class ImpureAttribute : System.Attribute { } }
                    public static class Cost { [Immutive.Purity.Impure] public static int Price(int x) => x; }
                    """).ToMetadataReference()], "PURE001");
                var raw = Plain("static class Rate { public static int Value => System.Environment.TickCount; }")
                    .AddSyntaxTrees(shared);
                await Client([raw.ToMetadataReference(aliases: ["pricing"])], "PURE001", "pricing::Cost.Price(1)", shared);

                var rate = Plain("public static class Rate { public static int Read(int x) => x; }");
                var other = Plain("public static class Rate { public static int Read(int x) => System.Environment.TickCount; }");
                var chain = Middle(rate.ToMetadataReference());
                await Client([chain, rate.ToMetadataReference()]);
                await Client([chain, other.ToMetadataReference()], "PURE003");
                await Client([Middle(other.ToMetadataReference()), other.ToMetadataReference()], "PURE001");
                var indirect = Plain("public static class Cost { public static int Price(int x) => Rate.Read(x); }", dll);
                await Client([indirect.ToMetadataReference(), dll], "PURE003");

                var heavy = Plain(budget).ToMetadataReference();
                await Client([heavy]);
                await Client([heavy], "PURE003", "Cost.Price(1) + Cost.Price(2)", location: "Cost.Price(2)");
            }

            CompilationReference SharedRate(string name, string expression, bool selected)
            {
                var policy = selected ? "[assembly: Immutive.Purity.PureByDefault] " : "";
                var version = Build(name, policy + $"static class Rate {{ public static int Value => {expression}; }}", [])
                    .AddSyntaxTrees(shared);
                if (version.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                    throw new Exception("Invalid shared rate fixture");
                return version.ToMetadataReference(aliases: [name]);
            }

            CompilationReference Middle(MetadataReference rate, string type = "Rate", params MetadataReference[] others) =>
                Project("Pricing", defaults + "public static class Cost { public static int Price(int x) => " + type + ".Read(x); }", [rate, ..others]);

            Task Call(string scope, string body, string? expected = null, string site = "Cost.Price(1)") =>
                Client([Project("Pricing", $"{scope} public static class Cost {{ {body} }}")], expected, site);

            CompilationReference Project(string name, string body, params MetadataReference[] dependencies) =>
                Build(name, "using Immutive.Purity; " + body, dependencies).ToMetadataReference();

            async Task Client(MetadataReference[] dependencies, string? expected = null, string site = "Cost.Price(1)",
                SyntaxTree? linkedFile = null, bool returnsVoid = false, string aliases = "", string? location = null)
            {
                var alias = linkedFile == null ? aliases : "extern alias pricing;";
                var client = Build("Client", $"{alias} using Immutive.Purity; [assembly: PureByDefault] static class C {{ static {(returnsVoid ? "void" : "int")} F() => {site}; }}", dependencies);
                if (linkedFile != null)
                {
                    client = client.AddSyntaxTrees(linkedFile, CSharpSyntaxTree.ParseText("static class Rate { public const int Value = 1; }"));
                    if (client.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                        throw new Exception("Invalid linked project");
                }
                var diagnostics = await client.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
                location ??= expected == "PURE001" && site.Contains("TickCount") ? "System.Environment.TickCount" : site;
                if (diagnostics is [{ Id: "PURE001" } effect])
                {
                    var message = effect.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
                    if (message.Split("Pass external values").Length != 2)
                        throw new Exception($"Expected one suggestion: {message}");
                }
                if (expected == null ? !diagnostics.IsEmpty :
                    diagnostics.Length != 1 || diagnostics[0].Id != expected ||
                    diagnostics[0].Severity != (expected == "PURE002" ? DiagnosticSeverity.Info : DiagnosticSeverity.Error) ||
                    diagnostics[0].Location.SourceTree?.FilePath != "Client.cs" ||
                    diagnostics[0].Location.SourceTree!.GetText().ToString(diagnostics[0].Location.SourceSpan) != location)
                    throw new Exception($"Project case {passed + 1}: expected {expected} on {location}, got {string.Join(", ", diagnostics)}");
                passed++;
            }
        }

        CSharpCompilation Compile(string name, string expression, string marker = "[Pure]", MetadataReference? reference = null)
        {
            string text = reference == null
                ? $"using Immutive.Purity; public static class Cost {{ {marker} public static int Price(int x) => {expression}; }}"
                : $"using Immutive.Purity; {expression}\nstatic class Total {{ [Pure] static int Get() => Cost.Price(1); }}";
            return Build(name, text, reference == null ? [] : [reference]);
        }

        CSharpCompilation Build(string name, string text, MetadataReference[] dependencies, bool markers = true)
        {
            var input = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(text, path: name + ".cs")],
                framework, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));
            input = input.AddReferences(dependencies);
            Compilation result = input;
            ImmutableArray<Diagnostic> generated = [];
            if (markers)
                CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(input,
                    out result, out generated);
            var errors = result.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated);
            if (errors.Any()) throw new Exception(string.Join(", ", errors));
            return (CSharpCompilation)result;
        }

        static PortableExecutableReference Emit(CSharpCompilation source, bool metadataOnly = false)
        {
            using var stream = new MemoryStream();
            var result = source.Emit(stream, options: new Microsoft.CodeAnalysis.Emit.EmitOptions(
                metadataOnly: metadataOnly, includePrivateMembers: !metadataOnly));
            if (!result.Success) throw new Exception(string.Join(", ", result.Diagnostics));
            return MetadataReference.CreateFromImage(stream.ToArray());
        }

        async Task Check(MetadataReference reference, string declaration, params string[] expected)
        {
            var consumer = Compile("Client", declaration, reference: reference);
            var diagnostics = await consumer.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (!diagnostics.Select(d => d.Id).Order().SequenceEqual(expected) ||
                diagnostics.Any(d => d.Location.SourceTree?.FilePath != "Client.cs" ||
                    d.Id != "PURE004" && d.Location.SourceTree.GetText().ToString(d.Location.SourceSpan) != "Cost.Price(1)"))
                throw new Exception($"Reference case {passed + 1} {declaration}: expected {string.Join(", ", expected)}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
