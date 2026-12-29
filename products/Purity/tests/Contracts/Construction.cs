using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Construction
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const string effect = "PURE001", risk = "PURE002", unknown = "PURE003";
        var passed = 0;

        await Check("immutable order uses tuple assignment", """
            [Immutable] sealed class Line
            {
                public int Id { get; }
                public decimal Price { get; }
                public int Quantity { get; }
                [Pure] public Line(int id, decimal price, int quantity) =>
                    (Id, Price, Quantity) = (id, price, quantity);
            }
            """);
        await Check("tuple assignment to readonly storage", """
            readonly struct Pair
            {
                public readonly int A;
                public int B { get; }
                [Pure] public Pair(int x) => (this.A, this.B) = (x, x + 1);
            }
            """);
        await Check("clock inside tuple assignment", """
            readonly struct Pair
            {
                public readonly int A, B;
                [Pure] public Pair(int x) => (A, B) = (x, Environment.TickCount);
            }
            """, [(effect, "Environment.TickCount")]);
        await Check("mutable field on tuple left", """
            struct Pair
            {
                public int A, B;
                [Pure] public Pair(int x) => (A, B) = (x, x);
            }
            """, [(unknown, null)]);
        await Check("tuple assignment invokes custom setter", """
            [Immutable] sealed class Pair
            {
                public int A { get; }
                public int B { get => 0; init => State.Value = value; }
                [Pure] public Pair(int x) => (A, B) = (x, x);
            }
            """, [(unknown, null)]);
        await Check("tuple read with deconstruct method", """
            readonly struct Source { public void Deconstruct(out int a, out int b) { a = State.Value; b = 1; } }
            readonly struct Pair
            {
                public readonly int A, B;
                [Pure] public Pair(Source s) => (A, B) = s;
            }
            """, [(unknown, null)]);
        await Check("tuple assignment requires matching component types", """
            readonly struct Source { public static implicit operator int(Source s) => State.Value; }
            readonly struct Pair
            {
                public readonly int A, B;
                [Pure] public Pair(Source s) => (A, B) = (s, 1);
            }
            """, [(unknown, null)]);

        // Keep the shape and the call site stable while moving the clock outside.
        await Check("clock in constructor and caller", """
            readonly struct Stamp
            {
                public readonly int Time;
                public Stamp(int offset) => Time = Environment.TickCount + offset;
            }
            static class Rules { static Stamp Create(int offset) => new Stamp(offset); }
            """, [(effect, "Environment.TickCount"), (effect, "new Stamp(offset)")], byDefault: true,
            trace: ("new Stamp(offset)", "Environment.TickCount"));
        await Check("explicit clock input", """
            readonly struct Stamp
            {
                public readonly int Time;
                public Stamp(int time) => Time = time;
            }
            static class Rules { static Stamp Create(int time) => new Stamp(time); }
            """, byDefault: true);
        await Check("unselected constructor", """
            readonly struct Stamp { public Stamp(int n) { State.Value = n; } }
            """);
        await Check("explicit constructor", """
            readonly struct Stamp { [Pure] public Stamp(int n) { State.Value = n; } }
            """, [(effect, "State.Value")]);
        await Check("type selects constructor", """
            [Pure] readonly struct Stamp { public Stamp(int n) { State.Value = n; } }
            """, [(effect, "State.Value")]);
        await Check("explicit constructor inside excluded type", """
            [Impure] readonly struct Stamp { [Pure] public Stamp(int n) { State.Value = n; } }
            """, [(effect, "State.Value")], byDefault: true);
        await Check("conflicting constructor", """
            readonly struct Stamp { [Pure, Impure] public Stamp(int n) {} }
            """, [("PURE006", null)]);
        await Check("boundary even for an empty constructor", """
            readonly struct Stamp { [Impure] public Stamp(int n) {} }
            static class Rules { static Stamp Create(int n) => new Stamp(n); }
            """, [(effect, "new Stamp(n)")], byDefault: true);
        await Check("primary constructor boundary", """
            [method: Impure] readonly record struct Stamp(int Time);
            static class Rules { static Stamp Create(int n) => new(n); }
            """, [(effect, "new(n)")], byDefault: true);
        await Check("constructor overloads have independent contracts", """
            readonly struct Stamp
            {
                public readonly int Time;
                public Stamp(int time) => Time = time;
                [Impure] public Stamp() => Time = Environment.TickCount;
            }
            static class Rules
            {
                static Stamp From(int n) => new(n);
                static Stamp Now() => new Stamp();
            }
            """, [(effect, "new Stamp()")], byDefault: true);

        // Compiler storage and writes to the object under construction.
        await Check("named arguments and target typed creation", """
            readonly record struct Line(int Price, int Quantity);
            static class Rules { [Pure] static Line Create(int p) => new(Quantity: 4, Price: p); }
            """);
        await Check("local value and receiver", """
            readonly struct Line
            {
                public readonly int Price;
                public int Quantity { get; }
                public Line(int price, int quantity)
                {
                    this.Price = price;
                    Quantity = quantity;
                }
                public int Cost => Price * Quantity;
            }
            static class Rules
            {
                static int Total(int price)
                {
                    var line = new Line(price, 4);
                    return line.Cost;
                }
            }
            """, byDefault: true);
        await Check("fresh reference and computed getter", """
            [Immutable] sealed class Line
            {
                public int Price { get; }
                public Line(int price) => Price = price;
                public int Cost => Price * 4;
            }
            static class Rules { [Pure] static int Total(int p) => new Line(p).Cost; }
            """);
        const string tag = "[Immutable] sealed record Tag(int Id);";
        await Check("local initialized with a fresh reference", tag + """
            static class Rules
            {
                [Pure] static int Read(int id) { Tag t = new(id); return t.Id; }
            }
            """);
        await Check("reassigned local may be null", tag + """
            static class Rules
            {
                [Pure] static int Read(int id, Tag other) { Tag t = new(id); t = other; return t.Id; }
            }
            """, [(risk, "t.Id")]);
        await Check("captured readonly primary input", """
            readonly struct Price(int cents) { public int Cents => cents; }
            static class Rules { static int Read(int id) => new Price(id).Cents; }
            """, byDefault: true);
        await Check("verified nested initializer", tag + """
            [Immutable] sealed class Label { public Tag Tag { get; init; } }
            static class Rules { [Pure] static Label Create(int id) => new() { Tag = new Tag(id) }; }
            """);
        await Check("nested models from a helper", """
            [assembly: ImmutableByDefault]
            sealed record Line(int Price);
            sealed record Order(Line Line);
            static class Rules
            {
                static Order Create(int price) => new(ToLine(price));
                static Line ToLine(int price) => new(price);
            }
            """, byDefault: true);
        await Check("readonly struct primary constructor", """
            readonly struct Point(int x, int y)
            {
                public readonly int X = x;
                public int Y { get; } = y;
            }
            static class Rules { static Point Create(int x) => new Point(x, 0); }
            """, byDefault: true);
        await Check("implicit construction with stored constants", """
            [Immutable] sealed class Label { public string Value { get; } = "new"; }
            static class Rules { static Label Create() => new Label(); }
            """, byDefault: true);
        await Check("delegating constructor", """
            readonly struct Point
            {
                public readonly int X;
                public Point(int x) => X = x;
                public Point() : this(1) {}
            }
            static class Rules { static Point Origin() => new Point(); }
            """, byDefault: true);
        await Check("exceptions retain informational severity", """
            readonly struct Quantity
            {
                public readonly int Count;
                public Quantity(int n)
                {
                    if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
                    Count = n;
                }
            }
            static class Rules { static Quantity Create(int n) => new Quantity(n); }
            """, [(risk, null), (risk, "new Quantity(n)")], byDefault: true);

        // Every call evaluates its arguments even when the constructor was
        // previously inspected. Initializers can also run without a source body.
        await Check("second call still inspects its arguments", """
            readonly record struct Point(int X);
            static class Rules
            {
                [Pure] static int Read(int x) => new Point(x).X + new Point(State.Value).X;
            }
            """, [(effect, "State.Value")]);
        await Check("hidden helper from unmarked constructor", """
            readonly struct Stamp
            {
                public readonly int Time;
                public Stamp(int n) => Time = n + Read();
                private static int Read() => State.Value;
            }
            static class Rules { [Pure] static Stamp Create(int n) => new(n); }
            """, [(effect, "State.Value")]);
        await Check("delegating constructor argument", """
            readonly struct Stamp
            {
                public Stamp(int n) {}
                [Pure] public Stamp() : this(State.Value) {}
            }
            """, [(effect, "State.Value")]);
        await Check("delegation into excluded constructor", """
            readonly struct Stamp
            {
                [Impure] public Stamp(int n) {}
                [Pure] public Stamp() : this(1) {}
            }
            """, [(effect, null)]);
        await Check("implicit constructor with field initializer", """
            [Immutable] sealed class Stamp { public readonly int Time = State.Value; }
            static class Rules { static Stamp Create() => new Stamp(); }
            """, [(effect, null), (effect, "new Stamp()")], byDefault: true);
        await Check("primary constructor with property initializer", """
            [Immutable] sealed record Stamp(int Offset)
            {
                public int Time { get; } = Offset + Environment.TickCount;
            }
            static class Rules { static Stamp Create(int n) => new(n); }
            """, [(effect, null), (effect, "new(n)")], byDefault: true);
        await Check("initializer in another part", """
            [Immutable] sealed partial class Stamp { public Stamp(int n) {} }
            static class Rules { [Pure] static Stamp Create(int n) => new Stamp(n); }
            """, [(effect, "State.Value")], other: """
            sealed partial class Stamp { public readonly int Time = State.Value; }
            """);
        // Single-document analysis filters diagnostics outside the syntax
        // node registered for the constructor, including in the same file.
        await Check("live constructor with sibling initializer", """
            [Immutable] sealed class Stamp
            {
                public readonly int Time = State.Value;
                public Stamp() {}
            }
            """, [(effect, "Stamp")], byDefault: true, trace: ("Stamp", "State.Value"));
        await Check("live explicit constructor with initializer in another part", """
            [Immutable] sealed partial class Stamp { [Pure] public Stamp() {} }
            """, [(effect, "Stamp")], other: """
            sealed partial class Stamp { public int Time { get; } = Read(); static int Read() => State.Value; }
            """, trace: ("Stamp", "State.Value"));
        await Check("live primary constructor with initializer in another part", """
            [Immutable] sealed partial class Stamp(int offset) { }
            """, [(effect, "Stamp")], byDefault: true, other: """
            sealed partial class Stamp { public readonly int Time = offset + State.Value; }
            """, trace: ("Stamp", "State.Value"));
        await Check("generated part before authored initializer", """
            [Immutable] sealed partial class Stamp { public readonly int Time = State.Value; }
            """, [(effect, null)], byDefault: true, other: """
            sealed partial class Stamp { public readonly int Offset = 1; }
            """, generatedFirst: true);
        await Check("generated primary constructor with authored initializer", """
            [Immutable] sealed partial class Stamp { public readonly int Time = State.Value; }
            """, [(effect, null)], byDefault: true, other: """
            sealed partial class Stamp(int n) { public readonly int Offset = n; }
            """, generatedFirst: true);
        await Check("one implicit constructor across two authored parts", """
            [Immutable] sealed partial class Stamp { public readonly int Time = State.Value; }
            """, [(effect, null)], byDefault: true, other: """
            sealed partial class Stamp { public readonly int Offset = 1; }
            """);
        await Check("zero initialized struct bypasses initializers", """
            readonly struct Stamp
            {
                public readonly int Time = State.Value;
                public Stamp(int n) {}
            }
            static class Rules { static Stamp Zero() => new Stamp(); }
            """, [(effect, null)], byDefault: true);
        await Check("constructor body after field initializer", """
            readonly struct Stamp
            {
                public readonly int Time = 1;
                [Pure] public Stamp(int n) { State.Value = n; }
            }
            """, [(effect, "State.Value")]);

        // Checking the constructor is necessary even when the result is only
        // observed through a scalar. Storage and reference identity also matter.
        await Check("mutable model", """
            struct Stamp { public int Time; public Stamp(int time) => Time = time; }
            static class Rules { [Pure] static Stamp Create(int time) => new Stamp(time); }
            """, [(unknown, null)]);
        await Check("constructor of mutable type", """
            [Immutable] sealed class Stamp
            {
                public int Time { get; set; }
                [Pure] public Stamp(int time) => Time = time;
            }
            """, [(unknown, null)]);
        await Check("mutable type marker takes priority", """
            [Mutable] readonly record struct Stamp(int Time);
            static class Rules { [Pure] static int Create(int n) => new Stamp(n).Time; }
            """, [(unknown, null)]);
        await Check("implicit class needs an immutable contract", """
            sealed class Stamp { public readonly int Time; }
            static class Rules { [Pure] static Stamp Create() => new Stamp(); }
            """, [(unknown, null)]);
        await Check("identity is observable", """
            [Immutable] sealed class Ticket { public Ticket(int n) {} }
            static class Rules { [Pure] static bool Compare(int n) => new Ticket(n) == new Ticket(n); }
            """, [(unknown, null)]);
        await Check("inherited behavior", """
            class Parent {}
            [Immutable] sealed class Child : Parent {}
            static class Rules { [Pure] static Child Create() => new Child(); }
            """, [(unknown, null)]);
        await Check("finalizer may have effects", """
            [Immutable] sealed class Ticket { ~Ticket() { State.Value = 1; } }
            static class Rules { [Pure] static Ticket Create() => new Ticket(); }
            """, [(unknown, null)]);
        await Check("type initialization", """
            readonly struct Stamp { static Stamp() { State.Value = 1; } }
            static class Rules { [Pure] static Stamp Create() => new Stamp(); }
            """, [(unknown, null)]);
        await Check("publishing this", """
            [Immutable] sealed class Stamp { [Pure] public Stamp() { Shared.Last = this; } }
            static class Shared { public static Stamp Last; }
            """, [(effect, "Shared.Last")]);
        await Check("recursive construction", """
            [Immutable] sealed class Stamp { public Stamp() { var other = new Stamp(); } }
            static class Rules { [Pure] static Stamp Create() => new Stamp(); }
            """, [(unknown, null)]);
        var chain = string.Concat(Enumerable.Range(0, 65).Select(i =>
            $"readonly struct Step{i} {{ public Step{i}() {{ var next = new Step{i + 1}(); }} }}\n"));
        await Check("construction depth limit", chain + """
            readonly struct Step65 {}
            static class Rules { [Pure] static Step0 Create() => new Step0(); }
            """, [(unknown, null)], reason: "limit");

        var initializers = string.Concat(Enumerable.Range(0, 70).Select(i =>
            $"[Immutable] sealed class Part{i} {{ public readonly int X = new Part{i + 1}().X; }}\n"));
        await Check("initializer depth limit", initializers + """
            [Immutable] sealed class Part70 { public readonly int X = 42; }
            static class Rules { [Pure] static Part0 Create() => new Part0(); }
            """, [(unknown, null)], reason: "limit");

        const string init = "readonly struct Point { public int X { get; init; } }";
        await Check("auto init on new value", init + """
            static class Rules { [Pure] static Point Create(int x) => new Point { X = x }; }
            """);
        await Check("auto init still checks the value", init + """
            static class Rules { [Pure] static Point Create() => new Point { X = State.Value }; }
            """, [(effect, "State.Value")]);
        await Check("excluded setter on automatic init", """
            readonly struct Point { public int X { get; [Impure] init; } }
            static class Rules { [Pure] static Point Create(int x) => new Point { X = x }; }
            """, [(effect, "X")]);
        await Check("custom init is not compiler storage", """
            readonly struct Point
            {
                readonly int x;
                public int X { get => x; init => x = value; }
            }
            static class Rules { [Pure] static Point Create(int x) => new Point { X = x }; }
            """, [(unknown, null)]);
        await Check("collection initializer", """
            static class Rules
            {
                [Pure] static int Count(int x) => new System.Collections.Generic.List<int> { x }.Count;
            }
            """, [(unknown, null)]);

        // Both the source value and every assignment are evaluated. The
        // synthesized copy itself is a field copy only for verified storage.
        const string line = "readonly record struct Line(int Quantity);";
        await Check("update copied value", line + """
            static class Rules { static Line Add(Line item, int n) => item with { Quantity = item.Quantity + n }; }
            """, byDefault: true);
        await Check("update reads the clock", line + """
            static class Rules { static Line Add(Line item) => item with { Quantity = Environment.TickCount }; }
            """, [(effect, "Environment.TickCount")], byDefault: true);
        await Check("copy operand evaluated before update", line + """
            static class Rules
            {
                [Impure] static Line Read() => new(1);
                [Pure] static Line Replace() => Read() with { Quantity = 2 };
            }
            """, [(effect, "Read()")]);
        await Check("pure update can throw", line + """
            static class Rules { [Pure] static Line Scale(Line item, int d) => item with { Quantity = item.Quantity / d }; }
            """, [(risk, "item.Quantity / d")]);
        await Check("nested updates", line + """
            readonly record struct Order(Line Item, int Id);
            static class Rules
            {
                [Pure] static Order Set(Order order, int quantity) =>
                    order with { Item = order.Item with { Quantity = quantity }, Id = 0 };
            }
            """);
        await Check("nested update checks every assignment", line + """
            readonly record struct Order(Line Item, int Id);
            static class Rules
            {
                [Pure] static Order Set(Order order) =>
                    order with { Id = 0, Item = order.Item with { Quantity = State.Value } };
            }
            """, [(effect, "State.Value")]);
        await Check("struct with does not invoke an explicit constructor", """
            readonly record struct Point(int X)
            {
                [Impure] public Point(Point other) : this(State.Value) {}
                [Pure] public Point Move() => this with { X = X + 1 };
            }
            """);
        await Check("ordinary readonly struct with", init + """
            static class Rules { [Pure] static int Move(Point p) => (p with { X = 2 }).X; }
            """);
        await Check("setter excluded on update", """
            readonly struct Point { public int X { get; [Impure] init; } }
            static class Rules { [Pure] static Point Move(Point p) => p with { X = 2 }; }
            """, [(effect, "X")]);
        await Check("assignment does not call an excluded getter", """
            readonly struct Point { public int X { [Impure] get; init; } }
            static class Rules { [Pure] static Point Move(Point p) => p with { X = 2 }; }
            """);
        await Check("custom init is not a field copy", """
            readonly struct Point
            {
                readonly int x;
                public int X { get => x; init => x = State.Value; }
            }
            static class Rules { [Pure] static Point Move(Point p) => p with { X = 2 }; }
            """, [(unknown, null)]);
        await Check("unsupported setter does not read the getter", """
            readonly struct Point { public int X { get => State.Value; init {} } }
            static class Rules { [Pure] static Point Move(Point p) => p with { X = 2 }; }
            """, [(unknown, "X")]);
        await Check("unknown setter still checks assigned value", """
            readonly struct Point { public int X { get => 1; init {} } }
            static class Rules { [Pure] static Point Move(Point p) => p with { X = State.Value }; }
            """, [(effect, "State.Value")]);
        await Check("mutable value update", """
            record struct Point(int X);
            static class Rules { [Pure] static int Move(Point p) => (p with { X = 2 }).X; }
            """, [(unknown, null)]);

        const string note = "[Immutable] sealed record Note(int Id);";
        await Check("record with after null guard", note + """
            static class Rules { static Note Edit(Note n) => n is null ? new Note(0) : n with { Id = n.Id + 1 }; }
            """, byDefault: true);
        await Check("record with may dereference null", note + """
            static class Rules { [Pure] static Note Edit(Note n) => n with { Id = 1 }; }
            """, [(risk, "n with { Id = 1 }")]);
        await Check("successful clone is non-null", note + """
            static class Rules { [Pure] static int Edit() => ((new Note(1) with {}) with { Id = 3 }).Id; }
            """);
        await Check("generated copy skips original constructor and initializers", """
            [Immutable] [method: Impure] sealed record Note(int Id) { public int Version { get; } = State.Value; }
            static class Rules { [Pure] static Note Edit(Note n) => n is null ? n : n with { Id = 2 }; }
            """);
        await Check("explicit copy constructor skips original initializers", """
            [Immutable] sealed record Note(int Id)
            {
                public int Version { get; } = State.Value;
                private Note(Note other) { Id = 2; Version = 3; }
            }
            static class Rules { [Pure] static Note Edit(Note n) => n is null ? n : n with {}; }
            """);
        await Check("explicit copy constructor hidden effect", """
            [Immutable] sealed record Note(int Id) { private Note(Note other) { Id = State.Value; } }
            static class Rules { static Note Edit(Note n) => n is null ? n : n with { Id = 0 }; }
            """, [(effect, "State.Value"), (effect, "n with { Id = 0 }")], byDefault: true,
            trace: ("n with { Id = 0 }", "State.Value"));
        await Check("explicit copy constructor boundary", """
            [Immutable] sealed record Note(int Id) { [Impure] private Note(Note other) { Id = 0; } }
            static class Rules { [Pure] static Note Edit(Note n) => n is null ? n : n with {}; }
            """, [(effect, "n with {}")]);
        await Check("type boundary includes generated clone", """
            [Immutable, Impure] sealed record Note(int Id);
            static class Rules { [Pure] static Note Edit(Note n) => n is null ? n : n with {}; }
            """, [(effect, "n with {}")]);
        await Check("recursive copy constructor", """
            [Immutable] sealed record Note(int Id) { private Note(Note other) { var copy = other with {}; } }
            static class Rules { [Pure] static Note Edit(Note n) => n is null ? n : n with {}; }
            """, [(unknown, null)], reason: "recursive call");
        await Check("nonsealed record clone may dispatch", """
            [Immutable] record Note(int Id);
            static class Rules { [Pure] static Note Edit(Note n) => n is null ? n : n with { Id = 2 }; }
            """, [(unknown, null)]);
        await Check("shallow copy does not freeze mutable data", """
            [Immutable] sealed record Note(int Id, int[] Values);
            static class Rules { [Pure] static Note Edit(Note n) => n is null ? n : n with { Id = 2 }; }
            """, [(unknown, null)]);

        Console.WriteLine($"PASS Purity construction contracts ({passed} cases)");

        async Task Check(string name, string source, (string Id, string? Site)[]? expected = null,
            bool byDefault = false, string? other = null, bool generatedFirst = false,
            (string Site, string Origin)? trace = null, string? reason = null)
        {
            const string imports = "using System; using Immutive.Purity; using Immutive.Immutability;\n";
            var trees = new List<SyntaxTree>
            {
                CSharpSyntaxTree.ParseText(imports + source, path: "Models.cs"),
                CSharpSyntaxTree.ParseText(imports + (byDefault ? "[assembly: PureByDefault]\n" : "") + """
                    static class State { public static int Value; }
                    namespace Immutive.Immutability
                    {
                        internal sealed class ImmutableAttribute : Attribute {}
                        internal sealed class ImmutableByDefaultAttribute : Attribute {}
                        internal sealed class MutableAttribute : Attribute {}
                    }
                    """, path: "State.cs")
            };
            if (other != null)
                trees.Insert(generatedFirst ? 0 : trees.Count,
                    CSharpSyntaxTree.ParseText(imports + other, path: generatedFirst ? "Other.g.cs" : "Other.cs"));
            var input = CSharpCompilation.Create("Models", trees, framework,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
                input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated).ToArray();
            if (errors.Length != 0)
                throw new Exception($"{name}: compiler or generator failure: {string.Join(", ", errors.AsEnumerable())}");
            var analysis = output.WithAnalyzers(analyzers);
            var diagnostics = await analysis.GetAnalyzerDiagnosticsAsync();
            if (reason != null && !diagnostics.Any(d => d.GetMessage().Contains(reason, StringComparison.Ordinal)))
                throw new Exception($"{name}: missing '{reason}' in [{string.Join(", ", diagnostics)}]");
            if (trace is { } call)
            {
                var live = await analysis.GetAnalyzerSemanticDiagnosticsAsync(
                    output.GetSemanticModel(trees[0]), null, CancellationToken.None);
                if (!live.Any(d => d.Id == effect && Text(d.Location) == call.Site &&
                    d.AdditionalLocations.Any(l => Text(l) == call.Origin)))
                    throw new Exception($"{name}: missing call and origin in live analysis: {string.Join(", ", live)}");
            }
            var actual = diagnostics.ToList();
            // Concurrent analysis may report a caller before the declaration.
            // Match exact sites before expectations accepting any source span.
            foreach (var (id, site) in (expected ?? []).OrderBy(e => e.Site == null))
            {
                var severity = id == risk ? DiagnosticSeverity.Info :
                    byDefault || id == "PURE006" ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
                var index = actual.FindIndex(d => d.Id == id && d.Severity == severity && d.Location.IsInSource &&
                    (site == null || Text(d.Location) == site));
                if (index < 0)
                    throw new Exception($"{name}: missing {severity} {id} at '{site}' in [{string.Join(", ", diagnostics)}]");
                actual.RemoveAt(index);
            }
            if (actual.Count > 0) throw new Exception($"{name}: unexpected [{string.Join(", ", actual)}]");
            passed++;
        }

        static string? Text(Location location) => location.SourceTree?.GetText().ToString(location.SourceSpan);
    }
}
