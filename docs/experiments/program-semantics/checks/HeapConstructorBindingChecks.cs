using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapConstructorBindingChecks
{
    private const string Library = """
        public sealed class Hidden { }
        public sealed class Item
        {
            public readonly int Id;
            public Item(int a) { Id = a + 1; }
            public Item(int a, int b) => Id = a;
            public Item(int a, Hidden ignored) { Id = a; }
        }
        public static class Maker
        {
            public static int Good(int a, int b) => new Item(a, b).Id;
            public static int Bad(int a) => new Item(a).Id;
            public static int WithHidden(int a) => new Item(a, null).Id;
        }
        """;

    internal static void Run()
    {
        var initial = Compile(Library);
        var edited = Compile(Library.Replace("=> Id = a;", "=> Id = b;"));
        var first = Emit(initial);
        var next = Emit(edited);
        var csharp = new AnalysisSession(initial);
        var binary = new AnalysisSession(implementation: first);
        Changed(csharp, csharp.Update(edited));
        Changed(binary, binary.Update(implementation: next));
        Wide();
        Publication();

        // The caller and the callee agree on Maker.WithHidden(int). Only
        // the constructor signature mentions a colliding class name.
        var caller = Compile("""
            public sealed class Hidden { }
            public static class Client { public static int Run(int x) => Maker.WithHidden(x); }
            """, MetadataReference.CreateFromImage(first));
        Require(binary.AnalyzeHeap("Maker.WithHidden").Complete, "Positive constructor binding");
        var collision = new AnalysisSession(caller, first).AnalyzeHeap("Client.Run");
        Require(!collision.Complete && collision.Reason!.Contains("Ambiguous heap type"), "Hidden type collision");

        // An initialized field on another partial declaration runs before
        // the base call. Never accept it as an implicit zero.
        var partial = Compile("""
            partial class Extra { public int A; public Extra(int a) { A = a; } }
            static class Maker { static Extra New(int a) => new Extra(a); }
            """).AddSyntaxTrees(CSharpSyntaxTree.ParseText(
                "partial class Extra { int B = 1; }", path: "Extra.cs"));
        Require(!new AnalysisSession(partial).AnalyzeHeap("Maker.New").Complete, "Hidden initializer");

        const string many = """
            sealed class Log
            {
                int N;
                public Log(int n) { STORES }
            }
            static class Maker { static Log New(int n) => new Log(n); }
            """;
        var large = Compile(many.Replace("STORES", string.Concat(Enumerable.Repeat("N = n;", 100))));
        foreach (var session in new[] { new AnalysisSession(large), new AnalysisSession(implementation: Emit(large)) })
        {
            var budget = new AnalysisOptions(WorkLimit: 50);
            var summary = session.AnalyzeHeap("Maker.New");
            var cut = summary.Evaluate(new(), [Int(1)], budget);
            Require(summary.Complete && cut.Outcome == HeapOutcome.Unknown && cut.Reason == "Work limit" &&
                cut.Effects.Length is > 0 and < 100 && cut.Effects.All(e => e.Write && !e.External), "Bound store prefix");
            Require(summary.Evaluate(new(), Int(1)).Effects.Length == 100, "Repeated writes");
        }
        Require(new AnalysisSession(large, options: new(WorkLimit: 50)).AnalyzeHeap("Maker.New").Reason ==
            "Work limit", "Account for constructor expansion");
        Console.WriteLine("Passed constructor binding, version changes, collisions and store budgets.");
    }

    private static void Publication()
    {
        const string library = """
            public sealed class Leaf
            {
                public readonly int Value;
                public Leaf(int x) { Value = x; }
            }
            public static class Producer
            {
                public static Leaf Shared;
                public static Leaf Publish(int x)
                {
                    var fresh = new Leaf(x);
                    Shared = fresh;
                    return fresh;
                }
            }
            """;
        const string caller = """
            sealed class Parent
            {
                public readonly Leaf Child;
                public readonly int Value;
                public Parent(Leaf child, int value) { Child = child; Value = value; }
                static Parent Make(int x) => new Parent(Producer.Publish(41), checked(x + 1));
            }
            """;
        var together = Compile(library + "\n" + caller);
        var image = Emit(Compile(library));
        var mixed = Compile(caller, MetadataReference.CreateFromImage(image));
        Check(new AnalysisSession(together), HeapModel.CSharp, true);
        Check(new AnalysisSession(implementation: Emit(together)), HeapModel.ImplementationIL, false);
        Check(new AnalysisSession(mixed, image), HeapModel.Mixed, true);

        static void Check(AnalysisSession session, HeapModel model, bool parentFirst)
        {
            var make = session.AnalyzeHeap("Parent.Make");
            Require(make.Complete && make.Model == model, make.Reason ?? "Allocation model");
            var input = new HeapState().Static("Producer.Shared", Null);
            int child = parentFirst ? 2 : 1;
            int parent = parentFirst ? 1 : 2;
            var fault = make.Evaluate(input, Int(int.MaxValue));
            Require(fault.Exception == nameof(OverflowException) &&
                fault.Allocated.Length == (parentFirst ? 2 : 1) && fault.Escaped.SequenceEqual([child]) &&
                fault.Effects is [{ External: false, Write: true }, { External: true, Write: true }] &&
                fault.After.Static("Producer.Shared") == Ref(child) && fault.After.Int32Field(child, "Value") == 41 &&
                (!parentFirst || fault.After.ReferenceField(parent, "Child") == Null), "Earlier publication");
            var ok = make.Evaluate(input, Int(41));
            Require(ok.ReturnValue == Ref(parent) && ok.Escaped.Length == 2 &&
                ok.After.ReferenceField(parent, "Child") == Ref(child) &&
                ok.After.Static("Producer.Shared") == Ref(child) && ok.After.Int32Field(parent, "Value") == 42,
                "Nested construction and publication");
        }
    }

    private static void Wide()
    {
        // Constructor slot 0 is this. The arguments exercise ldarg.1,
        // ldarg.s 4 and the two-byte operand of ldarg 256.
        var names = Enumerable.Range(0, 256).Select(i => $"p{i}").ToArray();
        var formals = string.Join(", ", names.Select(n => "int " + n));
        string args = string.Join(", ", names);
        var code = Compile($$"""
            sealed class Wide
            {
                public readonly int Value;
                public Wide({{formals}}) { Value = p3; Value = p255; Value = p0; }
                public static Wide Run({{formals}}) { var a = new Wide({{args}}); return new Wide({{args}}); }
            }
            """);
        foreach (var session in new[] { new AnalysisSession(code), new AnalysisSession(implementation: Emit(code)) })
        {
            var result = session.AnalyzeHeap("Wide.Run").Evaluate(new(), [.. Enumerable.Range(0, 256).Select(Int)]);
            int[] expected = [3, 255, 0, 3, 255, 0];
            Require(result.Complete && result.Allocated is [_, var last] && result.Escaped.SequenceEqual([last]) &&
                result.Effects.Select(e => e.Value.Integer).SequenceEqual(expected) &&
                result.Effects.Select(e => e.DataDependencies.Single()).SequenceEqual(expected.Select(HeapLocation.Argument)),
                result.Reason ?? "Wide constructor parameter binding");
        }
    }

    private static void Changed(AnalysisSession first, AnalysisSession next)
    {
        var previous = first.AnalyzeHeap("Maker.Good");
        var current = next.AnalyzeHeap("Maker.Good");
        Require(previous.Complete && current.Complete, previous.Reason ?? current.Reason ?? "Missing body");
        Require(previous.Dependencies.Single().Version != current.Dependencies.Single().Version,
            "Constructor edit missing in evidence");
        var state = new HeapState();
        var result = current.Evaluate(state, Int(41), Int(42));
        Require(result.ReturnValue == Int(42) && result.ReturnDependencies.SequenceEqual([HeapLocation.Argument(1)]) &&
            previous.Evaluate(state, Int(41), Int(42)).ReturnValue == Int(41), "Wrong constructor version");
        Require(!first.AnalyzeHeap("Maker.Bad").Complete, "Wrong overload");
        var domain = new HeapDomain(state, [Int(41), Int(42)], HeapLocation.Argument(0));
        // The two constructors save different arguments. Their accesses
        // coincide and the returned integer agrees only at the fixed b.
        var equal = previous.SubstitutionCondition(current, domain);
        Require(equal.Verdict == Verdict.Refuted && equal.Count == 1 && equal.Accepts(42),
            "Constructor edit agreement set");
    }

    private static CSharpCompilation Compile(string source, params MetadataReference[] extra) =>
        CSharpCompilation.Create(extra.Length == 0 ? "Library" : "Client",
            [CSharpSyntaxTree.ParseText(source, path: "Main.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. extra],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));

    private static byte[] Emit(CSharpCompilation compilation)
    {
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return image.ToArray();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
