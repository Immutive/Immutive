using Immutive.Immutability;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Research;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

internal static class Program
{
    private static readonly CSharpParseOptions Parse = new(LanguageVersion.CSharp14);
    private static readonly MetadataReference[] References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetDirectoryName(path) == Path.GetDirectoryName(typeof(object).Assembly.Location))
            .Select(path => MetadataReference.CreateFromFile(path)).ToArray();
    private static readonly string[] RuntimeFiles = Assembly.GetExecutingAssembly().GetManifestResourceNames()
        .Where(n => n.StartsWith("Runtime.", StringComparison.Ordinal)).ToArray();

    private static string Source(string name)
    {
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    private static CSharpCompilation Compilation(string source, MetadataReference? external = null)
    {
        var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText(source, Parse, "User.cs") };
        if (external is null)
            trees.AddRange(RuntimeFiles.Select(n => CSharpSyntaxTree.ParseText(Source(n), Parse, n)));
        return CSharpCompilation.Create(external is null ? "Library" : "Consumer", trees,
            external is null ? References : [..References, external],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release,
                nullableContextOptions: NullableContextOptions.Enable, concurrentBuild: false, deterministic: true));
    }

    private static (Compilation Result, Diagnostic[] Diagnostics, int Bytes) Generate(CSharpCompilation input)
    {
        var driver = CSharpGeneratorDriver.Create([new InternGenerator().AsSourceGenerator()], parseOptions: Parse)
            .RunGeneratorsAndUpdateCompilation(input, out var result, out var diagnostics);
        int bytes = driver.GetRunResult().GeneratedTrees.Sum(t => Encoding.UTF8.GetByteCount(t.GetText().ToString()));
        return (result, diagnostics.ToArray(), bytes);
    }

    private static byte[] Emit(Compilation output)
    {
        using var stream = new MemoryStream();
        var result = output.Emit(stream);
        if (!result.Success) throw new Exception(string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static void Require(bool pass, string message)
    {
        if (!pass) throw new InvalidOperationException(message);
    }

    private static void Expect(string name, string input, string id, string reason,
        MetadataReference? external = null, bool suppress = false)
    {
        var compilation = Compilation("using Interning;\n" + input, external);
        if (name == "Assumed")
        {
            CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator()], parseOptions: Parse)
                .RunGeneratorsAndUpdateCompilation(compilation, out var marked, out _);
            compilation = (CSharpCompilation)marked;
        }
        if (suppress)
            compilation = compilation.WithOptions(compilation.Options.WithSpecificDiagnosticOptions(
                new Dictionary<string, ReportDiagnostic> { ["IMM001"] = ReportDiagnostic.Suppress }));
        var (_, diagnostics, bytes) = Generate(compilation);
        Require(bytes == 0 && diagnostics.All(d => d.Severity == DiagnosticSeverity.Error) &&
            diagnostics.Any(d => d.Id == id && d.GetMessage().Contains(reason, StringComparison.Ordinal)),
            $"{name} {bytes} B {string.Join<Diagnostic>("\n", diagnostics)}");
        Console.WriteLine($"PASS {name} {id} {reason}");
    }

    private static void RejectUnsafe()
    {
        const string record = "[Internable] public sealed partial record R";
        Expect("Array", record + "(int[] Items);", "POC103", "IMM001");
        Expect("Unknown", record + "(object Items);", "POC103", "IMM002");
        Expect("ClosedGeneric", record + "(System.Collections.Immutable.ImmutableArray<int[]> Items);",
            "POC103", "IMM001");
        Expect("ChildMutable", record + "(C Child); [Interned] public sealed partial class C { public int[] Values { get; } }",
            "POC103", "R.Child.Values");
        Expect("ForcedUnknown", "[Interned] public sealed partial class R { public object Item { get; } }",
            "POC103", "IMM002");
        Expect("SuppressedImm", record + "(byte[] Items);", "POC103", "IMM001", suppress: true);
        Expect("Assumed", """
            [Immutive.Immutability.AssumeImmutable] public sealed class Alias { public int[] Data = []; }
            [Internable] public sealed partial record R(Alias Items);
            """, "POC102", "Unsupported positional");
        Expect("UnknownGetter", "[Interned] public sealed partial class R { public int Data => System.Environment.TickCount; }",
            "POC102", "get-only");
        Expect("UnsupportedScalar", record + "(System.DateTime Timestamp);", "POC102", "Unsupported positional");
        Expect("Hidden", record + "(int Value) { private readonly string code = System.Guid.NewGuid().ToString(); }",
            "POC102", "extra state");
        Expect("SideEffectCtor", record + "(int Value) { public R() : this(0) { System.Console.WriteLine(1); } }",
            "POC102", "constructors");
        Expect("MultipleCtors", record + "(int Value) { public R(string x) : this(x.Length) {} }",
            "POC102", "constructors");
        Expect("NameConflict", record + "(int Value) { public static R CreateInterned(int v) => new(v); }",
            "POC102", "already in use");
        Expect("RecordTypeName", "[Internable] public sealed partial record CreateInterned(int Value);",
            "POC102", "already in use");
        Expect("ForcedTypeName", "[Interned] public sealed partial class With { public int Value { get; } }",
            "POC102", "already in use");
        Expect("FactoryBranch", record + "(int Value) { [InterningFactory] public static R Create(int v) " +
            "{ if (v < 0) throw new System.Exception(); return new(v); } }", "POC102", "Unsupported factory");
        Expect("NamedReorder", record + "(int A, int B) { [InterningFactory] public static R Create(int x, int y) " +
            "=> new(B: y, A: x); }", "POC102", "Unsupported factory");
        Expect("Initializer", record + "(int A) { [InterningFactory] public static R Create(int x) " +
            "=> new(x) { A = 0 }; }", "POC102", "Unsupported factory");
        Expect("Cycle", record + "(R Child);", "POC102", "Cyclic");
        string diamond = "[Internable] public sealed partial record R0(int N);" + string.Concat(Enumerable.Range(1, 12)
            .Select(i => $"[Internable] public sealed partial record R{i}(R{i-1} L, R{i-1} R);"));
        Expect("ExpandedGraph", diamond, "POC102", "4096 expanded visits");
        Expect("UnselectedCreate", record + "(int Value) { public static R Create(int v) => new(v); }",
            "POC102", "explicit [InterningFactory]");
        Expect("ForcedRecord", "[Interned] public sealed partial record R(int Value);", "POC102", "Record copies");
        Expect("ForcedOwnCtor", "[Interned] public sealed partial class R { private R() {} public int Value { get; } }",
            "POC102", "get-only");
        Expect("ForcedInit", "[Interned] public sealed partial class R { public int Value { get; init; } }",
            "POC102", "get-only");
        Expect("Both", "[Interned] " + record + "(int Value);", "POC102", "exactly one");
    }

    private static void CompilerErrors(string name, string source, MetadataReference? external, params string[] ids)
    {
        var diagnostics = Compilation(source, external).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
        Require(ids.All(id => diagnostics.Any(d => d.Id == id)), name + " " + string.Join("\n", diagnostics));
        Console.WriteLine($"PASS {name} {string.Join(",", ids)}");
    }

    private static void Boundary()
    {
        var generated = Generate(Compilation(Source("Model.cs")));
        Require(generated.Diagnostics.Length == 0, string.Join<Diagnostic>("\n", generated.Diagnostics));
        var image = Emit(generated.Result);
        var library = MetadataReference.CreateFromImage(image);
        const string header = "using Demo; using Interning; public static class Use { ";
        Emit(Compilation(header + """
            public static bool Run()
            {
                var c = InterningContext.CreateStrong();
                var x = Tag.CreateInterned(c, " x ", 1);
                var y = Theme.Create(c, "x", 1);
                return object.ReferenceEquals(x, c.Intern(Tag.Create("x", 1))) &&
                    object.ReferenceEquals(y, y.With(c, rank: 1));
            } }
            """, library));
        Console.WriteLine("PASS ExternalConsumer");
        CompilerErrors("PrivateConstructor", header + "static Theme Bypass() => new Theme(\"x\", 1); }", library, "CS1729");
        CompilerErrors("PrivateKey", header + "static Tag.__Key Bypass() => default; }", library, "CS0122");
        CompilerErrors("NoExternalHook", header + "static object Bypass(InterningContext c) => c.GetOrAdd<Tag, int>(0); }",
            library, "CS1061");
        CompilerErrors("GenericNew", header + "static T Make<T>() where T : new() => new(); static Theme Leak() => Make<Theme>(); }",
            library, "CS0310");
        CompilerErrors("NoInit", header + "static void Leak(Theme t) { t.Name = \"x\"; } }", library, "CS0200");
        CompilerErrors("NoWith", header + "static Theme Copy(Theme t) => t with {}; }", library, "CS8858");
        Expect("ExternalRuntime", "[Internable] public sealed partial record R(int A);", "POC100", "internal", library);
        CompilerErrors("GeneratorMissing", "using Interning; [Internable] public sealed partial record R(int A) " +
            "{ public static R F(InterningContext c) => R.CreateInterned(c, 1); }", null, "CS0117");

        // Counterexamples deliberately compiled without any analyzer or generator.
        const string escapes = """
            using Interning;
            [Interned] public sealed partial record Escape(int N)
            {
                public static Escape Copy(Escape e) => e with { N = e.N };
            }
            [Interned] public sealed partial class Bare
            {
                public static Bare Build() => new();
            }
            public sealed class Untrusted(int[] items) : IInternable<Untrusted>
            {
                public int[] Items => items;
                public static Untrusted Normalize(InterningContext c, Untrusted u) => u;
            }
            """;
        Emit(Compilation(escapes));
        Console.WriteLine("PASS Counterexample_AnalyzerAbsent_RecordCopy_ImplicitCtor_ManualAdapter");
        var model = Assembly.Load(image).GetType("Demo.Theme")!;
        var bypass = Activator.CreateInstance(model, BindingFlags.NonPublic | BindingFlags.Instance, null, ["x", 1], null);
        var regular = model.GetMethod("Create", [typeof(string), typeof(int)])!.Invoke(null, ["x", 1]);
        Require(!ReferenceEquals(regular, bypass), "reflection is outside the guarantee");
        Console.WriteLine("PASS Counterexample_Reflection");
    }

    private static void OrdinaryWarnings()
    {
        var input = Compilation("""
            using Immutive.Immutability;
            [Immutable] public sealed record Bad(int[] Mutable);
            [Immutable] public sealed record Uncertain(object Unknown);
            """);
        CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator()], parseOptions: Parse)
            .RunGeneratorsAndUpdateCompilation(input, out var marked, out _);
        var diagnostics = marked.WithAnalyzers([new ImmutabilityAnalyzer()]).GetAnalyzerDiagnosticsAsync()
            .GetAwaiter().GetResult();
        Require(diagnostics.All(d => d.Severity == DiagnosticSeverity.Warning) &&
            diagnostics.Select(d => d.Id).Order().SequenceEqual(["IMM001", "IMM002"]), "Ordinary warnings changed.");
        var mixed = Compilation("""
            using Immutive.Immutability;
            using Interning;
            namespace Legacy { [Immutable] public sealed record Settings(int[] Mutable); }
            namespace New { [Internable] public sealed partial record Settings(int Width); }
            """);
        CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator(), new InternGenerator().AsSourceGenerator()],
            parseOptions: Parse).RunGeneratorsAndUpdateCompilation(mixed, out var combined, out var generatorDiagnostics);
        Require(generatorDiagnostics.Length == 0, string.Join(Environment.NewLine, generatorDiagnostics));
        Emit(combined);
        var legacy = combined.WithAnalyzers([new ImmutabilityAnalyzer()]).GetAnalyzerDiagnosticsAsync()
            .GetAwaiter().GetResult();
        Require(legacy is [{ Id: "IMM001", Severity: DiagnosticSeverity.Warning }], "Mixed IMM001 severity");
        Console.WriteLine("PASS OrdinaryWarnings IMM001 IMM002 and independent same-name sibling");
    }

    private sealed class Peer : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, (output, _) => output.AddSource("Peer.g.cs", """
                namespace Demo;
                partial class Theme
                {
                    public int[] Mutable { get; } = [];
                    public static Theme Bypass() => new("bypass", 0);
                }
                """));
    }

    private static void CheckFinalShape()
    {
        var input = Compilation(Source("Model.cs"));
        var generated = Generate(input);
        static Diagnostic[] Analyze(Compilation c) => c.WithAnalyzers([new ShapeAnalyzer()])
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult().ToArray();
        Require(Analyze(generated.Result).Length == 0, "Valid generated model");
        CSharpGeneratorDriver.Create([new Peer().AsSourceGenerator(), new InternGenerator().AsSourceGenerator()],
            parseOptions: Parse).RunGeneratorsAndUpdateCompilation(input, out var mixed, out var diagnostics);
        Require(diagnostics.Length == 0, "Same-pass output must not be visible to generators.");
        Emit(mixed);
        Require(Analyze(mixed) is [{ Id: "POC104", Severity: DiagnosticSeverity.Error }], "Extra partial undetected");
        var suppressed = mixed.WithOptions(mixed.Options.WithSpecificDiagnosticOptions(
            new Dictionary<string, ReportDiagnostic> { ["POC104"] = ReportDiagnostic.Suppress }));
        Require(Analyze(suppressed).Length == 0, "Suppression probe");
        Emit(suppressed);
        Console.WriteLine("PASS Counterexample_PeerHiddenPartial_POC104_Suppressed");
    }

    private static void Run()
    {
        var (result, diagnostics, _) = Generate(Compilation(Source("Model.cs") + Environment.NewLine + Execution.Cases));
        Require(diagnostics.Length == 0, string.Join<Diagnostic>("\n", diagnostics));
        Assembly.Load(Emit(result)).GetType("Demo.Probes")!.GetMethod("Run")!.Invoke(null, null);
    }

    private static void Main(string[] args)
    {
        if (args is ["--measure"]) { Measure(); return; }
        RejectUnsafe();
        OrdinaryWarnings();
        CheckFinalShape();
        Run();
        Boundary();
    }

    private static void Measure()
    {
        const int count = 20;
        var source = "using Interning; namespace Load;\n" + string.Join("\n", Enumerable.Range(0, count)
            .Select(i => $"[Internable] public sealed partial record R{i}(string Name, int Rank);"));
        Console.WriteLine("pair,position,generator,models,source_utf8,dll_bytes,il_bytes,driver_ms,total_ms,allocated_bytes");
        for (int pair = -2; pair < 8; ++pair)
        for (int pos = 0; pos < 2; ++pos)
        {
            bool use = (pair & 1) == pos;
            long allocation = GC.GetTotalAllocatedBytes(true);
            long start = Stopwatch.GetTimestamp();
            var input = Compilation(source);
            long parsed = Stopwatch.GetTimestamp();
            var (output, errors, bytes) = use ? Generate(input) : (input, Array.Empty<Diagnostic>(), 0);
            long generated = Stopwatch.GetTimestamp();
            Require(errors.Length == 0 && (!use || bytes > 0), "failed generation");
            var dll = Emit(output);
            double total = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            allocation = GC.GetTotalAllocatedBytes(true) - allocation;
            using var pe = new PEReader(new MemoryStream(dll));
            var metadata = pe.GetMetadataReader();
            int il = metadata.MethodDefinitions.Select(h => metadata.GetMethodDefinition(h).RelativeVirtualAddress)
                .Where(rva => rva != 0).Sum(rva => pe.GetMethodBody(rva).GetILBytes()!.Length);
            var driver = use ? Stopwatch.GetElapsedTime(parsed, generated).TotalMilliseconds : 0;
            if (pair >= 0) Console.WriteLine(FormattableString.Invariant(
                $"{pair},{pos},{use},{count},{bytes},{dll.Length},{il},{driver:F3},{total:F3},{allocation}"));
        }
    }
}
