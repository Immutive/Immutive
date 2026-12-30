using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

// Trusted inputs only. The selected package runs as an analyzer, and the
// intact extracts run in memory to compare values and observable calls.
if (args.Length < 2) throw new ArgumentException("Supply the Immutive checkout and one or more local packages.");
const string sv = "StructuralView/src/StructuralView/Engine/";
const string vc = "ValueCollections/src/Immutive.ValueCollections/";
var options = new CSharpParseOptions(LanguageVersion.CSharp14, preprocessorSymbols: ["NET6_0_OR_GREATER"]);
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(f => Path.GetDirectoryName(f) == Path.TrimEndingDirectorySeparator(RuntimeEnvironment.GetRuntimeDirectory()))
    .Select(f => MetadataReference.CreateFromFile(f)).ToArray();
string Read(string path) => File.ReadAllText(Path.Combine(args[0], "products", path));
string Method(string path, string name, int count) =>
    CSharpSyntaxTree.ParseText(Read(path), options).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
        .Single(m => m.Identifier.ValueText == name && m.ParameterList.Parameters.Count == count).ToString();
var model = Read(sv + "FieldReference.cs");
var encoding = Read(sv + "FieldPathEncoding.cs");
var compatibility = Read(vc + "Compatibility.cs");
var sample = $$"""
    global using System;
    global using System.Collections.Generic;
    global using System.Linq;
    using static Immutive.StructuralView.Engine.FieldPathEncoding;
    using Immutive.StructuralView.Engine;
    using Immutive.ValueCollections;
    [assembly: Immutive.Purity.PureByDefault]

    static class CatalogPlan<TSource>
    {
        {{Method(sv + "CatalogPlan.cs", "NamespacePrefix", 1)}}
        {{Method(sv + "CatalogPlan.cs", "Qualify", 1)}}
        static string Prefix(string value) => "catalog:" + Encode(value) + "/";
        internal static string Boundary(FieldReference value) =>
            Prefix(value.CatalogId.Value) + value.FieldId.Value;
    }

    static class OrderedMap<TKey, TValue> where TKey : notnull
    {
        {{Method(vc + "OrderedMap.cs", "GetInitialCapacity", 1)}}
        internal static int Capacity(bool found, int count) => found ? count : 0;
        internal static int Boundary(IEnumerable<KeyValuePair<TKey,TValue>> source)
        {
            if (source is IReadOnlyCollection<KeyValuePair<TKey,TValue>> collection)
                return Capacity(true, collection.Count);
            bool found = CollectionCompatibility.TryGetCount(source, out int count);
            return Capacity(found, count);
        }
        internal static int Enumerate(IEnumerable<KeyValuePair<TKey,TValue>> source) => source.Count();
    }

    public static class Inputs
    {
        public static string Text(string? id, bool narrow)
        {
            FieldReference field = id is null ? null! : new(new(id), new("local"));
            return narrow ? CatalogPlan<int>.Boundary(field) : CatalogPlan<int>.Qualify(field);
        }
        public static int Map(IEnumerable<KeyValuePair<int,int>> values, int mode) =>
            mode == 0 ? OrderedMap<int,int>.GetInitialCapacity(values) :
            mode == 1 ? OrderedMap<int,int>.Boundary(values) : OrderedMap<int,int>.Enumerate(values);
        public static int Decide(bool found, int count) => OrderedMap<int,int>.Capacity(found, count);
    }
    """;
foreach (var package in args.Skip(1))
{
    using var archive = ZipFile.OpenRead(package);
    using var source = archive.GetEntry("analyzers/dotnet/cs/Immutive.Purity.Analyzers.dll")!.Open();
    using var bytes = new MemoryStream();
    source.CopyTo(bytes);
    var assembly = Assembly.Load(bytes.ToArray());
    var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(assembly.GetType("Immutive.Purity.PurityAnalyzer", true)!)!;
    var marker = (IIncrementalGenerator)Activator.CreateInstance(assembly.GetType("Immutive.Purity.MarkerGenerator", true)!)!;
    Console.WriteLine(version);
    const string property = "public string Value { get; }";
    var mutable = model.Replace(property, "public string Value { get; set; }");
    // Explicit readonly storage isolates the getter from the mutable-field test.
    var clock = model.Replace("Value = value;", "stored = value;").Replace(property,
        "private readonly string stored; public string Value { get { _ = Environment.TickCount; return stored; } }");
    if (mutable == model || clock == model) throw new InvalidOperationException("Review changed identifier storage.");
    var baseline = version.Split('+')[0] switch
    {
        "1.0.0-beta.4" => "PURE003",
        "1.0.0-beta.5" => "PURE002",
        _ => throw new InvalidOperationException("Review the expected behavior for this package.")
    };
    var original = await Check("original", model, false, baseline);
    await Check("opt-in", model, true, "PURE002");
    await Check("settable", mutable, true, "PURE003");
    await Check("clock getter", clock, true, "PURE001");
    await Check("restored", model, true, "PURE002");
    await Check("remove opt-in", model, false, baseline);

    using var stream = new MemoryStream();
    var emitted = original.Emit(stream);
    if (!emitted.Success) throw new InvalidOperationException(string.Join("\n", emitted.Diagnostics));
    Cases.Run(Assembly.Load(stream.ToArray()).GetType("Inputs", true)!);

    async Task<Compilation> Check(string label, string data, bool optIn, string expected)
    {
        SyntaxTree Parse(string text, string file) => CSharpSyntaxTree.ParseText(text, options, file);
        var tests = Parse(sample, "Tests.cs");
        var policy = Parse(optIn ? "[assembly: Immutive.Immutability.ImmutableByDefault]" : "", "Policy.cs");
        var compilation = CSharpCompilation.Create("Cases", [tests, policy, Parse(data, "FieldReference.cs"),
            Parse(encoding, "FieldPathEncoding.cs"), Parse(compatibility, "Compatibility.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create([marker.AsSourceGenerator(),
            new Immutive.Immutability.MarkerGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var bound, out var generated);
        var errors = bound.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated).ToArray();
        if (errors.Length != 0) throw new InvalidOperationException(string.Join("\n", errors));
        var diagnostics = await bound.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
        if (diagnostics.Any(d => d.Id is not ("PURE001" or "PURE002" or "PURE003")))
            throw new InvalidOperationException(string.Join("\n", diagnostics));
        void Expect(string owner, string method, string id)
        {
            var body = tests.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(t => t.Identifier.Text == owner).Members.OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.Text == method);
            var hits = diagnostics.Where(d => d.Location.SourceTree == tests && body.Span.Contains(d.Location.SourceSpan)).ToArray();
            if (hits.Length != (id == "clean" ? 0 : 1) || hits.Any(d => d.Id != id))
                throw new InvalidOperationException($"{label} {owner}.{method} expected {id}, saw {string.Join("\n", hits)}");
        }
        Expect("CatalogPlan", "NamespacePrefix", expected);
        // Qualify forwards a whole CatalogId to NamespacePrefix. Boundary reads
        // the string itself before calling Prefix. The opt-in checks the whole graph.
        var forwarding = optIn ? expected : "PURE003";
        Expect("CatalogPlan", "Qualify", forwarding);
        Expect("CatalogPlan", "Boundary", expected);
        Expect("CatalogPlan", "Prefix", "PURE002");
        Expect("OrderedMap", "GetInitialCapacity", "PURE003");
        Expect("OrderedMap", "Boundary", "PURE003");
        Expect("OrderedMap", "Capacity", "clean");
        Expect("OrderedMap", "Enumerate", "PURE003");
        Console.WriteLine($"PASS {label} NamespacePrefix + Boundary {expected}, Qualify {forwarding}, Prefix PURE002, Capacity clean, source/adapter/enumeration PURE003");
        return bound;
    }
}
