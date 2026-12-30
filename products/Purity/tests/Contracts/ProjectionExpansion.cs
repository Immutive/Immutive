using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class ProjectionExpansion
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var extra = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Linq.dll" or "System.Collections.Immutable.dll" or "System.Collections.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        var baseline = CSharpCompilation.Create("ProjectionExpansion", references: framework.Concat(extra),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        const string effect = "PURE001", risk = "PURE002", unknown = "PURE003";
        int passed = 0;
        const string message = """
            abstract record Message<T>
            {
                internal abstract string Display(object context);
                public sealed record Text : Message<T>
                {
                    public string Data { get; }
                    public T Extra { get; set; }
                    [Pure] internal override string Display(object context) => Data;
                }
            }
            """;
        await Check("generic owner with an independent slot", message);
        await Check("generic owner still checks the expression",
            message.Replace("=> Data;", "=> Environment.TickCount == 0 ? Data : null;"), effect);
        await Check("generic owner cannot project a writable slot",
            message.Replace("Data { get; }", "Data { get; set; }"), unknown);
        await Check("generic owner cannot project an opaque T",
            message.Replace("=> Data;", "=> Extra.ToString();"), unknown);
        await Check("generic owner cannot project its own helper",
            message.Replace("=> Data;", "=> Get(); string Get() => Data;"), unknown);
        await Check("generic owner with static dependence", message.Replace("public string Data",
            "public static readonly int Stamp = Environment.TickCount; public string Data"), unknown);

        const string source = """
            abstract record Node { }
            sealed record Code : Node
            {
                public string Text { get; }
                public int Revision { get; set; }
                public static readonly int Width = Limits.Size + 1;
            }
            static class Limits { public static int Size { get; } = 2; }
            sealed record Field { public Code Code { get; } }
            static class Store
            {
                static string Label(Code code) => code is null ? "" : code.Text;
                static string View(Field f) => f is null ? "" : Label(f.Code);
                [Pure] static string Render(Field field) => View(field);
            }
            """;
        await Check("complete scalar projection across calls", source);
        await Check("callee still checks null", source.Replace("code is null ? \"\" : ", ""), risk);
        await Check("relay rejects mutable slot", source.Replace("code.Text", "code.Revision == 0 ? code.Text : null"), unknown);
        await Check("relay rejects writable intermediate", source.Replace("Code { get; }", "Code { get; set; }"), unknown);
        await Check("relay rejects unsafe static dependency", source.Replace("= 2;", "= Environment.TickCount;"), unknown);
        await Check("relay rejects unsafe base", source.Replace("record Node {", "record Node { static Node() { State.Value++; }"), unknown);
        await Check("relay checks the helper body", source.Replace("code.Text", "Environment.TickCount == 0 ? code.Text : null"),
            effect, "Environment.TickCount");
        await Check("relay rejects recursion", source.Replace("code.Text", "Label(code)"), unknown);
        await Check("relay respects impure marker", source.Replace("static string Label", "[Impure] static string Label"), effect);
        await Check("relay still checks every use", source.Replace("Label(f.Code);",
            "Label(f.Code) + f.Code.Revision;"), unknown);
        await Check("relay rejects conversion",
            source.Replace("Label(f.Code)", "Label((Code)(object)f.Code)"), unknown);

        const string compare = """
            abstract record Part;
            sealed record Item : Part
            {
                public string Code { get; }
                [Pure] public bool Match(Item other) =>
                    other is not null && StringComparer.Ordinal.Equals(Code, other.Code);
            }
            """;
        await Check("same ordinal singleton on two independent slots", compare);
        await Check("ordinal ignore case", compare.Replace(".Ordinal.", ".OrdinalIgnoreCase."));
        await Check("culture dependent", compare.Replace(".Ordinal.", ".CurrentCulture."), unknown);
        await Check("other argument read", compare.Replace("other.Code", "Environment.TickCount == 0 ? other.Code : null"),
            effect, "Environment.TickCount");
        await Check("ordinal hash not accepted", compare.Replace("StringComparer.Ordinal.Equals(Code, other.Code)",
            "StringComparer.Ordinal.GetHashCode(other.Code) != 0"), unknown);
        await Check("custom comparer", compare.Replace("StringComparer.Ordinal", "Provider.Ordinal") + """
            class Provider { public static StringComparer Ordinal => StringComparer.Ordinal; }
            """, unknown);
        await Check("ordinal lookalike", compare + """
            class StringComparer { public static StringComparer Ordinal => new(); public bool Equals(string x,string y) => true; }
            """, unknown);

        const string empty = """
            sealed class Batch<T>
            {
                private readonly ImmutableArray<T> items;
                public System.Collections.Generic.IEqualityComparer<T> Comparer { get; }
                private Batch(ImmutableArray<T> data, System.Collections.Generic.IEqualityComparer<T> comparer)
                {
                    items = data;
                    Comparer = comparer;
                }
                public static Batch<T> Empty { get; } =
                    new(ImmutableArray<T>.Empty, System.Collections.Generic.EqualityComparer<T>.Default);
                [Pure] public static int Price(int amount) => amount * 8;
            }
            """;
        await Check("empty allocation and stored comparer", empty);
        await Check("collection list", empty.Replace("ImmutableArray", "ImmutableList"));
        await Check("collection queue", empty.Replace("ImmutableArray", "ImmutableQueue"));
        await Check("collection set", empty.Replace("ImmutableArray", "ImmutableHashSet"));
        await Check("empty does not trust the comparer", empty.Replace(
            "amount * 8", "Empty.Comparer.GetHashCode(default(T))"), unknown);
        await Check("empty does not authorize reads", empty.Replace("amount * 8", "Empty.items.Length"), unknown);
        await Check("constructor calls the comparer", empty.Replace("items = data;",
            "items = data; comparer.GetHashCode(default(T));"), unknown);
        await Check("constructor runs code", empty.Replace("items = data;", "items = data; State.Value++;"), unknown);
        await Check("instance initialization", empty.Replace("private readonly", "private int i = Environment.TickCount; private readonly"),
            unknown);
        await Check("other partial instance initialization", empty.Replace("sealed class", "sealed partial class") +
            "partial class Batch<T> { int stamp = Environment.TickCount; }", unknown);
        await Check("constructor initializer", empty.Replace("private Batch(", "private Batch() { State.Value++; } private Batch(")
            .Replace("comparer)", "comparer) : this()"), unknown);
        await Check("custom setter", empty.Replace("Comparer { get; }",
            "Comparer { get => null; set => State.Value++; }"), unknown);
        await Check("private finalizer", empty.Replace("private readonly", "~Batch() { State.Value++; } private readonly"), unknown);
        await Check("other static initializer", empty.Replace("private readonly",
            "static readonly int Seed = Environment.TickCount; private readonly"), unknown);
        await Check("custom comparer getter", empty.Replace("System.Collections.Generic.EqualityComparer<T>.Default",
            "Compare<T>.Default") + """
            static class Compare<T> {
                public static System.Collections.Generic.IEqualityComparer<T> Default => null;
            }
            """, unknown);
        await Check("computed argument", empty.Replace("ImmutableArray<T>.Empty", "ImmutableArray.Create<T>(default(T))"), unknown);
        Console.WriteLine($"PASS Purity limited inputs and initialization ({passed} cases)");

        async Task Check(string name, string source, string? expected = null, string? site = null)
        {
            var code = $$"""
                using System;
                using System.Collections.Immutable;
                using System.Linq;
                using System.Runtime.CompilerServices;
                using System.Runtime.InteropServices;
                using Immutive.Purity;
                using Immutive.Immutability;
                {{source}}
                static class State { public static int Value; }
                namespace Immutive.Immutability
                {
                    internal sealed class ImmutableAttribute : Attribute {}
                    internal sealed class MutableAttribute : Attribute {}
                    internal sealed class ImmutableByDefaultAttribute : Attribute {}
                }
                """;
            var input = baseline.AddSyntaxTrees(CSharpSyntaxTree.ParseText(code, path: "ProjectionExpansion.cs"));
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
                input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated).ToArray();
            if (errors.Length != 0) throw new Exception($"{name} compiler or generator error {string.Join(", ", errors.AsEnumerable())}");
            var results = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (results.Length != (expected == null ? 0 : 1) || expected != null && (results[0].Id != expected ||
                site != null && results[0].Location.SourceTree?.GetText().ToString(results[0].Location.SourceSpan) != site))
                throw new Exception($"{name} expected {expected} at {site}, got [{string.Join(", ", results)}]");
            passed++;
        }
    }
}
