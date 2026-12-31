using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Defaults
{
    private const string Effect = "PURE001", Risk = "PURE002", Unknown = "PURE003",
        Invalid = "PURE004", Assumed = "PURE005", Conflict = "PURE006";

    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        int passed = 0;
        const string clock = "class Rules { static int Read() => Environment.TickCount; }";
        // The same analyzer must forget the previous compilation's default.
        await Check("unmarked", clock, enabled: false);
        await Check("assembly opt-in", clock, [(Effect, "Environment.TickCount")]);
        await Check("remove default", clock, enabled: false);
        await Check("explicit opt-in still warns", "[Pure] " + clock, [(Effect, "Environment.TickCount")], enabled: false);
        await Check("opt-in still checks each method once", """
            [Pure] static class Rules
            {
                [Pure] static int Clock() => Environment.TickCount;
                static int At(int[] values) => values[0];
                static int Unit(int n, int d) => n / d;
                static int Increment(int n) => n + 1;
            }
            """, [(Effect, "Environment.TickCount"), (Unknown, "At"), (Risk, "n / d")]);
        await Check("unknown assumption", """
            [assembly: AssumePure(typeof(Math), nameof(Math.Abs), typeof(int))]
            """, [(Invalid, "AssumePure(typeof(Math), nameof(Math.Abs), typeof(int))")]);
        await Check("alias", """
            using Boundary = Immutive.Purity.ImpureAttribute;
            [assembly: Immutive.Purity.PureByDefaultAttribute]
            class Rules
            {
                [Boundary] static int Input() => Environment.TickCount;
                static int Compute() => Input();
            }
            """, [(Effect, "Input()")], enabled: false, strict: true);
        await Check("lookalike assembly marker", """
            [assembly: Other.PureByDefault]
            namespace Other { sealed class PureByDefaultAttribute : Attribute {} }
            """ + clock, enabled: false);
        await Check("lookalike exclusion", """
            namespace Other { sealed class ImpureAttribute : Attribute {} }
            [Other.Impure] static class Rules { [Other.Impure] static int Read() => Environment.TickCount; }
            """, [(Effect, "Environment.TickCount")]);

        const string input = "static class Data { [Impure] public static int Load() => 1; }";
        const string consumer = "static class Rules { static int Read() => Data.Load(); }";
        await Check("method exclusion", """
            class Io
            {
                [Impure] static int Read() => Environment.TickCount;
                [Impure] static void Write(int value) { State.Value = value; }
            }
            """);
        await Check("declared boundary beats harmless body", input + consumer, [(Effect, "Data.Load()")]);
        await Check("boundary remains with explicit checks", input + "[Pure] " + consumer,
            [(Effect, "Data.Load()")], enabled: false);
        await Check("impure caller can use impure API", input + "[Impure] " + consumer);
        await Check("method overrides type both ways", """
            [Impure] static class Io
            {
                public static int Read() => Environment.TickCount;
                [Pure] public static int Twice(int x) => x * 2;
                [Pure] static int Wrong() => State.Value;
            }
            [Pure] static class Calculations
            {
                [Impure] static int Get() => State.Value;
                static int Twice(int x) => Io.Twice(x);
                static int Wrong() => Io.Read();
            }
            """, [(Effect, "State.Value"), (Effect, "Io.Read()")]);
        await Check("explicit type overrides default off", """
            [Pure] static class Rules
            {
                [Impure] static int Read() => Environment.TickCount;
                static int Use() => Read();
            }
            """, [(Effect, "Read()")], enabled: false);
        await Check("explicit method inside excluded type", """
            [Impure] class Io
            {
                [Pure] static int Read() => Environment.TickCount;
                static int Other() => State.Value;
            }
            """, [(Effect, "Environment.TickCount")], enabled: false);
        await Check("overloads independent", """
            class Rules
            {
                [Impure] static int Rate() => 1;
                static int Rate(int n) => n;
                static int Cost(int n) => Rate(n);
                static int Charge() => Rate();
            }
            """, [(Effect, "Rate()")]);
        await Check("nested type has its own default", """
            [Impure] class Io
            {
                static int Read() => State.Value;
                class Calculations { static int Wrong() => Environment.TickCount; }
            }
            """, [(Effect, "Environment.TickCount")]);
        await Check("partial type exclusion", """
            [Impure] static partial class Data { }
            """ + consumer, [(Effect, "Data.Load()")],
            other: "static partial class Data { public static int Load() => Environment.TickCount; }");
        await Check("partial method exclusion on declaration", """
            static partial class Data { [Impure] public static partial int Load(); }
            """ + consumer, [(Effect, "Data.Load()")],
            other: "static partial class Data { public static partial int Load() => Environment.TickCount; }");
        await Check("partial method verified once", """
            static partial class Data { public static partial int Load(); }
            """, [(Effect, "Environment.TickCount")],
            other: "static partial class Data { public static partial int Load() => Environment.TickCount; }");

        await Check("relay in another document", input + """
            class Rules { static int Compute() => Helper.Relay(); }
            """, [(Effect, "Data.Load()"), (Effect, "Helper.Relay()")],
            other: "static class Helper { public static int Relay() => Data.Load(); }", trace: "Data.Load()");
        await Check("relay in same document", input + """
            class Rules { static int Compute() => Relay(); static int Relay() => Data.Load(); }
            """, [(Effect, "Data.Load()"), (Effect, "Relay()")], trace: "Data.Load()");
        await Check("helper outside default reaches boundary", input + """
            class Rules { [Pure] static int Compute() => Relay(); static int Relay() => Data.Load(); }
            """, [(Effect, "Data.Load()")], enabled: false);
        await Check("getter reaches boundary", input + """
            class Rules { static int Cost => Data.Load(); static int Compute() => Cost; }
            """, [(Effect, "Data.Load()"), (Effect, "Cost")]);
        await Check("unread getters", """
            class Data
            {
                static int Clock => Environment.TickCount;
                static int Value { get { return State.Value; } }
                static int Sign { get => HashCode.Combine(1); }
                static int Missing => throw new InvalidOperationException();
            }
            """, [(Effect, "Environment.TickCount"), (Effect, "State.Value"), (Unknown, "HashCode.Combine(1)"),
                (Risk, "throw new InvalidOperationException()")]);
        await Check("unmarked getter", "class Data { static int Rate => State.Value; }", enabled: false);
        await Check("getter opt-in", """
            [Pure] static class Data { public static int Rate => State.Value; }
            class Rules
            {
                [Pure] static int Price => Environment.TickCount;
                static int Cost { [Pure] get => Data.Rate; }
            }
            """, [(Effect, "State.Value"), (Effect, "Environment.TickCount"), (Effect, "State.Value")], enabled: false);
        await Check("getter and property override outer scopes", """
            [Impure] static class Data
            {
                [Pure] public static int Good => 10;
                [Impure] public static int Price { [Pure] get => State.Value; }
                [Pure] public static int Cost { [Impure] get => Environment.TickCount; }
            }
            class Rules { static int Read() => Data.Cost + Data.Good; }
            """, [(Effect, "State.Value"), (Effect, "Data.Cost")]);
        await Check("immutable storage and calculated properties", """
            readonly struct Line
            {
                [Pure] public int Price { get; }
                public int Count { [Pure] get; }
                public long Total => (long)Price * Count;
                public int Whole { get { return Count; } }
            }
            """);
        await Check("storage alone is not a calculated getter", """
            class Draft { public int Price { get; set; } }
            """);
        await Check("property boundary on storage and expression", """
            readonly struct Data
            {
                [Impure] public int Price { get; }
                [Impure] public static int Rate => Environment.TickCount;
                public int Tax => Price;
                public static int Read() => Rate;
            }
            """, [(Effect, "Price"), (Effect, "Rate")]);
        await Check("getter in another document", """
            class Rules { static int Compute() => Data.Price; }
            """, [(Effect, "State.Value"), (Effect, "Data.Price")],
            other: "static class Data { public static int Price => State.Value; }", trace: "State.Value");
        await Check("generated getter only followed", """
            class Rules { static int Compute() => Data.Price; }
            """, [(Effect, "Data.Price")], generated: true,
            other: "static class Data { public static int Price => State.Value; }");
        await Check("partial getter", """
            partial class Data { public static partial int Price { get; } }
            """, [(Effect, "State.Value")],
            other: "partial class Data { public static partial int Price => State.Value; }");
        await Check("property conflict", "class Data { [Pure, Impure] static int Price => 1; }", conflict: "Price");
        await Check("getter conflict", "class Data { static int Price { [Pure, Impure] get => 1; } }", conflict: "get_Price");
        await Check("positional property boundary", """
            readonly record struct Data([property: Impure] int Price) { public int Read() => Price; }
            """, [(Effect, "Price")]);
        await Check("positional property conflict", """
            readonly record struct Data([property: Pure, Impure] int Price);
            """, conflict: "Price");
        await Check("primary constructor conflict", """
            [method: Pure, Impure] readonly record struct Data(int Price);
            """, conflict: ".ctor");
        await Check("unsupported explicit static constructor", """
            class Data { [Pure] static Data() {} }
            """, [(Unknown, "Pure")], enabled: false);
        await Check("unsupported setter", "class Data { int Price { [Pure] set {} } }",
            [(Unknown, "Pure")], enabled: false);
        await Check("impure getter", """
            static class Data { public static int Price { [Impure] get => 1; } }
            class Rules { static int Compute() => Data.Price; }
            """, [(Effect, "Data.Price")]);
        await Check("stored getter with explicit boundary", """
            readonly struct Data
            {
                public int Price { [Impure] get; }
                public int Compute() => Price;
            }
            """, [(Effect, "Price")]);
        await Check("implicit getter inside excluded type", """
            [Impure] readonly record struct Data(int Price)
            {
                [Pure] public int Compute() => Price;
            }
            """, [(Effect, "Price")]);
        await Check("type impure getter", """
            [Impure] static class Data { public static int Price => 1; }
            class Rules { static int Compute() => Data.Price; }
            """, [(Effect, "Data.Price")]);
        await Check("lambda reaches boundary", input + """
            class Rules { static Func<int> Compute = [Pure] static () => Data.Load(); }
            """, [(Effect, "Data.Load()")]);
        await Check("immediate impure lambda", """
            static class Rules { static int Compute() => ((Func<int>)([Impure] () => 1))(); }
            """, [(Effect, "[Impure] () => 1")]);
        await Check("instance boundary", """
            readonly record struct Data(int X)
            {
                [Impure] int Load() => X;
                public int Compute() => Load();
            }
            """, [(Effect, "Load()")]);
        await Check("method group not executed by nameof", input + """
            class Rules { static string Name() => nameof(Data.Load); }
            """);
        await Check("no generated roots", "", other: clock, generated: true);
        await Check("generated part does not hide user code", """
            static partial class Rules { static int Read() => State.Value; }
            """, [(Effect, "State.Value")], generated: true,
            other: "static partial class Rules { static int Clock() => Environment.TickCount; }");
        await Check("generated helper still followed", consumer,
            [(Effect, "Data.Load()")], generated: true,
            other: "static class Data { public static int Load() => Environment.TickCount; }");
        await Check("generated impure helper", consumer, [(Effect, "Data.Load()")], generated: true, other: input);
        const string initializer = "sealed partial class Stamp { public readonly int Time = State.Value; }";
        await Check("generated constructor with authored field", initializer,
            [(Effect, "Stamp")], trace: "State.Value", generated: true,
            other: "sealed partial class Stamp { public Stamp() {} }");
        await Check("generated chain and overloads share an authored initializer", """
            readonly partial struct Stamp { public int Time { get; } = State.Value; }
            """, [(Effect, "Stamp")], trace: "State.Value", generated: true, other: """
            readonly partial struct Stamp
            {
                public Stamp(int n) : this(n, 0) {}
                public Stamp(int n, int m) {}
                public Stamp(string text) {}
            }
            """);
        await Check("generated constructor excluded", initializer, generated: true,
            other: "sealed partial class Stamp { [Impure] public Stamp() {} }");
        await Check("type exclusion still applies to generated constructor", "[Impure] " + initializer,
            generated: true, other: "sealed partial class Stamp { public Stamp() {} }");
        await Check("authored constructor already checks the initializer", initializer + """
            sealed partial class Stamp { public Stamp(int n) {} }
            """, [(Effect, "Stamp")], trace: "State.Value", generated: true,
            other: "sealed partial class Stamp { public Stamp() {} }");

        await Check("method conflict", """
            class Rules { [Pure, Impure] static int Bad() => 42; }
            """, conflict: "Bad");
        await Check("type conflict", """
            [Impure, Pure] class Bad { }
            """, enabled: false, conflict: "Bad");
        await Check("conflict across partial declarations", "[Pure] partial class Bad {}",
            other: "[Impure] partial class Bad {}", conflict: "Bad");

        const string models = """
            using Immutive.Immutability;
            [assembly: ImmutableByDefault]
            namespace Immutive.Immutability
            {
                internal sealed class ImmutableByDefaultAttribute : Attribute {}
                internal sealed class ImmutableAttribute : Attribute {}
                internal sealed class MutableAttribute : Attribute {}
            }
            """;
        const string line = "sealed record Line(int Price, int Count) { public long Total() => (long)Price * Count; }";
        const string isolated = """
            using Model = Immutive.Immutability.ModelContracts;
            [assembly: Model.ByDefault]
            namespace Immutive.Immutability
            {
                internal sealed class ImmutableAttribute : Attribute {}
                namespace ModelContracts
                {
                    internal sealed class ByDefaultAttribute : Attribute {}
                    internal sealed class MutableAttribute : Attribute {}
                }
            }
            """;
        const string unrelated = """
            namespace Immutive.Immutability
            {
                internal sealed class ImmutableByDefaultAttribute : Attribute {}
                internal sealed class MutableAttribute : Attribute {}
            }
            """;
        await Check("isolated markers with application mutable", isolated + unrelated +
            "[Immutive.Immutability.Mutable] " + line);
        await Check("qualified mutable", isolated + "[Model.Mutable] " + line, [(Unknown, "Line"), (Unknown, "Total")]);
        await Check("application default alongside 1.0.x", "[assembly: Immutive.Immutability.ImmutableByDefault]" +
            unrelated + line, [(Unknown, "Line"), (Unknown, "Total")],
            other: "namespace Immutive.Immutability { internal sealed class ImmutableAttribute : Attribute {} }");
        await Check("application model namespace alongside 1.0.x", """
            [assembly: Immutive.Immutability.ModelContracts.ByDefault]
            namespace Immutive.Immutability.ModelContracts
            {
                internal sealed class ByDefaultAttribute : Attribute {}
                internal sealed class MutableAttribute : Attribute {}
            }
            """ + line, [(Unknown, "Line"), (Unknown, "Total")],
            other: "namespace Immutive.Immutability { internal sealed class ImmutableAttribute : Attribute {} }");
        await Check("both defaults", models + line);
        await Check("immutability default alone", models + clock, enabled: false);
        await Check("explicit purity with default data", models + "[Pure] " + line, enabled: false);
        await Check("pure default alone cannot certify a class", line, [(Unknown, "Line"), (Unknown, "Total")]);
        await Check("mutable excluded model", models + "[Mutable] " + line, [(Unknown, "Line"), (Unknown, "Total")]);
        await Check("mutable value type exclusion", models + """
            [Mutable] readonly record struct Line(int Price) { public int Total() => Price; }
            """, [(Unknown, "Line"), (Unknown, "Total")]);
        await Check("implicit immutable model still checked", models + """
            sealed class Line { public int Price { get; set; } public int Total() => Price; }
            """, [(Unknown, "Total")]);
        await Check("excluded model as argument", models + """
            [Mutable] sealed record Line(int Price);
            static class Rules { static int Read(Line line) => line is null ? 0 : line.Price; }
            """, [(Unknown, "Line"), (Unknown, "Read")]);

        // Vendor has its own generated marker types. Preserve its explicit
        // boundaries without importing the vendor's assembly-wide default.
        using var image = new MemoryStream();
        var vendor = CSharpCompilation.Create("Vendor", [CSharpSyntaxTree.ParseText("""
            using Immutive.Purity;
            [assembly: PureByDefault]
            public sealed class Ticket
            {
                [Impure] public Ticket() {}
                [Pure] public Ticket(int id) {}
            }
            public static class Vendor
            {
                [Impure] public static int Read() => 42;
                [Impure] public static int Price => 1;
                public static int Tax(int x) => x;
            }
            [Impure] public static class Io
            {
                public static int Fetch() => 1;
                [Pure] public static int Normalize(int n) => n;
            }
            """)], framework, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            vendor, out var library, out var failures);
        if (failures.Length != 0 || !library.Emit(image).Success) throw new Exception("Vendor did not compile");
        var dll = MetadataReference.CreateFromImage(image.ToArray());
        await Check("external constructor boundary", """
            class Rules { static Ticket Issue() => new Ticket(); }
            """, [(Effect, "new Ticket()")], external: dll);
        await Check("external constructor body is not available", """
            class Rules { static Ticket Issue(int id) => new Ticket(id); }
            """, [(Unknown, "Issue")], external: dll);
        await Check("external property boundary", """
            class Rules { static int Read() => Vendor.Price; }
            """, [(Effect, "Vendor.Price")], external: dll);
        await Check("consumer assumptions remain visible", """
            [assembly: AssumePure(typeof(Vendor), nameof(Vendor.Tax), typeof(int))]
            static class Rules { static int Cost(int p) => Vendor.Tax(p); }
            """, [(Assumed, "Vendor.Tax(p)")], external: dll);
        await Check("external method and type boundaries", """
            static class Rules
            {
                static int Read() => Vendor.Read();
                static int Fetch() => Io.Fetch();
            }
            """, [(Effect, "Vendor.Read()"), (Effect, "Io.Fetch()")], external: dll);
        await Check("external boundary with default off", """
            class Rules { [Pure] static int Read() => Vendor.Read(); }
            """, [(Effect, "Vendor.Read()")], external: dll, enabled: false);
        await Check("external boundary cannot be assumed away", """
            [assembly: AssumePure(typeof(Vendor), nameof(Vendor.Read))]
            [assembly: AssumePure(typeof(Io), nameof(Io.Fetch))]
            class Rules { static int Read() => Vendor.Read(); }
            """, [(Invalid, "AssumePure(typeof(Vendor), nameof(Vendor.Read))"),
                (Invalid, "AssumePure(typeof(Io), nameof(Io.Fetch))"), (Effect, "Vendor.Read()")], external: dll);
        await Check("upstream default or pure declaration never certifies an external body", """
            static class Rules
            {
                static int Cost(int p) => Vendor.Tax(p);
                static int Normalize(int n) => Io.Normalize(n);
            }
            """, [(Unknown, "Vendor.Tax(p)"), (Unknown, "Io.Normalize(n)")], external: dll);
        await Check("explicit override permits a consumer assumption", """
            [assembly: AssumePure(typeof(Io), nameof(Io.Normalize), typeof(int))]
            class Rules { static int Normalize(int n) => Io.Normalize(n); }
            """, [(Assumed, "Io.Normalize(n)")], external: dll);
        Console.WriteLine($"PASS Purity default contracts ({passed} cases)");

        async Task Check(string name, string source, (string Id, string Site)[]? expected = null,
            bool enabled = true, string? other = null, bool generated = false, string? conflict = null,
            bool? strict = null, MetadataReference? external = null, string? trace = null)
        {
            const string imports = "using System; using Immutive.Purity;\n";
            var trees = new List<SyntaxTree>
            {
                CSharpSyntaxTree.ParseText(imports + source, path: "Rules.cs"),
                CSharpSyntaxTree.ParseText(imports + (enabled ? "[assembly: PureByDefault]\n" : "") +
                    "static class State { public static int Value; }", path: "Settings.cs")
            };
            if (other != null) trees.Add(CSharpSyntaxTree.ParseText(imports + other,
                path: generated ? "Other.g.cs" : "Other.cs"));
            var input = CSharpCompilation.Create("Consumer", trees, framework,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            if (external != null) input = input.AddReferences(external);
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
                input, out var output, out var generatedErrors);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)
                .Concat(generatedErrors).ToArray();
            if (errors.Length != 0)
                throw new Exception($"{name}: compiler or generator failure: {string.Join(", ", errors.AsEnumerable())}");
            var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (trace != null)
            {
                var live = await output.WithAnalyzers(analyzers).GetAnalyzerSemanticDiagnosticsAsync(
                    output.GetSemanticModel(trees[0]), null, CancellationToken.None);
                if (!live.Any(d => d.Id == Effect && d.Location.SourceTree == trees[0] &&
                    d.Location.SourceTree.GetText().ToString(d.Location.SourceSpan) == expected![^1].Site &&
                    d.AdditionalLocations.Any(l => l.SourceTree?.GetText().ToString(l.SourceSpan) == trace)))
                    throw new Exception($"{name}: missing indirect call and origin in live analysis: {string.Join(", ", live)}");
            }
            var actual = diagnostics.Select(d =>
                (d.Id, Site: d.Location.SourceTree?.GetText().ToString(d.Location.SourceSpan) ?? "", d.Severity)).ToArray();
            if (conflict != null)
            {
                if (!actual.Any(d => d.Id == Conflict && d.Severity == DiagnosticSeverity.Error &&
                    (d.Site == conflict || d.Site == "Pure" || d.Site == "Impure")) ||
                    actual.Any(d => !d.Id.StartsWith("PURE", StringComparison.Ordinal)))
                    throw new Exception($"{name}: expected {Conflict} on the conflicting declaration, got {string.Join(", ", diagnostics)}");
            }
            else
            {
                var want = (expected ?? []).Select(e => (e.Id, e.Site, e.Id is Risk or Assumed
                    ? DiagnosticSeverity.Info : (strict ?? enabled) ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning));
                if (!actual.OrderBy(x => x).SequenceEqual(want.OrderBy(x => x)))
                    throw new Exception($"{name}: expected [{string.Join(", ", want)}], got [{string.Join(", ", diagnostics)}]");
            }
            passed++;
        }
    }
}
