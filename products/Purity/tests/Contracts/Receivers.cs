using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Receivers
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var extra = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Linq.dll" or "System.Collections.Immutable.dll" or "System.Collections.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        var baseline = CSharpCompilation.Create("Receivers", references: framework.Concat(extra),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        const string effect = "PURE001", risk = "PURE002", unknown = "PURE003";
        int passed = 0;
        const string ledger = """
            sealed class Ledger
            {
                public readonly int Price;
                public int Units { get; }
                public int Draft;
                public int Amount() => Price * Units;
            }
            """;
        await Check("only the accessed storage", ledger.Replace("public int Amount()", "[Pure] public int Amount()"));
        await Check("getter reads the same projection", ledger.Replace("public int Amount()", "[Pure] public int Amount"));
        await Check("call receiver with guard", ledger + """
            class Client { [Pure] static int Read(Ledger x) => x is null ? 0 : x.Amount(); }
            """);
        await Check("unguarded receiver", ledger + """
            class Client { [Pure] static int Read(Ledger x) => x.Amount(); }
            """, risk, "x.Amount()");
        await Check("class parameter storage", ledger + """
            class Client { [Pure] static int Read(Ledger x) => x is null ? 0 : x.Price * x.Units; }
            """);
        await Check("class parameter property with no guard", ledger + """
            class Client { [Pure] static int Read(Ledger x) => x.Units; }
            """, risk, "x.Units");
        await Check("class parameter field with no guard", ledger + """
            class Client { [Pure] static int Read(Ledger x) => x.Price; }
            """, risk, "x.Price");
        await Check("class parameter getter still executed", ledger.Replace("{ get; }", "=> Environment.TickCount;") + """
            class Client { [Pure] static int Read(Ledger x) => x is null ? 0 : x.Units; }
            """, effect, "Environment.TickCount");
        await Check("sealed class parameter with init", ledger.Replace("get;", "get; init;") + """
            class Client { [Pure] static int Read(Ledger x) => x.Units; }
            """, unknown);
        await Check("class parameter opt-out", "[Mutable] " + ledger + """
            class Client { [Pure] static int Read(Ledger x) => x.Price; }
            """, unknown);
        await Check("class parameter mutable backing store", ledger.Replace("readonly ", "") + """
            class Client { [Pure] static int Read(Ledger x) => x.Price; }
            """, unknown);
        await Check("class parameter projection budget", """
            sealed class Data {
            """ + string.Concat(Enumerable.Range(0, 4100).Select(i => $"public int F{i};")) + """
            public int Code { get; } }
            static class Client { [Pure] static int Read(Data d) => d is null ? 0 : d.Code; }
            """, unknown);
        await Check("nested nonvirtual call", ledger.Replace("public int Draft;", """
            public int Draft;
            [Pure] public int Invoice(int tax) => this.Amount() + tax;
            """));
        await Check("computed getter on this", ledger.Replace("public int Amount() => Price * Units;",
            "int Total => Price * Units; [Pure] int Read() => Total;"));
        await Check("shadowed local", ledger.Replace("public int Amount() => Price * Units;",
            "[Pure] int Read(int Price) => this.Price + Price;"));
        await Check("empty field type test", """
            sealed record Label { public string Text { get; } [Pure] public bool Empty() => Text is null; }
            """);

        // StructureNode.Group.OriginalPosition, retaining the inherited type and unrelated cache.
        const string position = """
            abstract record Node;
            sealed record Group : Node
            {
                private object cache;
                private readonly ImmutableArray<int> selectedPositions;
                [Pure] internal int OriginalPosition(int slot) => selectedPositions.IsDefault ? slot : selectedPositions[slot];
            }
            """;
        await Check("position has no index guard", position, risk, "selectedPositions[slot]");
        await Check("position with both guards", position.Replace("selectedPositions.IsDefault ? slot",
            "selectedPositions.IsDefault || slot < 0 || slot >= selectedPositions.Length ? slot"));
        await Check("position on an unrelated field", position.Replace("private object cache;",
            "private readonly ImmutableArray<int> other;").Replace("selectedPositions.IsDefault", "other.IsDefault"),
            risk, "selectedPositions");
        const string window = """
            sealed class Window { public ImmutableArray<int> Data { get; } }
            static class Rules
            {
                [Pure] static int Count(Window a, Window b) =>
                    a is null || b is null || a.Data.IsDefault ? 0 : a.Data.Length;
            }
            """;
        await Check("direct sequence property", window);
        await Check("another instance of the same class", window.Replace("a.Data.Length", "b.Data.Length"),
            risk, "b.Data");
        await Check("parameter reassignment loses the guard", """
            sealed class Window { public ImmutableArray<int> Data { get; } }
            static class Rules
            {
                [Pure] static int Count(Window a, Window b)
                {
                    if (a is null || a.Data.IsDefault) return 0;
                    a = b;
                    return a.Data.Length;
                }
            }
            """, unknown);
        await Check("mutable property can replace storage", window.Replace("get;", "get; set;"), unknown);
        await Check("computed collection still needs a local", window.Replace("{ get; }", "=> default;"), unknown);
        await Check("position with mutable field", position.Replace("readonly ", ""), unknown);
        await Check("position with mutable elements", position.Replace("ImmutableArray<int>", "ImmutableArray<int[]>")
            .Replace("selectedPositions[slot]", "selectedPositions[slot][0]"), unknown);
        await Check("position with clock", position.Replace(" ? slot", " ? Environment.TickCount"), effect, "Environment.TickCount");
        await Check("base type initialization", position.Replace("abstract record Node;",
            "abstract record Node { static Node() { State.Value++; } }"), unknown);
        await Check("inherited storage", """
            class Base { protected readonly int Rate; }
            sealed class Price : Base { [Pure] int Read() => Rate; }
            """, unknown);
        await Check("overridable receiver", """
            class Price { readonly int Rate; [Pure] public virtual int Read() => Rate; }
            """, unknown);
        await Check("base override can hide a getter", """
            abstract class Base { public abstract int Rate { get; } }
            sealed class Price : Base { public override int Rate => State.Value; [Pure] int Read() => Rate; }
            """, effect);
        await Check("virtual dispatch from client", """
            class Base { public virtual int Get() => 1; }
            sealed class Other : Base { public override int Get() => Environment.TickCount; }
            static class Client { [Pure] static int Read(Base x) => x is null ? 0 : x.Get(); }
            """, unknown);
        await Check("sealed override remains a virtual edge", """
            class Base { public virtual int Get() => 1; }
            sealed class Other : Base { public override int Get() => 2; }
            static class Client { [Pure] static int Read(Other x) => x is null ? 0 : x.Get(); }
            """, unknown);
        await Check("direct mutable read", ledger.Replace("public int Amount() => Price * Units;",
            "[Pure] int Read() => Price + Draft;"), unknown);
        await Check("unused state is still mutable at another edge", ledger + """
            static class Client { [Pure] static int Read(Ledger x) => x.Amount() + x.Draft; }
            """, unknown);
        await Check("outer clock remains visible", ledger.Replace("public int Amount()", "public int Amount(int extra)") + """
            static class Client { [Pure] static int Read(Ledger x) => x.Amount(Environment.TickCount); }
            """, effect, "Environment.TickCount");
        await Check("helper clock remains visible", ledger.Replace("Price * Units", "Price * Environment.TickCount") + """
            static class Client { [Pure] static int Read(Ledger x) => x.Amount(); }
            """, effect, "Environment.TickCount");
        await Check("impure helper remains a boundary", ledger.Replace("public int Amount()", "[Impure] public int Amount()") + """
            static class Client { [Pure] static int Read(Ledger x) => x.Amount(); }
            """, effect, "x.Amount()");
        await Check("impure property remains a boundary", ledger.Replace("public int Units", "[Impure] public int Units")
            .Replace("public int Amount()", "[Pure] public int Amount()"), effect, "Units");
        await Check("synchronized accessor", ledger.Replace("get;", "[MethodImpl(MethodImplOptions.Synchronized)] get;")
            .Replace("public int Amount()", "[Pure] public int Amount()"), unknown);
        await Check("synchronized helper", ledger.Replace("public int Amount()", "[MethodImpl(MethodImplOptions.Synchronized)] public int Amount()") + """
            static class Client { [Pure] static int Read(Ledger x) => x.Amount(); }
            """, unknown);
        await Check("init-only property still needs opt-in", ledger.Replace("get;", "get; init;")
            .Replace("public int Amount()", "[Pure] public int Amount()"), unknown);
        await Check("immutable marker with mutable storage", "[Immutable] " +
            ledger.Replace("public int Amount()", "[Pure] public int Amount()"), unknown);
        await Check("explicit mutable opt-out", "[Mutable] " +
            ledger.Replace("public int Amount()", "[Pure] public int Amount()"), unknown);
        await Check("explicit layout alias", """
            [StructLayout(LayoutKind.Explicit)]
            sealed class Data
            {
                [FieldOffset(0)] readonly int ReadOnly;
                [FieldOffset(0)] int Mutable;
                [Pure] int Read() => ReadOnly;
            }
            """, unknown);
        await Check("passing this", """
            sealed class Data
            {
                readonly int Current;
                static int Ignore(Data other) => 0;
                [Pure] int Read() => Current + Ignore(this);
            }
            """, unknown);
        await Check("no return of unverified receiver", """
            sealed class Data { readonly int Current; [Pure] Data Read() => this; }
            """, unknown);
        await Check("receiver as argument to its own method", """
            sealed class Data { readonly int Current; int Next(Data other) => Current; [Pure] int Read() => Next(this); }
            """, unknown);
        await Check("capture inside a query", """
            sealed class Data
            {
                readonly int Limit;
                [Pure] bool Read(ImmutableArray<int> xs) => !xs.IsDefault && xs.Any(n => n > Limit);
            }
            """, unknown);
        await Check("recursive edge", """
            sealed class Data { readonly int Current; [Pure] int Read() => Current + Read(); }
            """, unknown);
        Console.WriteLine($"PASS Purity receiver projections ({passed} cases)");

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
            var input = baseline.AddSyntaxTrees(CSharpSyntaxTree.ParseText(code, path: "Receivers.cs"));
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
