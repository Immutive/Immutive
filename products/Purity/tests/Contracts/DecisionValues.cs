using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class DecisionValues
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const string effect = "PURE001", risk = "PURE002", unknown = "PURE003";
        // Distinct names from the state-machine sample. Both constructed types
        // and the calls between them have to be verified from this compilation.
        const string models = """
            using System;
            public readonly struct Change<S> where S : notnull
            {
                public readonly S Next;
                public readonly string Error;
                private Change(S next, string error) => (Next, Error) = (next, error);
                public static Change<S> Move(S next)
                {
                    ArgumentNullException.ThrowIfNull(next);
                    return new(next, null);
                }
                public static Change<S> Stop(string error)
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(error);
                    return new(default!, error);
                }
            }
            public readonly struct Plan<S, E> where S : notnull where E : notnull
            {
                public readonly Change<S> State;
                public readonly E Action;
                private Plan(Change<S> state, E action) => (State, Action) = (state, action);
                public static Plan<S, E> Accept(S next, E action)
                {
                    ArgumentNullException.ThrowIfNull(action);
                    return new(Change<S>.Move(next), action);
                }
                public static Plan<S, E> Reject(string error) => new(Change<S>.Stop(error), default!);
            }
            """;
        const string accept = "static Plan<Count, int> Decide(Count x) => Plan<Count, int>.Accept(x, 1);";
        const string reject = "static Plan<Count, int> Decide() => Plan<Count, int>.Reject(\"invalid\");";
        const string zero = "static Plan<Count, int> Decide() => default;";
        var baseline = CSharpCompilation.Create("Rules", references: framework,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        int passed = 0;

        await Check("nested construction", accept);
        await Check("rejection can throw", reject, risk, "ThrowIfNullOrWhiteSpace");
        await Check("nullable reference at null guard", accept.Replace("Count", "string"), risk, "ThrowIfNull");
        await Check("default does not call a constructor", zero);
        await Check("read nested fields", "static int Read(Plan<int, int> plan) => plan.State.Next;");
        await Check("auto storage", "static Pair<int> Make(int n) => new(n);",
            model: "readonly record struct Pair<T>(T Value);");
        await Check("open entry", "static Change<S> Echo<S>(S s) where S : notnull => Change<S>.Move(s);", unknown);
        await Check("mutable state", zero.Replace("Count", "int[]"), unknown, "type argument 'S'");
        await Check("mutable effect", zero.Replace("int>", "Box>"), unknown, "type argument 'E'");
        await Check("nested mutable reference", zero.Replace("Count", "Alias"), unknown, "type argument 'S'");
        await Check("unused mutable argument", "static Tag<int[]> Make() => default;", unknown, "type argument 'T'",
            "readonly struct Tag<T> { }");
        await Check("hidden mutable storage", zero, unknown, "storage",
            models.Replace("readonly E Action;", "readonly E Action; private readonly int[] items;"));
        await Check("mutable opt out", zero, unknown, "storage",
            models.Replace("public readonly struct Plan", "[Immutive.Immutability.ModelContracts.Mutable] public readonly struct Plan"));
        await Check("static initialization", accept, unknown, "storage",
            models.Replace("public readonly E Action;", "public readonly E Action; static Plan() { }"));
        await Check("factory clock", accept, effect, "TickCount",
            models.Replace("return new(next, null);", "var t = Environment.TickCount; return new(next, null);"));
        await Check("rejection clock", reject, effect, "TickCount",
            models.Replace("return new(default!, error);", "var t = Environment.TickCount; return new(default!, error);"));
        await Check("constructor clock", accept, effect, "TickCount",
            models.Replace("=> (State, Action) = (state, action);",
                "{ State = state; Action = action; var t = Environment.TickCount; }"));
        await Check("initializer clock", accept, effect, "TickCount",
            models.Replace("readonly E Action;", "readonly E Action; readonly int t = Environment.TickCount;"));
        await Check("explicit boundary", accept, effect, "[Impure]",
            models.Replace("public static Change<S> Move", "[Immutive.Purity.Impure] public static Change<S> Move"));
        await Check("ref argument", "static Change<int> Move(int x) => Change<int>.Move(ref x);", unknown,
            "by-reference parameter", models.Replace("Move(S next)", "Move(ref S next)").Replace(".Move(next)", ".Move(ref next)"));
        await Check("tuple argument clock", accept, effect, "TickCount",
            models.Replace("(next, error);", "(next, Environment.TickCount == 0 ? null : error);"));
        await Check("non readonly wrapper", zero, unknown,
            model: models.Replace("readonly struct Plan", "struct Plan"));
        await Check("closed bindings stay separate", """
            static Change<string> Decide(int x, string y)
            {
                var first = Change<int>.Move(x);
                return Change<string>.Move(y);
            }
            """, risk, "ThrowIfNull");
        await Check("constructor overload", "static Pair<int> Make(int n) => Pair<int>.Create(n);", effect,
            "TickCount", """
            using System;
            readonly struct Pair<T>
            {
                public readonly T Item;
                Pair(T item) => Item = item;
                Pair(T item, int n) { Item = item; var now = Environment.TickCount; }
                public static Pair<T> Create(T item) => new(item, 0);
            }
            """);
        await Check("explicit exception", "static Pair<int> Make(int n) => new(n);", risk,
            "explicit throw", """
            readonly struct Pair<T>
            {
                public readonly T Item;
                public Pair(T item) => throw new System.ArgumentException();
            }
            """);
        await Check("new constraint does not authorize a constructor", "static Kit<Item> Make() => Kit<Item>.Create();",
            unknown, model: """
            readonly struct Item { public Item() { var t = System.Environment.TickCount; } }
            readonly record struct Kit<T>(T Value) where T : new()
            {
                public static Kit<T> Create() => new(new T());
            }
            """);
        await Check("constrained static dispatch", "static Kit<Item> Make() => Kit<Item>.Create();",
            unknown, model: """
            interface IBuild<T> { static abstract T Build(); }
            readonly struct Item : IBuild<Item>
            {
                public static Item Build() { var t = System.Environment.TickCount; return default; }
            }
            readonly record struct Kit<T>(T Value) where T : IBuild<T>
            {
                public static Kit<T> Create() => new(T.Build());
            }
            """);
        await Check("external storage", accept, unknown, "external", dll: true);
        await Check("external default", zero, unknown, "external", dll: true);
        await Check("external call cannot mask clock", accept.Replace("x, 1", "x, Environment.TickCount"),
            effect, "TickCount", dll: true);
        Console.WriteLine($"PASS Purity generic result contracts ({passed} cases)");

        async Task Check(string name, string source, string? expected = null, string? message = null,
            string model = models, bool dll = false)
        {
            var tree = CSharpSyntaxTree.ParseText(model, path: "Model.cs");
            var input = baseline;
            if (dll)
            {
                using var stream = new MemoryStream();
                var emit = baseline.WithAssemblyName("Model").AddSyntaxTrees(tree).Emit(stream);
                if (!emit.Success) throw new Exception($"{name}: {string.Join(", ", emit.Diagnostics)}");
                input = input.AddReferences(MetadataReference.CreateFromImage(stream.ToArray()));
            }
            else input = input.AddSyntaxTrees(tree);
            input = input.AddSyntaxTrees(CSharpSyntaxTree.ParseText($$"""
                using System;
                using Immutive.Purity;
                readonly record struct Count(int Value);
                class Box { public int Value; }
                readonly record struct Alias(Box Reference);
                static class Rules { [Pure] {{source}} }
                namespace Immutive.Immutability
                {
                    sealed class ImmutableAttribute : Attribute { }
                    namespace ModelContracts
                    {
                        internal sealed class MutableAttribute : Attribute { }
                        internal sealed class ByDefaultAttribute : Attribute { }
                    }
                }
                """, path: "Rules.cs"));
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(input,
                out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated).ToArray();
            if (errors.Length > 0) throw new Exception($"{name}: {string.Join(", ", errors.AsEnumerable())}");
            var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (expected == null ? diagnostics.Length != 0 : diagnostics.Length != 1 || diagnostics[0].Id != expected ||
                message != null && !diagnostics[0].GetMessage().Contains(message, StringComparison.Ordinal))
                throw new Exception($"{name}: expected {expected} {message}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
